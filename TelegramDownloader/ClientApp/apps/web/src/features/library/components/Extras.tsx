import type { ApiLibraryCollectionRefDto, ApiLibraryCreditDto, ApiLibraryVideoDto } from '@tfm/api-client';
import { Button, cn, Dialog, DialogContent } from '@tfm/ui';
import { ChevronRight, ExternalLink, Layers, UserRound } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { getLanguage, t } from '@/i18n';
import { creditCaption } from '../credits';
import { Row } from './Cards';
import { LibraryImage } from './LibraryImage';

const LANGUAGE_NAMES: Record<string, string> = { es: 'Español', gl: 'Galego', en: 'English' };

/**
 * Plays a trailer from YouTube or Vimeo (embedded; YouTube without cookies
 * until it plays), with the other trailers of the same language to choose
 * from and a link to open it at the site, for videos that cannot be embedded.
 */
export function TrailerDialog({ title, trailers, open, onClose }: { title: string; trailers: ApiLibraryVideoDto[]; open: boolean; onClose: () => void }) {
  const [index, setIndex] = useState(0);
  const video = trailers[Math.min(index, trailers.length - 1)];
  if (!video) return null;
  const src = `${video.embedUrl}?autoplay=1&rel=0&hl=${encodeURIComponent(getLanguage())}`;
  return (
    <Dialog
      open={open}
      onOpenChange={(o) => {
        if (!o) {
          onClose();
          setIndex(0);
        }
      }}
    >
      <DialogContent size="full" title={t('Trailer: {title}', { title })} description={video.name ?? undefined} className="max-w-5xl">
        <div className="flex flex-col gap-3 p-4 pt-0 sm:p-6 sm:pt-0">
          <div className="aspect-video w-full overflow-hidden rounded-xl bg-black">
            {open && (
              <iframe
                key={video.key}
                src={src}
                title={video.name ?? t('Trailer')}
                className="size-full"
                allow="autoplay; encrypted-media; picture-in-picture; fullscreen"
                allowFullScreen
                referrerPolicy="strict-origin-when-cross-origin"
              />
            )}
          </div>
          <div className="flex flex-wrap items-center gap-2">
            {trailers.length > 1 &&
              trailers.map((v, i) => (
                <Button key={v.key} size="xs" variant={i === index ? 'primary' : 'secondary'} onClick={() => setIndex(i)} title={v.name ?? undefined}>
                  {v.type === 'Teaser' ? t('Teaser {n}', { n: i + 1 }) : t('Trailer {n}', { n: i + 1 })}
                </Button>
              ))}
            <span className="text-xs text-fg-subtle">
              {video.language ? (LANGUAGE_NAMES[video.language] ?? video.language.toUpperCase()) : ''}
              {video.official ? ` · ${t('Official')}` : ''}
            </span>
            <Button size="xs" variant="ghost" asChild className="ml-auto">
              <a href={video.watchUrl} target="_blank" rel="noreferrer">
                <ExternalLink />
                {video.site === 'Vimeo' ? t('Open in Vimeo') : t('Open in YouTube')}
              </a>
            </Button>
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

/** Photo and name of a person, linking to their page. */
export function PersonCard({ credit, className }: { credit: ApiLibraryCreditDto; className?: string }) {
  const caption = creditCaption(credit);
  return (
    <Link
      to={`/library/people/${encodeURIComponent(credit.personId)}`}
      className={cn('group flex w-28 shrink-0 snap-start flex-col gap-2 rounded-xl outline-none focus-visible:ring-2 focus-visible:ring-ring sm:w-32', className)}
      title={caption ? `${credit.name} · ${caption}` : credit.name}
    >
      <div className="relative overflow-hidden rounded-xl bg-surface-2 shadow-soft ring-1 ring-white/5 transition-transform duration-300 group-hover:-translate-y-1">
        {credit.profileUrl ? (
          <LibraryImage src={credit.profileUrl} alt={credit.name} size="w185" className="aspect-[2/3] w-full" imgClassName="transition-transform duration-500 group-hover:scale-105" />
        ) : (
          <div className="flex aspect-[2/3] w-full items-center justify-center text-fg-subtle">
            <UserRound className="size-10" />
          </div>
        )}
      </div>
      <div className="min-w-0 px-0.5">
        <p className="truncate text-sm font-medium text-fg">{credit.name}</p>
        {caption && <p className="line-clamp-2 text-xs text-fg-subtle">{caption}</p>}
      </div>
    </Link>
  );
}

/** The cast of a title, in billing order. */
export function CastRow({ cast }: { cast: ApiLibraryCreditDto[] | undefined }) {
  if (!cast?.length) return null;
  return (
    <Row title={t('Cast')}>
      {cast.map((c) => (
        <PersonCard key={`${c.personId}:${c.role}`} credit={c} />
      ))}
    </Row>
  );
}

/** "Directed by X, Y · Written by Z" with links to their pages (over the backdrop). */
export function CrewLine({ crew }: { crew: ApiLibraryCreditDto[] | undefined }) {
  if (!crew?.length) return null;
  const groups = (['director', 'creator', 'writer'] as const)
    .map((role) => ({ role, people: crew.filter((c) => c.role === role) }))
    .filter((g) => g.people.length > 0);
  const label = (role: string, count: number) =>
    role === 'director' ? (count > 1 ? t('Directors') : t('Director')) : role === 'creator' ? (count > 1 ? t('Creators') : t('Creator')) : count > 1 ? t('Writers') : t('Writer');
  return (
    <dl className="flex flex-wrap gap-x-6 gap-y-1 text-sm text-white/80">
      {groups.map((g) => (
        <div key={g.role} className="flex min-w-0 gap-1.5">
          <dt className="text-white/50">{label(g.role, g.people.length)}</dt>
          <dd className="min-w-0">
            {g.people.map((p, i) => (
              <span key={p.personId}>
                {i > 0 && ', '}
                <Link to={`/library/people/${encodeURIComponent(p.personId)}`} className="hover:text-white hover:underline" title={p.job ?? undefined}>
                  {p.name}
                </Link>
              </span>
            ))}
          </dd>
        </div>
      ))}
    </dl>
  );
}

/** A movie of a saga: the saga, how many of its movies the library has, and a link to it. */
export function CollectionCard({ collection }: { collection: ApiLibraryCollectionRefDto | null | undefined }) {
  if (!collection) return null;
  return (
    <Link
      to={`/library/collections/${encodeURIComponent(collection.id)}`}
      className="group relative isolate flex items-center gap-4 overflow-hidden rounded-2xl border border-border p-4 shadow-soft outline-none focus-visible:ring-2 focus-visible:ring-ring"
    >
      <LibraryImage src={collection.backdropUrl ?? collection.posterUrl} alt="" size="w780" className="absolute inset-0 -z-10 size-full opacity-40 transition-opacity group-hover:opacity-55" />
      <div className="absolute inset-0 -z-10 bg-gradient-to-r from-bg via-bg/80 to-transparent" />
      <LibraryImage src={collection.posterUrl} alt="" size="w185" className="hidden aspect-[2/3] w-16 shrink-0 rounded-lg shadow-soft sm:block" />
      <div className="min-w-0 flex-1">
        <p className="flex items-center gap-1.5 text-xs font-semibold uppercase tracking-wide text-accent-300">
          <Layers className="size-3.5" />
          {t('Part of a saga')}
        </p>
        <p className="truncate text-lg font-semibold text-fg">{collection.name}</p>
        <p className="text-sm text-fg-muted">{collection.owned === 1 ? t('You have 1 movie of it') : t('You have {count} movies of it', { count: collection.owned })}</p>
      </div>
      <ChevronRight className="size-5 shrink-0 text-fg-subtle transition-transform group-hover:translate-x-0.5" />
    </Link>
  );
}
