import { Checkbox, Field, Input, Switch } from '@tfm/ui';
import { t } from '@/i18n';
import { useServerFeature } from '@/lib/useServerFeature';
import { AUTO_EXTRACT_FEATURE } from './archiveStore';
import type { AutoExtractOptions } from './autoExtractOptions';

/** The options in the download dialogs; hidden on servers without `transfers.autoExtract`. */
export function AutoExtractFields({ value, onChange }: { value: AutoExtractOptions; onChange(value: AutoExtractOptions): void }) {
  const supported = useServerFeature(AUTO_EXTRACT_FEATURE);
  if (!supported) return null;
  return (
    <div className="flex flex-col gap-3 rounded-lg border border-border p-3">
      <Switch
        checked={value.extract}
        onCheckedChange={(extract) => onChange({ ...value, extract })}
        label={t('Extract the archives when they finish')}
        description={t('Zip, rar, 7z, tar... into a folder named after each one. Split archives are extracted once every part is downloaded.')}
      />
      {value.extract && (
        <>
          <Checkbox
            checked={value.deleteAfter}
            onCheckedChange={(v) => onChange({ ...value, deleteAfter: v === true })}
            label={t('Delete the archives when everything is extracted')}
          />
          <Field label={t('Password')} hint={t('Only for protected archives. It is not saved: after a server restart they are kept without extracting.')}>
            {({ id }) => (
              <Input id={id} type="password" autoComplete="off" value={value.password} onChange={(e) => onChange({ ...value, password: e.target.value })} />
            )}
          </Field>
        </>
      )}
    </div>
  );
}
