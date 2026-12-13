import type { ApiLibraryNameTestDto, LibraryCleanupPreset, LibraryCleanupRule } from '@tfm/api-client';
import { Badge, Button, Checkbox, cn, IconButton, Input, Select, Skeleton, Switch } from '@tfm/ui';
import { useQuery } from '@tanstack/react-query';
import { ArrowDown, ArrowUp, FlaskConical, Plus, Radar, Trash2 } from 'lucide-react';
import { useEffect, useId, useState } from 'react';
import { t } from '@/i18n';
import { api, errorMessage } from '@/lib/api';
import { SettingRow } from '../components/SettingRow';
import type { FormSectionProps } from './types';

/** The built-in rules, in the order the server applies them. */
const CLEANUP_PRESETS: { id: LibraryCleanupPreset; label: () => string; example: string }[] = [
  { id: 'websites', label: () => t('Remove web addresses'), example: 'Dune DonTorrent.com → Dune' },
  { id: 'channel-prefix', label: () => t('Remove the channel or group prefix'), example: '@PelisHD - Dune → Dune' },
  { id: 'mentions', label: () => t('Remove mentions and hashtags'), example: 'Dune #estreno @canal → Dune' },
  { id: 'leading-number', label: () => t('Remove the order number at the start'), example: '03 - Alien → Alien' },
  { id: 'cut-parenthesis', label: () => t('Cut from the first parenthesis'), example: 'Dune (2021) Parte 1 [4K] → Dune (2021)' },
  { id: 'cut-bracket', label: () => t('Cut from the first bracket'), example: 'Dune [Dual] extras → Dune' },
  { id: 'cut-dash', label: () => t('Cut from " - "'), example: 'Alien - Grupo - Dual → Alien' },
  { id: 'glued-quality', label: () => t('Cut at a quality glued to the title'), example: 'Atlantis1M1080 → Atlantis1' },
  { id: 'parentheses', label: () => t('Remove what is in parentheses (keeps the year)'), example: 'Up (Castellano) (2009) → Up (2009)' },
  { id: 'brackets', label: () => t('Remove what is in brackets or braces'), example: '[HDO] Titanic [1080p] → Titanic' }
];

/** Name of the rule that changed a name in the tester. */
function cleanupStepLabel(rule: string): string {
  if (rule === 'addresses') return t('Web addresses (always)');
  const custom = /^custom:(\d+)$/.exec(rule);
  if (custom) return t('Your rule {n}', { n: custom[1] });
  return CLEANUP_PRESETS.find((p) => p.id === rule)?.label() ?? rule;
}

const EXAMPLE = 'Atlantis1M1080.www.newpct.com.mkv';

function useDebounced<T>(value: T, ms: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), ms);
    return () => clearTimeout(timer);
  }, [value, ms]);
  return debounced;
}

function Result({ data }: { data: ApiLibraryNameTestDto }) {
  const episode =
    data.isSeries && data.episode != null
      ? `S${String(data.season ?? 1).padStart(2, '0')}E${String(data.episode).padStart(2, '0')}${data.episodeEnd ? `-E${String(data.episodeEnd).padStart(2, '0')}` : ''}`
      : null;
  return (
    <div className="flex flex-col gap-2">
      {data.steps.length > 0 ? (
        <ol className="flex flex-col gap-1 text-xs">
          {data.steps.map((s, i) => (
            <li key={i} className="flex flex-wrap gap-x-2">
              <span className="text-fg-muted">{cleanupStepLabel(s.rule)}:</span>
              <span className="break-all font-mono text-fg">{s.result || '∅'}</span>
            </li>
          ))}
        </ol>
      ) : (
        <p className="text-xs text-fg-subtle">{t('No rule changes this name.')}</p>
      )}
      <p className="flex flex-wrap items-center gap-2 text-sm">
        <span className="text-fg-muted">{t('Looks for:')}</span>
        {data.title ? <span className="font-semibold text-fg">{data.title}</span> : <span className="text-danger">{t('No title')}</span>}
        {data.year ? <Badge tone="neutral">{data.year}</Badge> : null}
        <Badge tone={data.isSeries ? 'accent' : 'info'}>{data.isSeries ? t('Series') : t('Movie')}</Badge>
        {episode && <Badge tone="neutral">{episode}</Badge>}
        {data.source === 'folder' && <span className="text-xs text-fg-subtle">{t('(title from the folder)')}</span>}
      </p>
    </div>
  );
}

function Tester({ presets, rules }: { presets: string[]; rules: LibraryCleanupRule[] }) {
  const [name, setName] = useState(EXAMPLE);
  const [folder, setFolder] = useState('');
  const nameId = useId();
  const request = useDebounced({ name: name.trim(), folderPath: folder.trim() || null, presets, rules }, 400);
  const test = useQuery({
    queryKey: ['settings', 'name-cleanup-test', request],
    queryFn: ({ signal }) => api.library.testNameCleanup(request, signal),
    enabled: request.name.length > 0,
    placeholderData: (previous) => previous,
    retry: false
  });
  return (
    <div className="flex flex-col gap-3 rounded-xl border border-border p-3">
      <p className="flex items-center gap-2 text-xs font-medium text-fg-muted">
        <FlaskConical className="size-4" /> {t('Try a file name')}
      </p>
      <div className="grid gap-2 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)]">
        <label htmlFor={nameId} className="sr-only">
          {t('File name')}
        </label>
        <Input id={nameId} value={name} onChange={(e) => setName(e.target.value)} placeholder={EXAMPLE} spellCheck={false} className="font-mono" />
        <Input value={folder} onChange={(e) => setFolder(e.target.value)} placeholder={t('Folder (optional)')} aria-label={t('Folder (optional)')} spellCheck={false} className="font-mono" />
      </div>
      {request.name.length === 0 ? null : test.isPending ? (
        <Skeleton className="h-12" />
      ) : test.isError ? (
        <p className="text-sm text-danger">{errorMessage(test.error)}</p>
      ) : test.data ? (
        <Result data={test.data} />
      ) : null}
    </div>
  );
}

function RuleRow({
  rule,
  index,
  count,
  error,
  onChange,
  onMove,
  onRemove
}: {
  rule: LibraryCleanupRule;
  index: number;
  count: number;
  error?: string;
  onChange: (patch: Partial<LibraryCleanupRule>) => void;
  onMove: (delta: number) => void;
  onRemove: () => void;
}) {
  const n = index + 1;
  return (
    <li className={cn('flex flex-col gap-2 rounded-xl border border-border p-3', !rule.enabled && 'opacity-70')}>
      <div className="flex flex-wrap items-center gap-2">
        <span className="w-6 text-xs text-fg-subtle">{n}.</span>
        <Input
          value={rule.pattern}
          onChange={(e) => onChange({ pattern: e.target.value })}
          placeholder={t('Regular expression, e.g. {example}', { example: 'M\\d{3,4}.*' })}
          aria-label={t('Pattern of rule {n}', { n })}
          spellCheck={false}
          aria-invalid={error ? true : undefined}
          className="min-w-48 flex-[2] font-mono"
        />
        <Select<LibraryCleanupRule['mode']>
          value={rule.mode}
          onValueChange={(mode) => onChange({ mode })}
          aria-label={t('What rule {n} does', { n })}
          options={[
            { value: 'remove', label: t('Remove') },
            { value: 'cut', label: t('Cut from here') }
          ]}
          className="w-40"
        />
        {rule.mode === 'remove' && (
          <Input
            value={rule.replacement ?? ''}
            onChange={(e) => onChange({ replacement: e.target.value })}
            placeholder={t('Replace with (empty: delete)')}
            aria-label={t('Replacement of rule {n}', { n })}
            spellCheck={false}
            className="min-w-32 flex-1 font-mono"
          />
        )}
        <div className="ml-auto flex items-center gap-1">
          <Switch label={t('On')} checked={rule.enabled} onCheckedChange={(enabled) => onChange({ enabled })} />
          <IconButton label={t('Move up')} size="sm" variant="ghost" disabled={index === 0} onClick={() => onMove(-1)}>
            <ArrowUp />
          </IconButton>
          <IconButton label={t('Move down')} size="sm" variant="ghost" disabled={index === count - 1} onClick={() => onMove(1)}>
            <ArrowDown />
          </IconButton>
          <IconButton label={t('Remove')} size="sm" variant="ghost" onClick={onRemove}>
            <Trash2 />
          </IconButton>
        </div>
      </div>
      {error && <p className="text-xs text-danger">{error}</p>}
    </li>
  );
}

/** Rules that clean file and folder names before the library looks for the title, and a tester for them. */
export function NameCleanup({ form, values: v, canScan, onScan }: FormSectionProps & { canScan: boolean; onScan: () => void }) {
  const presets = v.libraryCleanupPresets;
  const rules = v.libraryCleanupRules;
  const setRules = (next: LibraryCleanupRule[]) => form.setField('libraryCleanupRules', next);
  const togglePreset = (id: string, on: boolean) =>
    form.setField(
      'libraryCleanupPresets',
      CLEANUP_PRESETS.map((p) => p.id).filter((p) => (p === id ? on : presets.includes(p)))
    );
  const move = (index: number, delta: number) => {
    const next = [...rules];
    const [rule] = next.splice(index, 1);
    next.splice(index + delta, 0, rule);
    setRules(next);
  };

  // Rule errors of the server (invalid regular expressions), shown on their row
  const errors = useQuery({
    queryKey: ['settings', 'name-cleanup-errors', rules],
    queryFn: ({ signal }) => api.library.testNameCleanup({ name: 'x', presets: [], rules }, signal),
    enabled: rules.some((r) => r.pattern.trim().length > 0),
    retry: false
  });
  const errorOf = (index: number) => errors.data?.errors.find((e) => e.rule === `custom:${index + 1}`)?.result;

  return (
    <SettingRow id="libraryNameCleanup" stacked error={form.errors.libraryCleanupRules}>
      <div className="flex flex-col gap-4">
        <div className="grid gap-2 sm:grid-cols-2">
          {CLEANUP_PRESETS.map((p) => (
            <Checkbox
              key={p.id}
              checked={presets.includes(p.id)}
              onCheckedChange={(on) => togglePreset(p.id, on === true)}
              label={
                <span className="flex flex-col">
                  <span className="text-sm text-fg">{p.label()}</span>
                  <span className="font-mono text-[11px] text-fg-subtle">{p.example}</span>
                </span>
              }
            />
          ))}
        </div>

        <div className="flex flex-col gap-2">
          <p className="text-xs font-medium text-fg">{t('Your rules')}</p>
          <p className="text-xs text-fg-muted">
            {t('Regular expressions (case is ignored), applied in order after the rules above. "Cut from here" drops the match and everything after it, but keeps the year and the episode number.')}
          </p>
          {rules.length > 0 ? (
            <ol className="flex flex-col gap-2">
              {rules.map((r, i) => (
                <RuleRow
                  key={i}
                  rule={r}
                  index={i}
                  count={rules.length}
                  error={errorOf(i)}
                  onChange={(patch) => setRules(rules.map((x, j) => (j === i ? { ...x, ...patch } : x)))}
                  onMove={(delta) => move(i, delta)}
                  onRemove={() => setRules(rules.filter((_, j) => j !== i))}
                />
              ))}
            </ol>
          ) : (
            <p className="text-xs text-fg-subtle">{t('No rules of your own yet.')}</p>
          )}
          <div>
            <Button size="sm" variant="secondary" icon={<Plus />} onClick={() => setRules([...rules, { pattern: '', mode: 'remove', replacement: '', enabled: true }])}>
              {t('Add rule')}
            </Button>
          </div>
        </div>

        <Tester presets={presets} rules={rules} />

        <div className="flex flex-wrap items-center gap-3">
          <Button size="sm" icon={<Radar />} disabled={!canScan} onClick={onScan} title={t('Files whose title reads differently are looked up again (manual fixes are kept)')}>
            {form.isDirty ? t('Save & scan') : t('Scan now')}
          </Button>
          <p className="text-[11px] text-fg-subtle">{t('Files whose title now reads differently are identified again in the next scan. Manual fixes are never touched.')}</p>
        </div>
      </div>
    </SettingRow>
  );
}
