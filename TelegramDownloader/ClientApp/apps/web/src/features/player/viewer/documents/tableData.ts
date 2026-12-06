import Papa from 'papaparse';

/** Rows of a CSV (delimiter detected: comma, semicolon...) or TSV text. */
export function parseDelimited(text: string, tsv: boolean): string[][] {
  const result = Papa.parse<string[]>(text, { delimiter: tsv ? '\t' : '', skipEmptyLines: 'greedy' });
  return result.data;
}

export type Cell = string | number | boolean | Date | null;

/** A cell as text: dates and numbers in the user's locale. */
export function cellText(value: Cell, locale: string): string {
  if (value === null || value === undefined) return '';
  if (value instanceof Date) {
    const hasTime = value.getUTCHours() || value.getUTCMinutes() || value.getUTCSeconds();
    return hasTime
      ? value.toLocaleString(locale, { timeZone: 'UTC' })
      : value.toLocaleDateString(locale, { timeZone: 'UTC' });
  }
  if (typeof value === 'number') return value.toLocaleString(locale, { maximumFractionDigits: 10, useGrouping: false });
  if (typeof value === 'boolean') return value ? 'TRUE' : 'FALSE';
  return String(value);
}
