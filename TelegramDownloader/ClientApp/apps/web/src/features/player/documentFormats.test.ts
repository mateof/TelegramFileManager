import { describe, expect, it } from 'vitest';
import { codeLanguageOf, documentFormatOf, documentViewerKind, extensionOfName } from './documentFormats';

describe('documentFormatOf', () => {
  it('knows the documents by extension, in any case', () => {
    expect(documentFormatOf('Manual.PDF')).toBe('pdf');
    expect(documentFormatOf('README.md')).toBe('markdown');
    expect(documentFormatOf('notes.markdown')).toBe('markdown');
    expect(documentFormatOf('data.csv')).toBe('csv');
    expect(documentFormatOf('data.tsv')).toBe('tsv');
    expect(documentFormatOf('Budget.xlsx')).toBe('xlsx');
    expect(documentFormatOf('Report.docx')).toBe('docx');
  });

  it('opens logs, subtitles and notes as plain text', () => {
    expect(documentFormatOf('server.log')).toBe('text');
    expect(documentFormatOf('movie.srt')).toBe('text');
    expect(documentFormatOf('release.nfo')).toBe('text');
    expect(documentFormatOf('todo.txt')).toBe('text');
  });

  it('opens source and config files as code', () => {
    expect(documentFormatOf('appsettings.json')).toBe('code');
    expect(documentFormatOf('docker-compose.yml')).toBe('code');
    expect(documentFormatOf('script.py')).toBe('code');
  });

  it('has no viewer for the old Office formats nor for archives', () => {
    expect(documentFormatOf('Old.doc')).toBeNull();
    expect(documentFormatOf('Old.xls')).toBeNull();
    expect(documentFormatOf('Slides.ppt')).toBeNull();
    expect(documentFormatOf('backup.zip')).toBeNull();
  });

  it('falls back to the MIME type of files without an extension', () => {
    expect(documentFormatOf('attachment', 'application/pdf')).toBe('pdf');
    expect(documentFormatOf('attachment', 'text/plain; charset=utf-8')).toBe('text');
    expect(documentFormatOf(null, 'application/vnd.openxmlformats-officedocument.wordprocessingml.document')).toBe('docx');
  });

  it('trusts the extension over the MIME type', () => {
    expect(documentFormatOf('notes.md', 'text/plain')).toBe('markdown');
  });
});

describe('documentViewerKind', () => {
  it('is pdf, document (Word and Excel) or text', () => {
    expect(documentViewerKind('a.pdf')).toBe('pdf');
    expect(documentViewerKind('a.docx')).toBe('document');
    expect(documentViewerKind('a.xlsx')).toBe('document');
    expect(documentViewerKind('a.md')).toBe('text');
    expect(documentViewerKind('a.csv')).toBe('text');
    expect(documentViewerKind('a.log')).toBe('text');
    expect(documentViewerKind('a.rar')).toBeNull();
  });
});

describe('codeLanguageOf', () => {
  it('gives the highlighting language of code files only', () => {
    expect(codeLanguageOf('Program.cs')).toBe('csharp');
    expect(codeLanguageOf('config.toml')).toBe('ini');
    expect(codeLanguageOf('server.log')).toBeUndefined();
  });
});

describe('extensionOfName', () => {
  it('reads the last extension of the file name, not of a folder', () => {
    expect(extensionOfName('archive.tar.gz')).toBe('gz');
    expect(extensionOfName('/var/my.folder/README')).toBe('');
    expect(extensionOfName('.gitignore')).toBe('gitignore');
  });
});
