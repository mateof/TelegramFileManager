import { useQuery } from '@tanstack/react-query';
import readXlsxFile from 'read-excel-file/browser';
import { useState } from 'react';
import { getLocale, t } from '@/i18n';
import type { ViewerItem } from '../../public';
import { DownloadCard } from '../DocumentViews';
import { DataTable } from './DataTable';
import { DocumentFrame, DocumentLoading, ToolButton, ToolGroup } from './DocumentFrame';
import { fetchBlob, TooLargeError } from './fetchDocument';
import { cellText, type Cell } from './tableData';

/** An Excel workbook (.xlsx): one tab per sheet, values only (no formatting or formulas). */
export default function SheetView({ item }: { item: ViewerItem }) {
  const [active, setActive] = useState(0);
  const { data, isLoading, error } = useQuery({
    queryKey: ['player', 'document-xlsx', item.url],
    staleTime: 5 * 60_000,
    retry: (count, e) => !(e instanceof TooLargeError) && count < 1,
    queryFn: async ({ signal }) => {
      const blob = await fetchBlob(item.url, { size: item.size, signal });
      const sheets = await readXlsxFile(blob);
      const locale = getLocale();
      return sheets.map((s) => ({ name: s.sheet, rows: s.data.map((row) => row.map((cell) => cellText(cell as Cell, locale))) }));
    }
  });

  if (error)
    return <DownloadCard item={item} reason={error instanceof TooLargeError ? t('This file is too large to preview.') : t('The file could not be loaded')} />;
  const sheet = data?.[Math.min(active, data.length - 1)];

  return (
    <DocumentFrame
      bodyClassName="overflow-hidden"
      toolbar={
        data && data.length > 1 ? (
          <ToolGroup label={t('Sheets')}>
            <div className="flex max-w-full flex-wrap gap-1">
              {data.map((s, i) => (
                <ToolButton key={s.name + i} active={i === active} onClick={() => setActive(i)}>
                  {s.name}
                </ToolButton>
              ))}
            </div>
          </ToolGroup>
        ) : undefined
      }
    >
      {isLoading || !sheet ? <DocumentLoading /> : <DataTable key={active} rows={sheet.rows} />}
    </DocumentFrame>
  );
}
