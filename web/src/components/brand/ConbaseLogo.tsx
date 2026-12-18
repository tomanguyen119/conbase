import { cx } from '../../design-system';

/** Brand colors of the ConBase identity (brand sheet): navy = trust, orange = efficiency. */
export const BRAND = { navy: '#0B3D91', orange: '#FF8A00', mist: '#F2F4F8' } as const;

export type LogoTone = 'color' | 'inverse' | 'mono';

/**
 * The ConBase mark: a hexagon open on its right side (a "C" for Con-struction) holding three
 * ascending bars (growth/efficiency). Decorative by default; give `title` to make it an image.
 */
export function ConbaseMark({ tone = 'color', className, title }: { tone?: LogoTone; className?: string; title?: string }) {
  const frame = tone === 'inverse' ? '#FFFFFF' : tone === 'mono' ? 'currentColor' : BRAND.navy;
  const bars = tone === 'mono' ? 'currentColor' : BRAND.orange;
  return (
    <svg viewBox="0 0 64 64" className={cx('shrink-0', className)} role={title ? 'img' : undefined} aria-hidden={title ? undefined : true} aria-label={title}>
      <path d="M51 19 32 8 11.2 20v24L32 56l19-11" fill="none" stroke={frame} strokeWidth="10" strokeLinejoin="miter" />
      <rect x="20" y="36" width="6.5" height="9" fill={bars} />
      <rect x="28.5" y="30" width="6.5" height="15" fill={bars} />
      <path d="M37 26.5 43.5 22.8V45H37z" fill={bars} />
    </svg>
  );
}

const SIZES = {
  sm: { mark: 'h-8 w-8', word: 'text-lg', tag: 'text-[10px]' },
  md: { mark: 'h-10 w-10', word: 'text-2xl', tag: 'text-[11px]' },
  lg: { mark: 'h-14 w-14', word: 'text-3xl', tag: 'text-xs' },
} as const;

/**
 * Mark + wordmark "ConBase". `tone="inverse"` is for dark (navy) backgrounds: "Con" turns white,
 * "Base" stays orange. The tagline is optional and never carries information on its own.
 */
export function ConbaseLogo({ tone = 'color', size = 'sm', compact, tagline, className }: {
  tone?: LogoTone; size?: keyof typeof SIZES; compact?: boolean; tagline?: boolean; className?: string;
}) {
  const s = SIZES[size];
  const con = tone === 'inverse' ? 'text-white' : tone === 'mono' ? '' : 'text-brand-navy';
  const base = tone === 'mono' ? '' : 'text-brand-orange';
  return (
    <span className={cx('flex items-center gap-2.5', className)}>
      <ConbaseMark tone={tone} className={s.mark} />
      {compact ? <span className="sr-only">ConBase</span> : (
        <span className="flex min-w-0 flex-col leading-none">
          <span className={cx('font-display font-extrabold tracking-tight', s.word)}>
            <span className={con}>Con</span><span className={base}>Base</span>
          </span>
          {tagline && (
            <span className={cx('mt-1 flex items-center gap-1.5 font-semibold tracking-[0.2em]', s.tag, tone === 'inverse' ? 'text-slate-200' : 'text-ink-muted')}>
              <span className="h-px w-3 bg-current" aria-hidden />Construction ERP<span className="h-px w-3 bg-current" aria-hidden />
            </span>
          )}
        </span>
      )}
    </span>
  );
}
