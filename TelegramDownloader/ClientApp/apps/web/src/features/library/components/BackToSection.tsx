import { ArrowLeft } from 'lucide-react';
import type { MouseEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';
import { t } from '@/i18n';

function sectionLabel(address: string) {
  switch (address.split('?')[0]) {
    case '/library/movies':
      return t('Movies');
    case '/library/series':
      return t('Series');
    case '/library/documentaries':
      return t('Documentaries');
    case '/library/all':
      return t('All titles');
    default:
      return null;
  }
}

export function BackToSection({ fallback }: { fallback: '/library/movies' | '/library/series' }) {
  const state = useLocation().state as { from?: unknown } | null;
  const navigate = useNavigate();
  const from = typeof state?.from === 'string' && sectionLabel(state.from) ? state.from : null;

  const goBack = (e: MouseEvent) => {
    if (!from || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    void navigate(-1);
  };

  return (
    <Link
      to={from ?? fallback}
      onClick={goBack}
      className="inline-flex w-fit items-center gap-1.5 rounded-full bg-black/30 px-3 py-1.5 text-sm text-white/80 backdrop-blur-md hover:text-white"
    >
      <ArrowLeft className="size-4" />
      {sectionLabel(from ?? fallback)}
    </Link>
  );
}
