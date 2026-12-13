import type { ApiLibraryPersonCreditDto, ApiLibraryPersonDto } from '@tfm/api-client';
import { Button, EmptyState, Skeleton } from '@tfm/ui';
import { ArrowLeft, Clapperboard, TriangleAlert, UserRound } from 'lucide-react';
import { useEffect, useState, type ReactNode } from 'react';
import { useNavigate, useParams } from 'react-router';
import { getLanguage, LANGUAGES, t } from '@/i18n';
import { errorMessage } from '@/lib/api';
import { PosterCard, PosterSkeleton } from '../components/Cards';
import { roleLabel } from '../credits';
import { LibraryDisabled } from '../components/LibraryChrome';
import { LibraryImage } from '../components/LibraryImage';
import '../library.css';
import { ageOf, isLibraryDisabled } from '../libraryModel';
import { usePerson } from '../queries';

/** `/library/people/:id`: a person of the cast or the crew and the titles of the library they are in. */
export default function LibraryPersonPage() {
  const { id = '' } = useParams();
  const person = usePerson(id);
  const navigate = useNavigate();

  useEffect(() => {
    if (person.data) document.title = `${person.data.name} · TFM`;
  }, [person.data]);

  if (isLibraryDisabled(person.error)) return <LibraryDisabled />;
  if (person.isError) {
    return (
      <div className="mx-auto max-w-3xl p-6">
        <EmptyState
          icon={<TriangleAlert />}
          title={t('Could not load the person')}
          description={errorMessage(person.error)}
          action={
            <>
              <Button variant="secondary" onClick={() => void navigate(-1)}>
                {t('Back')}
              </Button>
              <Button onClick={() => void person.refetch()}>{t('Retry')}</Button>
            </>
          }
        />
      </div>
    );
  }

  return (
    <div className="tfm-library mx-auto flex w-full max-w-6xl flex-col gap-8 p-4 sm:p-6 lg:p-10">
      <button type="button" onClick={() => void navigate(-1)} className="inline-flex w-fit items-center gap-1.5 rounded-full bg-surface-2 px-3 py-1.5 text-sm text-fg-muted hover:text-fg">
        <ArrowLeft className="size-4" />
        {t('Back')}
      </button>
      {person.isPending ? <HeaderSkeleton /> : <Header person={person.data} />}
      <section className="flex flex-col gap-4">
        <h2 className="text-lg font-semibold tracking-tight text-fg">{t('In your library')}</h2>
        {person.isPending ? (
          <Grid>
            {Array.from({ length: 6 }, (_, i) => (
              <PosterSkeleton key={i} />
            ))}
          </Grid>
        ) : person.data.credits.length === 0 ? (
          <EmptyState icon={<Clapperboard />} title={t('Nothing of them in your library')} description={t('None of your movies or series has this person in its cast or crew.')} />
        ) : (
          <Grid>
            {person.data.credits.map((c) => (
              <CreditTile key={c.item.id} credit={c} />
            ))}
          </Grid>
        )}
      </section>
    </div>
  );
}

function formatDate(iso: string | null): string | null {
  if (!iso) return null;
  const locale = LANGUAGES.find((l) => l.code === getLanguage())?.locale;
  return new Date(iso).toLocaleDateString(locale, { year: 'numeric', month: 'long', day: 'numeric', timeZone: 'UTC' });
}

function departmentLabel(department: string | null): string | null {
  switch (department) {
    case 'Acting':
      return t('Actor or actress');
    case 'Directing':
      return t('Director');
    case 'Writing':
      return t('Writer');
    case 'Production':
      return t('Production');
    default:
      return department;
  }
}

function Header({ person }: { person: ApiLibraryPersonDto }) {
  const [expanded, setExpanded] = useState(false);
  const age = ageOf(person.birthday, person.deathday);
  const born = formatDate(person.birthday);
  const died = formatDate(person.deathday);
  const long = (person.biography?.length ?? 0) > 600;
  return (
    <header className="flex flex-col gap-6 sm:flex-row sm:items-start">
      <div className="w-40 shrink-0 overflow-hidden rounded-2xl bg-surface-2 shadow-elevated ring-1 ring-white/10 lg:w-52">
        {person.profileUrl ? (
          <LibraryImage src={person.profileUrl} alt={person.name} size="w342" eager className="aspect-[2/3] w-full" />
        ) : (
          <div className="flex aspect-[2/3] w-full items-center justify-center text-fg-subtle">
            <UserRound className="size-14" />
          </div>
        )}
      </div>
      <div className="flex min-w-0 flex-col gap-3">
        <h1 className="text-3xl font-bold tracking-tight text-fg sm:text-4xl">{person.name}</h1>
        <dl className="flex flex-wrap gap-x-6 gap-y-1 text-sm text-fg-muted">
          {person.knownForDepartment && (
            <div className="flex gap-1.5">
              <dt className="text-fg-subtle">{t('Known for')}</dt>
              <dd>{departmentLabel(person.knownForDepartment)}</dd>
            </div>
          )}
          {born && (
            <div className="flex gap-1.5">
              <dt className="text-fg-subtle">{t('Born')}</dt>
              <dd>
                {born}
                {!died && age != null ? ` (${t('{count} years', { count: age })})` : ''}
                {person.placeOfBirth ? ` · ${person.placeOfBirth}` : ''}
              </dd>
            </div>
          )}
          {died && (
            <div className="flex gap-1.5">
              <dt className="text-fg-subtle">{t('Died')}</dt>
              <dd>
                {died}
                {age != null ? ` (${t('{count} years', { count: age })})` : ''}
              </dd>
            </div>
          )}
        </dl>
        {person.biography && (
          <div className="max-w-3xl">
            <p className={expanded || !long ? 'whitespace-pre-line text-sm leading-relaxed text-fg-muted' : 'line-clamp-6 whitespace-pre-line text-sm leading-relaxed text-fg-muted'}>{person.biography}</p>
            {long && (
              <Button size="xs" variant="ghost" className="mt-1 px-0" onClick={() => setExpanded((e) => !e)}>
                {expanded ? t('Show less') : t('Read more')}
              </Button>
            )}
          </div>
        )}
      </div>
    </header>
  );
}

function HeaderSkeleton() {
  return (
    <div className="flex flex-col gap-6 sm:flex-row">
      <Skeleton className="aspect-[2/3] w-40 rounded-2xl lg:w-52" />
      <div className="flex flex-1 flex-col gap-3">
        <Skeleton className="h-9 w-64" />
        <Skeleton className="h-4 w-80" />
        <Skeleton className="h-24 w-full max-w-3xl" />
      </div>
    </div>
  );
}

/** A title of the person, with what they did in it. */
function CreditTile({ credit }: { credit: ApiLibraryPersonCreditDto }) {
  const parts = [
    credit.character,
    ...credit.roles.filter((r) => r !== 'actor').map((r) => roleLabel(r)),
    credit.episodeCount ? t('{count} episodes', { count: credit.episodeCount }) : null
  ].filter(Boolean);
  return (
    <div className="flex flex-col gap-1">
      <PosterCard item={credit.item} />
      {parts.length > 0 && <p className="line-clamp-2 px-0.5 text-xs text-fg-subtle">{parts.join(' · ')}</p>}
    </div>
  );
}

function Grid({ children }: { children: ReactNode }) {
  return <div className="grid grid-cols-[repeat(auto-fill,minmax(8.5rem,1fr))] gap-x-4 gap-y-6 sm:grid-cols-[repeat(auto-fill,minmax(10rem,1fr))]">{children}</div>;
}
