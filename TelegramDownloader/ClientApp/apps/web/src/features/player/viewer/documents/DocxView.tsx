import { useQuery } from '@tanstack/react-query';
import { renderAsync } from 'docx-preview';
import { useEffect, useRef, useState } from 'react';
import { t } from '@/i18n';
import type { ViewerItem } from '../../public';
import { DownloadCard } from '../DocumentViews';
import { DocumentFrame, DocumentLoading } from './DocumentFrame';
import { fetchBlob, TooLargeError } from './fetchDocument';
import { sanitizeLinks } from './sanitizeLinks';
import './documents.css';

/** Scales the pages down (never up) so a whole page width fits, like a phone document reader. */
function fitPages(body: HTMLElement): void {
  const wrapper = body.querySelector<HTMLElement>('.docx-wrapper');
  const page = wrapper?.querySelector<HTMLElement>('section.docx');
  const available = body.parentElement?.clientWidth;
  if (!wrapper || !page || !available) return;
  const zoom = Math.min(1, (available - 16) / page.offsetWidth);
  wrapper.style.zoom = zoom < 1 ? String(zoom) : '';
}

/** A Word document (.docx) drawn as pages, with its text, tables and pictures. */
export default function DocxView({ item }: { item: ViewerItem }) {
  const bodyRef = useRef<HTMLDivElement>(null);
  const styleRef = useRef<HTMLDivElement>(null);
  const [renderFailed, setRenderFailed] = useState(false);
  const [rendered, setRendered] = useState(false);

  const { data: blob, error } = useQuery({
    queryKey: ['player', 'document-docx', item.url],
    staleTime: 5 * 60_000,
    retry: (count, e) => !(e instanceof TooLargeError) && count < 1,
    queryFn: ({ signal }) => fetchBlob(item.url, { size: item.size, signal })
  });

  useEffect(() => {
    const body = bodyRef.current;
    const styles = styleRef.current;
    if (!blob || !body || !styles) return;
    let cancelled = false;
    renderAsync(blob, body, styles, {
      inWrapper: true,
      breakPages: true,
      ignoreLastRenderedPageBreak: true,
      // Embedded HTML/MHT parts of the document are not shown
      renderAltChunks: false,
      // Pictures as data: URLs (no object URLs left to revoke)
      useBase64URL: true,
      experimental: false
    })
      .then(() => {
        if (cancelled) return;
        sanitizeLinks(body);
        fitPages(body);
        setRendered(true);
      })
      .catch(() => !cancelled && setRenderFailed(true));
    const resize = new ResizeObserver(() => fitPages(body));
    if (body.parentElement) resize.observe(body.parentElement);
    return () => {
      cancelled = true;
      resize.disconnect();
      body.replaceChildren();
      styles.replaceChildren();
    };
  }, [blob]);

  if (error || renderFailed)
    return <DownloadCard item={item} reason={error instanceof TooLargeError ? t('This file is too large to preview.') : t('The file could not be loaded')} />;

  return (
    <DocumentFrame>
      {!rendered && <DocumentLoading />}
      <div ref={styleRef} hidden />
      <div ref={bodyRef} className="tfm-docx text-black" />
    </DocumentFrame>
  );
}
