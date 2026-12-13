import type { ApiLibraryCreditDto, ApiLibraryItemDetailDto, ApiLibraryVideoDto } from '@tfm/api-client';
import { getLanguage, t } from '@/i18n';
import { pickTrailers } from './libraryModel';

/** The trailers of a title for the app language (else Spanish, else English). */
export function trailersFor(item: Pick<ApiLibraryItemDetailDto, 'videos'>): ApiLibraryVideoDto[] {
  return pickTrailers(item.videos, getLanguage());
}

/** What a person did in a title: the character, or the job. */
export function creditCaption(credit: Pick<ApiLibraryCreditDto, 'role' | 'character' | 'job' | 'episodeCount'>): string {
  if (credit.role === 'actor') {
    const episodes = credit.episodeCount ? t('{count} episodes', { count: credit.episodeCount }) : '';
    return [credit.character, episodes].filter(Boolean).join(' · ');
  }
  return roleLabel(credit.role);
}

export function roleLabel(role: string): string {
  switch (role) {
    case 'actor':
      return t('Cast');
    case 'director':
      return t('Director');
    case 'writer':
      return t('Writer');
    case 'creator':
      return t('Creator');
    default:
      return role;
  }
}
