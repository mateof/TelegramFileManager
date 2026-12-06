import { useMemo } from 'react';
import { DataTable } from './DataTable';
import { parseDelimited } from './tableData';

export default function CsvTable({ text, tsv }: { text: string; tsv: boolean }) {
  const rows = useMemo(() => parseDelimited(text, tsv), [text, tsv]);
  return <DataTable rows={rows} />;
}
