import { cn } from '@tfm/ui';
import { useMemo } from 'react';
import { highlightCode } from './highlight';
import './documents.css';

/** A source or config file with syntax colours (plain when too long or unknown). */
export default function CodeBody({ text, language, wrap }: { text: string; language?: string; wrap: boolean }) {
  const html = useMemo(() => highlightCode(text, language), [text, language]);
  const className = cn('tfm-code p-4 font-mono text-[13px] leading-relaxed text-[#f1f5f9] sm:p-6', wrap ? 'whitespace-pre-wrap break-words' : 'w-max min-w-full');
  // highlight.js escapes the text: its HTML only adds the colour spans
  if (html !== null) return <pre className={className}><code className="hljs" dangerouslySetInnerHTML={{ __html: html }} /></pre>;
  return <pre className={className}>{text}</pre>;
}
