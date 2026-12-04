import Markdown, { type Components } from 'react-markdown';
import remarkGfm from 'remark-gfm';
import { highlightCode } from './highlight';
import './documents.css';

/** Fenced code blocks highlighted like code files; inline code stays plain. */
function Code({ className, children, ...rest }: React.ComponentProps<'code'>) {
  const language = /language-([\w#+-]+)/.exec(className ?? '')?.[1]?.toLowerCase();
  const text = String(children ?? '');
  const html = language ? highlightCode(text.replace(/\n$/, ''), language) : null;
  if (html !== null) return <code {...rest} className={`hljs ${className ?? ''}`} dangerouslySetInnerHTML={{ __html: html }} />;
  return (
    <code {...rest} className={className}>
      {children}
    </code>
  );
}

const components: Components = {
  // Links leave the app in a new tab; react-markdown already drops javascript: URLs
  a: ({ node: _node, ...props }) => <a {...props} target="_blank" rel="noopener noreferrer" />,
  img: ({ node: _node, alt, ...props }) => <img {...props} alt={alt ?? ''} loading="lazy" referrerPolicy="no-referrer" />,
  code: ({ node: _node, ...props }) => <Code {...props} />
};

/**
 * A Markdown document (GitHub flavour: tables, task lists, strikethrough,
 * autolinks). Raw HTML in the file is not rendered, so a document cannot run
 * scripts or restyle the app.
 */
export default function MarkdownBody({ text }: { text: string }) {
  return (
    <article className="tfm-markdown mx-auto max-w-3xl px-5 py-6 sm:px-8 sm:py-8">
      <Markdown remarkPlugins={[remarkGfm]} components={components}>
        {text}
      </Markdown>
    </article>
  );
}
