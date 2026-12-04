import { cn, Spinner } from '@tfm/ui';
import type { ReactNode } from 'react';

/**
 * The panel every document viewer draws in: an optional toolbar and notice
 * above a scrolling, positioned body (pdf.js needs a positioned parent).
 */
export function DocumentFrame({ toolbar, notice, children, bodyClassName }: { toolbar?: ReactNode; notice?: ReactNode; children: ReactNode; bodyClassName?: string }) {
  return (
    <div className="flex size-full flex-col gap-2 px-2 pb-2 pt-20 sm:px-6 sm:pb-6">
      {toolbar && <div className="flex flex-wrap items-center gap-2">{toolbar}</div>}
      {notice}
      <div
        className={cn('relative min-h-0 w-full flex-1 overflow-auto rounded-2xl border border-white/10 bg-[#0b1120]/80 shadow-elevated', bodyClassName)}
        data-no-player-keys
      >
        {children}
      </div>
    </div>
  );
}

/** A small button of the document toolbar (dark viewer). */
export function ToolButton({
  children,
  onClick,
  active,
  disabled,
  label
}: {
  children: ReactNode;
  onClick: () => void;
  active?: boolean;
  disabled?: boolean;
  /** Accessible name when the button only shows an icon. */
  label?: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      disabled={disabled}
      aria-label={label}
      title={label}
      aria-pressed={active}
      className={cn(
        'inline-flex h-8 items-center gap-1.5 rounded-lg px-2.5 text-xs font-medium outline-none transition-colors focus-visible:ring-2 focus-visible:ring-white/60 disabled:opacity-40 [&_svg]:size-4',
        active ? 'bg-white text-[#111827]' : 'bg-white/10 text-white hover:bg-white/20'
      )}
    >
      {children}
    </button>
  );
}

/** Buttons that pick one of several views (Rendered / Source...). */
export function ToolGroup({ children, label }: { children: ReactNode; label: string }) {
  return (
    <div role="group" aria-label={label} className="flex items-center gap-1 rounded-xl bg-white/5 p-0.5">
      {children}
    </div>
  );
}

/** A line above the document (truncated file, rows not shown...). */
export function DocumentNotice({ children }: { children: ReactNode }) {
  return <div className="flex flex-wrap items-center gap-x-3 gap-y-1 rounded-xl bg-amber-400/10 px-3 py-2 text-xs text-amber-100">{children}</div>;
}

export function DocumentLoading() {
  return (
    <div className="flex h-full min-h-40 items-center justify-center">
      <Spinner size="lg" className="text-white" />
    </div>
  );
}
