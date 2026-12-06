import { lazy, Suspense } from 'react';
import { documentFormatOf } from '../../documentFormats';
import type { ViewerItem } from '../../public';
import { DownloadCard } from '../DocumentViews';
import { DocumentLoading } from './DocumentFrame';

// Each viewer is its own chunk: opening a .txt does not download pdf.js
const PdfView = lazy(() => import('./PdfView'));
const TextDocumentView = lazy(() => import('./TextDocumentView'));
const SheetView = lazy(() => import('./SheetView'));
const DocxView = lazy(() => import('./DocxView'));

/** PDF, Word, Excel, Markdown, CSV, code and plain text in the viewer. */
export default function DocumentView({ item }: { item: ViewerItem }) {
  const format = documentFormatOf(item.name, item.mimeType) ?? (item.kind === 'pdf' ? 'pdf' : item.kind === 'text' ? 'text' : null);
  let view;
  switch (format) {
    case 'pdf':
      view = <PdfView item={item} />;
      break;
    case 'xlsx':
      view = <SheetView item={item} />;
      break;
    case 'docx':
      view = <DocxView item={item} />;
      break;
    case 'text':
    case 'code':
    case 'markdown':
    case 'csv':
    case 'tsv':
      view = <TextDocumentView item={item} format={format} />;
      break;
    default:
      return <DownloadCard item={item} />;
  }
  return <Suspense fallback={<DocumentLoading />}>{view}</Suspense>;
}
