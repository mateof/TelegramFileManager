const SAFE_LINK = /^(https?:|mailto:|#)/i;

/**
 * Keeps only harmless links in the rendered document: web, mail and
 * in-document anchors open (outside the app in a new tab); anything else
 * (javascript:, file:...) loses its href.
 */
export function sanitizeLinks(root: HTMLElement): void {
  for (const a of root.querySelectorAll('a')) {
    const href = a.getAttribute('href')?.trim() ?? '';
    if (!SAFE_LINK.test(href)) {
      a.removeAttribute('href');
      continue;
    }
    if (!href.startsWith('#')) {
      a.target = '_blank';
      a.rel = 'noopener noreferrer';
    }
  }
}
