import { useQuery } from '@tanstack/react-query';
import { ArrowDownToLine, ArrowUpToLine, WrapText } from 'lucide-react';
import { lazy, Suspense, useLayoutEffect, useRef, useState } from 'react';
import { t } from '@/i18n';
import { formatBytes } from '@/lib/format';
import { codeLanguageOf, extensionOfName, type DocumentFormat } from '../../documentFormats';
import type { ViewerItem } from '../../public';
import { DownloadCard } from '../DocumentViews';
import { DocumentFrame, DocumentLoading, DocumentNotice, ToolButton, ToolGroup } from './DocumentFrame';
import { fetchTextWindow, TABLE_WINDOW_BYTES, TEXT_WINDOW_BYTES } from './fetchDocument';

const MarkdownBody = lazy(() => import('./MarkdownBody'));
const CodeBody = lazy(() => import('./CodeBody'));
const CsvTable = lazy(() => import('./CsvTable'));

type TextFormat = Extract<DocumentFormat, 'text' | 'code' | 'markdown' | 'csv' | 'tsv'>;

/** Logs are read from the end: the newest lines are there. */
const OPENS_AT_END = new Set(['log', 'out']);

/**
 * Text files: plain text and logs, code with colours, Markdown rendered and
 * CSV/TSV as a table (each with a "source" view). Files bigger than the
 * window show their start or their end, and can switch between both.
 */
export default function TextDocumentView({ item, format }: { item: ViewerItem; format: TextFormat }) {
  const table = format === 'csv' || format === 'tsv';
  const windowBytes = table ? TABLE_WINDOW_BYTES : TEXT_WINDOW_BYTES;
  const [from, setFrom] = useState<'start' | 'end'>(OPENS_AT_END.has(extensionOfName(item.name)) ? 'end' : 'start');
  const [rendered, setRendered] = useState(true);
  const [wrap, setWrap] = useState(format !== 'code');
  const plainRef = useRef<HTMLPreElement>(null);

  const { data, isLoading, isError } = useQuery({
    queryKey: ['player', 'document-text', item.url, from, windowBytes],
    staleTime: 60_000,
    queryFn: ({ signal }) => fetchTextWindow(item.url, { from, size: item.size, window: windowBytes, signal })
  });

  // The end of a log opens at its last line, like `tail`
  const atEnd = data?.part === 'end';
  useLayoutEffect(() => {
    const scroller = plainRef.current?.parentElement;
    if (atEnd && scroller) scroller.scrollTop = scroller.scrollHeight;
  }, [atEnd, data]);

  if (isError) return <DownloadCard item={item} reason={t('The file could not be loaded')} />;

  const showRendered = rendered && (format === 'markdown' || table);
  const partial = data && data.part !== 'all';
  const size = formatBytes(windowBytes);
  const total = data?.total ? formatBytes(data.total) : '';

  const toolbar = (
    <>
      {(format === 'markdown' || table) && (
        <ToolGroup label={t('View')}>
          <ToolButton active={rendered} onClick={() => setRendered(true)}>
            {table ? t('Table') : t('Document')}
          </ToolButton>
          <ToolButton active={!rendered} onClick={() => setRendered(false)}>
            {t('Source')}
          </ToolButton>
        </ToolGroup>
      )}
      {!showRendered && (
        <ToolButton active={wrap} onClick={() => setWrap(!wrap)} label={t('Wrap long lines')}>
          <WrapText />
          <span className="max-sm:hidden">{t('Wrap')}</span>
        </ToolButton>
      )}
      {partial && (
        <ToolGroup label={t('Part of the file')}>
          <ToolButton active={from === 'start'} onClick={() => setFrom('start')}>
            <ArrowUpToLine />
            {t('Start')}
          </ToolButton>
          <ToolButton active={from === 'end'} onClick={() => setFrom('end')}>
            <ArrowDownToLine />
            {t('End')}
          </ToolButton>
        </ToolGroup>
      )}
    </>
  );

  const notice =
    partial &&
    (data.part === 'end' ? (
      <DocumentNotice>{total ? t('Showing the last {size} of {total}.', { size, total }) : t('Showing the last {size}.', { size })}</DocumentNotice>
    ) : (
      <DocumentNotice>{total ? t('Showing the first {size} of {total}.', { size, total }) : t('Showing the first {size}.', { size })}</DocumentNotice>
    ));

  let body;
  if (isLoading || !data) body = <DocumentLoading />;
  else if (showRendered && format === 'markdown') body = <MarkdownBody text={data.text} />;
  else if (showRendered && table) body = <CsvTable text={data.text} tsv={format === 'tsv'} />;
  else if (format === 'code' || format === 'markdown') body = <CodeBody text={data.text} language={format === 'markdown' ? 'markdown' : codeLanguageOf(item.name)} wrap={wrap} />;
  else
    body = (
      <pre ref={plainRef} className={wrap ? 'whitespace-pre-wrap break-words p-4 font-mono text-[13px] leading-relaxed text-[#f1f5f9] sm:p-6' : 'w-max min-w-full p-4 font-mono text-[13px] leading-relaxed text-[#f1f5f9] sm:p-6'}>
        {data.text}
      </pre>
    );

  return (
    <DocumentFrame toolbar={toolbar} notice={notice} bodyClassName={showRendered && table ? 'overflow-hidden' : undefined}>
      <Suspense fallback={<DocumentLoading />}>{body}</Suspense>
    </DocumentFrame>
  );
}
