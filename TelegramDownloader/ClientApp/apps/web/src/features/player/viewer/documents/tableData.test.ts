import { describe, expect, it } from 'vitest';
import { cellText, parseDelimited } from './tableData';

describe('parseDelimited', () => {
  it('detects the semicolon of Spanish CSV files', () => {
    expect(parseDelimited('Nombre;Importe\nAna;1,5\n', false)).toEqual([
      ['Nombre', 'Importe'],
      ['Ana', '1,5']
    ]);
  });

  it('keeps quoted delimiters and line breaks inside a cell', () => {
    expect(parseDelimited('a,b\n"x, y","line 1\nline 2"', false)).toEqual([
      ['a', 'b'],
      ['x, y', 'line 1\nline 2']
    ]);
  });

  it('splits TSV on tabs only', () => {
    expect(parseDelimited('a,b\tc', true)).toEqual([['a,b', 'c']]);
  });

  it('skips empty lines', () => {
    expect(parseDelimited('a\n\n\nb\n', false)).toEqual([['a'], ['b']]);
  });
});

describe('cellText', () => {
  it('shows dates without a time as dates, in the user locale', () => {
    expect(cellText(new Date(Date.UTC(2024, 0, 31)), 'es-ES')).toBe('31/1/2024');
  });

  it('shows the time of dates that have one', () => {
    expect(cellText(new Date(Date.UTC(2024, 0, 31, 9, 30)), 'es-ES')).toContain('9:30');
  });

  it('shows numbers in the locale, without grouping or rounding them', () => {
    expect(cellText(1234.5, 'es-ES')).toBe('1234,5');
    expect(cellText(0.1 + 0.2, 'en-US')).toBe('0.3');
  });

  it('shows empty cells as nothing and booleans as Excel does', () => {
    expect(cellText(null, 'es-ES')).toBe('');
    expect(cellText(true, 'es-ES')).toBe('TRUE');
  });
});
