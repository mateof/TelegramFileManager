import { Button } from '@tfm/ui';
import { Download, FileQuestion, FileText } from 'lucide-react';
import { t } from '@/i18n';
import { formatBytes } from '@/lib/format';
import type { ViewerItem } from '../public';

/** Anything the browser cannot show. */
export function DownloadCard({ item, reason }: { item: ViewerItem; reason?: string }) {
  const Icon = item.kind === 'text' || item.kind === 'document' || item.kind === 'pdf' ? FileText : FileQuestion;
  return (
    <div className="mx-4 flex w-full max-w-sm flex-col items-center gap-4 rounded-3xl border border-white/10 bg-white/5 p-8 text-center shadow-elevated backdrop-blur-xl">
      <div className="flex size-16 items-center justify-center rounded-2xl bg-white/10">
        <Icon className="size-8 text-white/80" />
      </div>
      <div className="min-w-0">
        <p className="break-words font-semibold">{item.name}</p>
        <p className="mt-1 text-sm text-white/60">
          {[item.mimeType, item.size ? formatBytes(item.size) : null].filter(Boolean).join(' · ')}
        </p>
      </div>
      <p className="text-sm text-white/70">{reason ?? t('There is no preview for this kind of file.')}</p>
      <Button asChild size="lg">
        <a href={item.downloadUrl ?? item.url} download={item.name}>
          <Download />
          {t('Download')}
        </a>
      </Button>
    </div>
  );
}
