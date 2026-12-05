import { cn } from '@tfm/ui';
import { BookAudio } from 'lucide-react';
import { useState } from 'react';

/** Square cover of a book, lazy loaded, with a soft placeholder when there is none (or it fails). */
export function BookCover({ src, title, className, eager }: { src: string | null | undefined; title: string; className?: string; eager?: boolean }) {
  const [failed, setFailed] = useState<string | null>(null);
  const show = src && failed !== src;
  return (
    <div className={cn('relative aspect-square overflow-hidden bg-gradient-to-br from-accent-900/60 to-surface-2', className)}>
      {show ? (
        <img src={src} alt="" loading={eager ? 'eager' : 'lazy'} decoding="async" onError={() => setFailed(src)} className="size-full object-cover" />
      ) : (
        <div className="flex size-full flex-col items-center justify-center gap-2 p-3 text-center text-fg-muted">
          <BookAudio className="size-1/4 opacity-60" aria-hidden />
          <span className="line-clamp-3 text-xs font-medium">{title}</span>
        </div>
      )}
    </div>
  );
}
