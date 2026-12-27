import type { ExistingFilesAction, UploadExistingFilesAction } from '@tfm/api-client';
import { Field, Select } from '@tfm/ui';
import type { ReactNode } from 'react';
import { t } from '@/i18n';

interface Props<T extends string> {
  value: T;
  onChange(value: T): void;
  hint?: ReactNode;
}

function commonOptions(): { value: ExistingFilesAction; label: string }[] {
  return [
    { value: 'overwrite', label: t('Overwrite them') },
    { value: 'skip', label: t('Skip them') },
    { value: 'skip-same-size', label: t('Skip the ones with the same size, replace the rest') },
    { value: 'rename', label: t('Keep both (rename the new one)') }
  ];
}

/** What a download does with the files already in the destination. */
export function DownloadExistingField({ value, onChange, hint }: Props<ExistingFilesAction>) {
  return (
    <Field label={t('Files that already exist')} hint={hint}>
      {({ id }) => <Select<ExistingFilesAction> id={id} value={value} onValueChange={onChange} options={commonOptions()} />}
    </Field>
  );
}

/** What an upload does with the files already in the channel folder. */
export function UploadExistingField({ value, onChange, hint }: Props<UploadExistingFilesAction>) {
  return (
    <Field label={t('Files that already exist')} hint={hint}>
      {({ id }) => (
        <Select<UploadExistingFilesAction>
          id={id}
          value={value}
          onValueChange={onChange}
          options={[{ value: 'auto', label: t('Replace them only if the local file is newer') }, ...commonOptions()]}
        />
      )}
    </Field>
  );
}
