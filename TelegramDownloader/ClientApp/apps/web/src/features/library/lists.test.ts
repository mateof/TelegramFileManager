import { describe, expect, it } from 'vitest';
import { browseLinkOf, filterSummary } from './lists';

describe('smart lists of documentaries', () => {
  it('open the documentaries to change their filter', () => {
    expect(browseLinkOf({ kind: 'documentary', genre: 'Historia' }, 'l1')).toMatch(/^\/library\/documentaries\?genre=Historia&.*list=l1$/);
    expect(browseLinkOf({ kind: 'movie' }, 'l1')).toMatch(/^\/library\/movies\?/);
    expect(browseLinkOf(null, 'l1')).toMatch(/^\/library\/all\?/);
  });

  it('say they keep documentaries', () => {
    expect(filterSummary({ kind: 'documentary' }, (k) => (k === 'documentary' ? 'Documentaries' : k))).toBe('Documentaries');
  });
});
