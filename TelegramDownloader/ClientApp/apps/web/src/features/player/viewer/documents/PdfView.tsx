import { ChevronDown, ChevronUp, Maximize2, Minus, Plus, Search } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { t } from '@/i18n';
import type { ViewerItem } from '../../public';
import { DownloadCard } from '../DocumentViews';
import { DocumentFrame, DocumentLoading, ToolButton, ToolGroup } from './DocumentFrame';
import './documents.css';

const MIN_SCALE = 0.25;
const MAX_SCALE = 6;
const ZOOM_STEP = 1.25;

/** pdf.js and its viewer component; the viewer reads the library from `globalThis.pdfjsLib`. */
async function loadPdfJs() {
  const pdfjs = await import('pdfjs-dist');
  const { default: workerUrl } = await import('pdfjs-dist/build/pdf.worker.min.mjs?url');
  pdfjs.GlobalWorkerOptions.workerSrc = workerUrl;
  (globalThis as { pdfjsLib?: unknown }).pdfjsLib = pdfjs;
  const [lib] = await Promise.all([import('pdfjs-dist/web/pdf_viewer.mjs'), import('pdfjs-dist/web/pdf_viewer.css')]);
  return { pdfjs, lib };
}

type Loaded = Awaited<ReturnType<typeof loadPdfJs>>;
type Viewer = InstanceType<Loaded['lib']['PDFViewer']>;

// The viewer is driven through its setters (outside the component)
function zoomBy(viewer: Viewer, factor: number): void {
  viewer.currentScale = Math.min(MAX_SCALE, Math.max(MIN_SCALE, viewer.currentScale * factor));
}
function fitWidth(viewer: Viewer): void {
  viewer.currentScaleValue = 'page-width';
}
function showPage(viewer: Viewer, page: number): void {
  viewer.currentPageNumber = page;
}
interface Controls {
  viewer: Viewer;
  eventBus: InstanceType<Loaded['lib']['EventBus']>;
}
interface Matches {
  current: number;
  total: number;
}

/**
 * PDF with pdf.js, the same on phones, desktop and the installed app (the
 * browsers' own viewer does not work inside a page on Android or iOS):
 * selectable text, search, zoom and page jumps. Pages are drawn as they
 * scroll in and the file is read with Range requests.
 */
export default function PdfView({ item }: { item: ViewerItem }) {
  const containerRef = useRef<HTMLDivElement>(null);
  const viewerRef = useRef<HTMLDivElement>(null);
  const controls = useRef<Controls | null>(null);
  const [failed, setFailed] = useState(false);
  const [pages, setPages] = useState(0);
  const [page, setPage] = useState(1);
  const [pageInput, setPageInput] = useState('1');
  const [scale, setScale] = useState(1);
  const [query, setQuery] = useState('');
  const [matches, setMatches] = useState<Matches | null>(null);

  useEffect(() => {
    const container = containerRef.current;
    const viewerElement = viewerRef.current;
    if (!container || !viewerElement) return;
    let destroyed = false;
    let task: { destroy: () => Promise<void> } | null = null;
    let viewerInstance: Viewer | null = null;

    void (async () => {
      const { pdfjs, lib } = await loadPdfJs();
      if (destroyed) return;
      const eventBus = new lib.EventBus();
      const linkService = new lib.PDFLinkService({ eventBus, externalLinkTarget: lib.LinkTarget.BLANK, externalLinkRel: 'noopener noreferrer nofollow' });
      const findController = new lib.PDFFindController({ eventBus, linkService });
      const viewer = new lib.PDFViewer({ container, viewer: viewerElement, eventBus, linkService, findController });
      viewerInstance = viewer;
      linkService.setViewer(viewer);
      eventBus.on('pagesinit', () => fitWidth(viewer));
      eventBus.on('pagechanging', ({ pageNumber }: { pageNumber: number }) => {
        setPage(pageNumber);
        setPageInput(String(pageNumber));
      });
      eventBus.on('scalechanging', ({ scale: s }: { scale: number }) => setScale(s));
      const onMatches = ({ matchesCount }: { matchesCount?: Matches }) => matchesCount && setMatches(matchesCount);
      eventBus.on('updatefindmatchescount', onMatches);
      eventBus.on('updatefindcontrolstate', onMatches);

      const loading = pdfjs.getDocument({ url: item.url, withCredentials: true });
      task = loading;
      const doc = await loading.promise;
      if (destroyed) return;
      viewer.setDocument(doc);
      linkService.setDocument(doc, null);
      setPages(doc.numPages);
      controls.current = { viewer, eventBus };
    })().catch(() => {
      if (!destroyed) setFailed(true);
    });

    return () => {
      destroyed = true;
      controls.current = null;
      viewerInstance?.cleanup();
      void task?.destroy();
    };
  }, [item.url]);

  const find = (type: '' | 'again', findPrevious = false, text = query) =>
    controls.current?.eventBus.dispatch('find', {
      source: null,
      type,
      query: text,
      caseSensitive: false,
      entireWord: false,
      highlightAll: true,
      findPrevious,
      matchDiacritics: false
    });

  const zoom = (factor: number) => {
    const viewer = controls.current?.viewer;
    if (viewer) zoomBy(viewer, factor);
  };

  const goToPage = () => {
    const n = Number(pageInput);
    const viewer = controls.current?.viewer;
    if (viewer && Number.isInteger(n) && n >= 1 && n <= pages) showPage(viewer, n);
    else setPageInput(String(page));
  };

  const onSearchKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key !== 'Enter') return;
    e.preventDefault();
    find('again', e.shiftKey);
  };

  if (failed) return <DownloadCard item={item} reason={t('The file could not be loaded')} />;

  const ready = pages > 0;
  const toolbar = (
    <>
      <ToolGroup label={t('Pages')}>
        <label className="flex h-8 items-center gap-1.5 px-2 text-xs text-white/80">
          <span className="sr-only">{t('Page')}</span>
          <input
            value={pageInput}
            inputMode="numeric"
            disabled={!ready}
            onChange={(e) => setPageInput(e.target.value.replace(/\D/g, ''))}
            onBlur={goToPage}
            onKeyDown={(e) => e.key === 'Enter' && goToPage()}
            className="h-6 w-10 rounded-md bg-white/10 text-center text-white outline-none focus-visible:ring-2 focus-visible:ring-white/60"
          />
          <span>{t('of {count}', { count: pages || '…' })}</span>
        </label>
      </ToolGroup>
      <ToolGroup label={t('Zoom')}>
        <ToolButton label={t('Zoom out')} onClick={() => zoom(1 / ZOOM_STEP)} disabled={!ready || scale <= MIN_SCALE}>
          <Minus />
        </ToolButton>
        <span className="w-11 text-center text-xs tabular-nums text-white/80">{Math.round(scale * 100)}%</span>
        <ToolButton label={t('Zoom in')} onClick={() => zoom(ZOOM_STEP)} disabled={!ready || scale >= MAX_SCALE}>
          <Plus />
        </ToolButton>
        <ToolButton
          label={t('Fit to width')}
          disabled={!ready}
          onClick={() => {
            if (controls.current) fitWidth(controls.current.viewer);
          }}
        >
          <Maximize2 />
        </ToolButton>
      </ToolGroup>
      <div className="flex min-w-0 flex-1 basis-full items-center gap-1 rounded-xl bg-white/5 p-0.5 sm:max-w-xs sm:basis-auto">
        <label className="flex min-w-0 flex-1 items-center gap-1.5 px-2">
          <Search className="size-4 shrink-0 text-white/60" aria-hidden />
          <span className="sr-only">{t('Search in the document')}</span>
          <input
            type="search"
            value={query}
            disabled={!ready}
            placeholder={t('Search in the document')}
            onChange={(e) => {
              setQuery(e.target.value);
              if (!e.target.value) setMatches(null);
              find('', false, e.target.value);
            }}
            onKeyDown={onSearchKey}
            className="h-8 min-w-0 flex-1 bg-transparent text-xs text-white outline-none placeholder:text-white/40"
          />
        </label>
        {query && matches && (
          <span className="shrink-0 text-[11px] tabular-nums text-white/60">
            {matches.total ? t('{current} of {total}', { current: matches.current, total: matches.total }) : t('No results')}
          </span>
        )}
        <ToolButton label={t('Previous result')} disabled={!query} onClick={() => find('again', true)}>
          <ChevronUp />
        </ToolButton>
        <ToolButton label={t('Next result')} disabled={!query} onClick={() => find('again')}>
          <ChevronDown />
        </ToolButton>
      </div>
    </>
  );

  return (
    <DocumentFrame toolbar={toolbar} bodyClassName="overflow-hidden">
      {!ready && <DocumentLoading />}
      <div ref={containerRef} className="tfm-pdf absolute inset-0 overflow-auto">
        <div ref={viewerRef} className="pdfViewer" />
      </div>
    </DocumentFrame>
  );
}
