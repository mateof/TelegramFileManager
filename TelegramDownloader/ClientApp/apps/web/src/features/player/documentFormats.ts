/**
 * Which document viewer opens a file, from its name (and MIME type when
 * there is no extension). Pure and small: used by every place that opens the
 * viewer; the viewers themselves are lazy chunks.
 */
export type DocumentFormat = 'pdf' | 'markdown' | 'csv' | 'tsv' | 'xlsx' | 'docx' | 'code' | 'text';

/** Highlight.js language of each source/config extension. */
const CODE_LANGUAGES: Record<string, string> = {
  json: 'json',
  jsonc: 'json',
  xml: 'xml',
  html: 'xml',
  htm: 'xml',
  xhtml: 'xml',
  plist: 'xml',
  yml: 'yaml',
  yaml: 'yaml',
  toml: 'ini',
  ini: 'ini',
  cfg: 'ini',
  conf: 'ini',
  properties: 'properties',
  css: 'css',
  scss: 'scss',
  js: 'javascript',
  mjs: 'javascript',
  cjs: 'javascript',
  jsx: 'javascript',
  ts: 'typescript',
  tsx: 'typescript',
  py: 'python',
  sh: 'bash',
  bash: 'bash',
  zsh: 'bash',
  ps1: 'powershell',
  bat: 'dos',
  cmd: 'dos',
  sql: 'sql',
  cs: 'csharp',
  java: 'java',
  kt: 'kotlin',
  kts: 'kotlin',
  go: 'go',
  rs: 'rust',
  c: 'c',
  h: 'c',
  cpp: 'cpp',
  cc: 'cpp',
  hpp: 'cpp',
  php: 'php',
  rb: 'ruby',
  lua: 'lua',
  diff: 'diff',
  patch: 'diff'
};

/** Plain text: shown as is (logs, subtitles, notes...). */
const PLAIN_TEXT = new Set(['txt', 'text', 'log', 'out', 'nfo', 'srt', 'vtt', 'ass', 'lrc', 'cue', 'env', 'csproj', 'sln', 'gitignore']);

const BY_EXTENSION: Record<string, DocumentFormat> = {
  pdf: 'pdf',
  md: 'markdown',
  markdown: 'markdown',
  csv: 'csv',
  tsv: 'tsv',
  xlsx: 'xlsx',
  xlsm: 'xlsx',
  docx: 'docx'
};

const BY_MIME: Record<string, DocumentFormat> = {
  'application/pdf': 'pdf',
  'text/markdown': 'markdown',
  'text/csv': 'csv',
  'text/tab-separated-values': 'tsv',
  'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet': 'xlsx',
  'application/vnd.openxmlformats-officedocument.wordprocessingml.document': 'docx',
  'application/json': 'code',
  'application/xml': 'code',
  'text/xml': 'code'
};

/** Lower-case extension of a file name, without the dot ('' when none). */
export function extensionOfName(name: string | undefined | null): string {
  if (!name) return '';
  const slash = Math.max(name.lastIndexOf('/'), name.lastIndexOf('\\'));
  const base = name.slice(slash + 1);
  const dot = base.lastIndexOf('.');
  // ".gitignore" has no extension but is named after one
  if (dot === 0) return base.slice(1).toLowerCase();
  return dot > 0 ? base.slice(dot + 1).toLowerCase() : '';
}

/** The viewer of a file, or null when there is none (old Office formats, archives...). */
export function documentFormatOf(name: string | undefined | null, mimeType?: string | null): DocumentFormat | null {
  const ext = extensionOfName(name);
  if (ext) {
    if (BY_EXTENSION[ext]) return BY_EXTENSION[ext];
    if (CODE_LANGUAGES[ext]) return 'code';
    if (PLAIN_TEXT.has(ext)) return 'text';
  }
  const mime = (mimeType ?? '').toLowerCase().split(';')[0].trim();
  if (BY_MIME[mime]) return BY_MIME[mime];
  if (!ext && mime.startsWith('text/')) return 'text';
  return null;
}

/** Highlight.js language for a `code` file (undefined: no highlighting). */
export function codeLanguageOf(name: string | undefined | null): string | undefined {
  return CODE_LANGUAGES[extensionOfName(name)];
}

/** The viewer kind a document opens with (`document`: Word and Excel). */
export function documentViewerKind(name: string | undefined | null, mimeType?: string | null): 'pdf' | 'text' | 'document' | null {
  const format = documentFormatOf(name, mimeType);
  if (!format) return null;
  if (format === 'pdf') return 'pdf';
  if (format === 'xlsx' || format === 'docx') return 'document';
  return 'text';
}
