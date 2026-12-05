import type { ApiBookProviderDto } from '@tfm/api-client';
import { isApiError } from '@tfm/api-client';
import { Badge, Button, Checkbox, cn, IconButton, Input, Progress, Select, Switch, toast } from '@tfm/ui';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, ArrowUpRight, BookAudio, KeyRound, Radar, Square } from 'lucide-react';
import { useId, useState } from 'react';
import { Link } from 'react-router';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { SettingRow, SettingsGroup, SwitchRow } from '../components/SettingRow';
import { settingsKeys } from '../model/useSettingsForm';
import type { FormSectionProps } from './types';

const AUDIBLE_REGIONS = ['es', 'us', 'uk', 'de', 'fr', 'it', 'ca', 'au', 'jp', 'in'] as const;
const scanKey = ['settings', 'audiobook-scan'] as const;

function providerHelp(id: string): string {
  if (id === 'itunes') return t('Official and free. Apple Books audiobooks: good covers and descriptions.');
  if (id === 'google') return t('Free; the key is optional (it raises the daily quota). Descriptions and ISBN in many languages.');
  if (id === 'openlibrary') return t('Free and open. Uneven data: useful as a fallback.');
  if (id === 'audible') return t('Narrators, series and chapters. It is not an official API: it may stop working.');
  return '';
}

/** The book sources: enabled, order and the optional Google key. Saved at once, not with the Save button. */
function Providers({ providers }: { providers: ApiBookProviderDto[] }) {
  const qc = useQueryClient();
  const [keys, setKeys] = useState<Record<string, string>>({});
  const save = useMutation({
    mutationFn: (changes: { id: string; enabled?: boolean; priority?: number; apiKey?: string }[]) => api.config.update({ audiobookProviders: changes }),
    onSuccess: (config) => {
      qc.setQueryData(settingsKeys.config, config);
      setKeys({});
    },
    onError: (error) => toast.error(t('Could not save the book sources'), { description: errorMessage(error) })
  });
  const ordered = [...providers].sort((a, b) => a.priority - b.priority);
  const move = (index: number, delta: number) => {
    const next = [...ordered];
    const [item] = next.splice(index, 1);
    next.splice(index + delta, 0, item);
    save.mutate(next.map((p, i) => ({ id: p.id, priority: i + 1 })));
  };

  return (
    <SettingRow id="audiobookProviders" stacked>
      <div className="flex flex-col gap-3">
        {ordered.map((p, i) => (
          <div key={p.id} className={cn('rounded-xl border border-border p-4 transition-opacity', !p.enabled && 'opacity-70')}>
            <div className="flex flex-wrap items-start justify-between gap-3">
              <div className="min-w-0 flex-1">
                <p className="flex flex-wrap items-center gap-2 text-sm font-semibold text-fg">
                  <span className="tabular-nums text-fg-subtle">{i + 1}.</span>
                  {p.name}
                  {p.apiKeySet && <Badge tone="success" dot>{t('Key set')}</Badge>}
                </p>
                <p className="mt-0.5 text-xs text-fg-muted">{providerHelp(p.id)}</p>
                <a href={p.website} target="_blank" rel="noopener noreferrer" className="mt-1 inline-flex items-center gap-0.5 text-xs text-accent-400 hover:text-accent-300">
                  {p.website.replace(/^https?:\/\//, '')} <ArrowUpRight className="size-3" />
                </a>
              </div>
              <div className="flex items-center gap-1">
                <IconButton size="sm" label={t('Move up')} disabled={i === 0 || save.isPending} onClick={() => move(i, -1)}>
                  <ArrowUp />
                </IconButton>
                <IconButton size="sm" label={t('Move down')} disabled={i === ordered.length - 1 || save.isPending} onClick={() => move(i, 1)}>
                  <ArrowDown />
                </IconButton>
                <Switch label={t('Enabled')} checked={p.enabled} disabled={save.isPending} onCheckedChange={(b) => save.mutate([{ id: p.id, enabled: b }])} />
              </div>
            </div>
            {p.keyUrl && (
              <div className="mt-3 flex flex-wrap items-center gap-2">
                <Input
                  type="password"
                  autoComplete="new-password"
                  leading={<KeyRound />}
                  aria-label={t('API key')}
                  placeholder={p.apiKey ?? t('API key (optional)')}
                  value={keys[p.id] ?? ''}
                  onChange={(e) => setKeys({ ...keys, [p.id]: e.target.value })}
                  className="min-w-56 flex-1"
                />
                <Button size="sm" variant="secondary" disabled={!keys[p.id] || save.isPending} onClick={() => save.mutate([{ id: p.id, apiKey: keys[p.id] }])}>
                  {t('Save key')}
                </Button>
                {p.apiKeySet && (
                  <Button size="sm" variant="ghost" disabled={save.isPending} onClick={() => save.mutate([{ id: p.id, apiKey: '' }])}>
                    {t('Clear the key')}
                  </Button>
                )}
                <a href={p.keyUrl} target="_blank" rel="noopener noreferrer" className="inline-flex items-center gap-0.5 text-xs text-accent-400 hover:text-accent-300">
                  {t('Get an API key')} <ArrowUpRight className="size-3" />
                </a>
              </div>
            )}
          </div>
        ))}
      </div>
    </SettingRow>
  );
}

function ScanRow({ enabled, dirty }: { enabled: boolean; dirty: boolean }) {
  const qc = useQueryClient();
  const [force, setForce] = useState(false);
  const scan = useQuery({
    queryKey: scanKey,
    queryFn: ({ signal }) => api.audiobooks.scanState(signal),
    refetchInterval: (q) => (q.state.data?.running ? 2000 : false)
  });
  const start = useMutation({
    mutationFn: () => api.audiobooks.scan({ force }),
    onSuccess: () => {
      toast.success(t('Audiobook scan started'));
      void qc.invalidateQueries({ queryKey: scanKey });
    },
    onError: (error) =>
      toast.error(isApiError(error) && error.code === 'already_running' ? t('A scan is already running') : t('Could not start the scan'), { description: errorMessage(error) })
  });
  const cancel = useMutation({
    mutationFn: () => api.audiobooks.cancelScan(),
    onSuccess: () => toast(t('Cancelling the scan...'))
  });
  const s = scan.data;
  const running = !!s?.running;
  const percent = s?.booksToProcess ? (s.booksProcessed / s.booksToProcess) * 100 : undefined;

  return (
    <SettingRow id="audiobookScan" stacked badge={running ? <Badge tone="info" dot>{t('Running')}</Badge> : undefined}>
      <div className="flex flex-col gap-3">
        {s ? (
          <div className="flex flex-col gap-2 rounded-xl border border-border p-3 text-sm">
            {running && <Progress value={percent} aria-label={t('Audiobook scan')} />}
            <p className="text-fg-muted">
              {t('{found} books · {matched} identified · {review} to review · {unmatched} unidentified', {
                found: s.booksFound,
                matched: s.matched,
                review: s.review,
                unmatched: s.unmatched
              })}
              {running && s.booksToProcess > 0 && ` · ${s.booksProcessed}/${s.booksToProcess}`}
            </p>
            {s.finishedAt && !running && <p className="text-xs text-fg-subtle">{t('Last scan: {date}', { date: new Date(s.finishedAt).toLocaleString() })}</p>}
            {s.error && <p className="text-xs text-warning">{s.error}</p>}
          </div>
        ) : (
          <p className="text-sm text-fg-muted">{t('No scan yet.')}</p>
        )}
        <div className="flex flex-wrap items-center gap-3">
          {running ? (
            <Button variant="secondary" icon={<Square />} onClick={() => cancel.mutate()} loading={cancel.isPending}>
              {t('Cancel the scan')}
            </Button>
          ) : (
            <Button icon={<Radar />} onClick={() => start.mutate()} loading={start.isPending} disabled={!enabled || dirty}>
              {t('Scan now')}
            </Button>
          )}
          <Checkbox label={t('Read and identify every book again')} checked={force} onCheckedChange={(c) => setForce(c === true)} disabled={running} />
          <Button variant="ghost" asChild>
            <Link to="/audiobooks">
              <BookAudio />
              {t('Open audiobooks')}
            </Link>
          </Button>
        </div>
        {!enabled && <p className="text-xs text-fg-subtle">{t('Enable audiobooks and save to scan.')}</p>}
        {enabled && dirty && <p className="text-xs text-fg-subtle">{t('Save the changes before scanning.')}</p>}
      </div>
    </SettingRow>
  );
}

/** Settings of the audiobooks: switch, language, Audible store, sources and the scan. */
export function AudiobooksSection(props: FormSectionProps) {
  const { form, values: v } = props;
  const langId = useId();
  const regionId = useId();
  const providers = form.config.data?.audiobookProviders ?? [];
  const savedEnabled = !!form.config.data?.audiobooksEnabled;
  const dirty = form.dirty.some((k) => k === 'audiobooksEnabled' || k === 'audiobookLanguage' || k === 'audibleRegion');

  return (
    <div className="flex flex-col gap-5">
      <SettingsGroup>
        <SwitchRow id="audiobooksEnabled" checked={!!v.audiobooksEnabled} onChange={(b) => form.setField('audiobooksEnabled', b)} />
        <SwitchRow id="audiobookAutoScan" checked={v.audiobookAutoScan !== false} onChange={(b) => form.setField('audiobookAutoScan', b)} />
        <SettingRow id="audiobookLanguage" controlId={langId} error={form.errors.audiobookLanguage}>
          <Input id={langId} value={v.audiobookLanguage ?? 'es'} maxLength={5} onChange={(e) => form.setField('audiobookLanguage', e.target.value)} className="w-24" />
        </SettingRow>
        <SettingRow id="audibleRegion" controlId={regionId}>
          <Select
            id={regionId}
            value={v.audibleRegion ?? 'es'}
            onValueChange={(r) => form.setField('audibleRegion', r)}
            options={AUDIBLE_REGIONS.map((r) => ({ value: r, label: `audible.${r === 'us' ? 'com' : r === 'uk' ? 'co.uk' : r === 'au' ? 'com.au' : r === 'jp' ? 'co.jp' : r}` }))}
            className="w-44"
          />
        </SettingRow>
      </SettingsGroup>
      <SettingsGroup title={t('Book sources')} icon={<BookAudio />}>
        <Providers providers={providers} />
      </SettingsGroup>
      <SettingsGroup>
        <ScanRow enabled={savedEnabled} dirty={dirty} />
      </SettingsGroup>
    </div>
  );
}
