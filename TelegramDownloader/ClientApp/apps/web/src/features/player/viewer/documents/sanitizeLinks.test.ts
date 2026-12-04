import { describe, expect, it } from 'vitest';
import { sanitizeLinks } from './sanitizeLinks';

function render(html: string): HTMLElement {
  const root = document.createElement('div');
  root.innerHTML = html;
  sanitizeLinks(root);
  return root;
}

describe('sanitizeLinks', () => {
  it('opens web links outside the app, in a new tab', () => {
    const a = render('<a href="https://example.com">x</a>').querySelector('a')!;
    expect(a.getAttribute('href')).toBe('https://example.com');
    expect(a.target).toBe('_blank');
    expect(a.rel).toBe('noopener noreferrer');
  });

  it('removes script and file links', () => {
    const root = render('<a href="javascript:alert(1)">a</a><a href=" JavaScript:x">b</a><a href="file:///C:/x">c</a>');
    for (const a of root.querySelectorAll('a')) expect(a.hasAttribute('href')).toBe(false);
  });

  it('keeps links inside the document where they are', () => {
    const a = render('<a href="#section-2">x</a>').querySelector('a')!;
    expect(a.getAttribute('href')).toBe('#section-2');
    expect(a.target).toBe('');
  });
});
