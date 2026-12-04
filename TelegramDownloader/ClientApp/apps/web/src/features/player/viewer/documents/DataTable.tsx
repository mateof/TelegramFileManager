import { useVirtualizer } from '@tanstack/react-virtual';
import { useRef } from 'react';
import { t } from '@/i18n';

const ROW_HEIGHT = 30;

/**
 * Rows of a CSV or a spreadsheet as a table: the first row is the sticky
 * header, rows are virtualized (big sheets scroll smoothly), long cells are
 * cut with the full value in the tooltip.
 */
export function DataTable({ rows }: { rows: string[][] }) {
  const scrollRef = useRef<HTMLDivElement>(null);
  const [header = [], ...body] = rows;
  const columns = rows.reduce((max, r) => Math.max(max, r.length), 0);
  const virtualizer = useVirtualizer({
    count: body.length,
    getScrollElement: () => scrollRef.current,
    estimateSize: () => ROW_HEIGHT,
    overscan: 12
  });

  if (rows.length === 0) return <p className="p-6 text-sm text-white/60">{t('The sheet is empty.')}</p>;

  const items = virtualizer.getVirtualItems();
  const padTop = items[0]?.start ?? 0;
  const padBottom = virtualizer.getTotalSize() - (items.at(-1)?.end ?? 0);
  const cells = (row: string[]) => Array.from({ length: columns }, (_, i) => row[i] ?? '');

  return (
    <div ref={scrollRef} className="size-full overflow-auto" data-no-player-keys>
      <table className="min-w-full border-separate border-spacing-0 text-[13px] text-[#f1f5f9]">
        <thead className="sticky top-0 z-[1] bg-[#111827]">
          <tr>
            <th className="sticky left-0 z-[2] border-b border-r border-white/10 bg-[#111827] px-2 text-right font-normal text-white/40">#</th>
            {cells(header).map((cell, i) => (
              <th key={i} title={cell} className="max-w-[22rem] truncate border-b border-r border-white/10 px-3 py-1.5 text-left font-semibold">
                {cell}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {padTop > 0 && <tr style={{ height: padTop }} aria-hidden />}
          {items.map((v) => (
            <tr key={v.key} style={{ height: ROW_HEIGHT }} className="even:bg-white/[0.03] hover:bg-white/[0.07]">
              <td className="sticky left-0 border-r border-white/10 bg-[#0b1120] px-2 text-right tabular-nums text-white/40">{v.index + 2}</td>
              {cells(body[v.index]).map((cell, i) => (
                <td key={i} title={cell} className="max-w-[22rem] truncate whitespace-nowrap border-r border-white/5 px-3">
                  {cell}
                </td>
              ))}
            </tr>
          ))}
          {padBottom > 0 && <tr style={{ height: padBottom }} aria-hidden />}
        </tbody>
      </table>
    </div>
  );
}
