import { cn } from '../lib/utils'
import { BRAND_SEGMENTS, linePath, markForSize, SMALL_MARK, WORDMARK } from './brand-geometry'

/** FR-552: the sizes the mark is drawn at, in CSS pixels. Under 32 px it is the small mark. */
export type BrandSize = 16 | 20 | 24 | 32 | 40 | 48

/** FR-552: the Tailwind size class for each BrandSize (static strings, so Tailwind sees them). */
export const brandSizeClass: Record<BrandSize, string> = {
  16: 'size-4',
  20: 'size-5',
  24: 'size-6',
  32: 'size-8',
  40: 'size-10',
  48: 'size-12',
}

const heightClass: Record<BrandSize, string> = {
  16: 'h-4',
  20: 'h-5',
  24: 'h-6',
  32: 'h-8',
  40: 'h-10',
  48: 'h-12',
}

/**
 * The Tevrin mark (FR-551, D-1.0.0-90), inline so it follows the theme: a `T` and six hexagon segments (segments are
 * stages, gaps are gates). The T and five segments are `currentColor` (the ink of where it sits, ≥ 3:1 there, asserted in
 * tokens.test.ts); the top-right segment is the signal (`--signal`). `mono` draws everything in `currentColor`. Under
 * 32 px it draws the small mark (FR-552). No gradient. Decorative unless `title` is given.
 */
export function BrandMark({
  className,
  title,
  mono = false,
  size = 32,
}: {
  className?: string
  title?: string
  mono?: boolean
  size?: BrandSize
}) {
  const mark = markForSize(size)
  return (
    <svg
      viewBox="0 0 64 64"
      data-slot="brand-mark"
      data-variant={mark === SMALL_MARK ? 'small' : 'full'}
      className={cn(brandSizeClass[size], 'shrink-0', className)}
      role={title ? 'img' : undefined}
      aria-hidden={title ? undefined : true}
      aria-label={title}
      focusable="false"
    >
      <g fill="none" strokeWidth={mark.segmentWidth} strokeLinecap="round" data-part="segments">
        {mark.segments.map((s, i) => (
          <path
            key={linePath(s)}
            d={linePath(s)}
            stroke={!mono && BRAND_SEGMENTS[i] === 'current' ? 'var(--signal)' : 'currentColor'}
            data-segment={i}
          />
        ))}
      </g>
      <g fill="none" stroke="currentColor" strokeWidth={mark.monogramWidth} strokeLinecap="round" data-part="monogram">
        {mark.monogram.map((s) => (
          <path key={linePath(s)} d={linePath(s)} />
        ))}
      </g>
    </svg>
  )
}

/** The wordmark "tevrin" (stroked letterforms in `currentColor`). Decorative: BrandLockup names the product in text. */
function Wordmark({ className }: { className?: string }) {
  const { cx, cy, r } = WORDMARK.dot
  return (
    <svg viewBox={WORDMARK.viewBox} className={cn('w-auto shrink-0', className)} aria-hidden focusable="false" data-slot="brand-wordmark">
      <g fill="none" stroke="currentColor" strokeWidth={WORDMARK.strokeWidth} strokeLinecap="round" strokeLinejoin="round">
        {WORDMARK.paths.map((d) => (
          <path key={d} d={d} />
        ))}
      </g>
      <circle cx={cx} cy={cy} r={r} fill="currentColor" />
    </svg>
  )
}

/**
 * The lockup (FR-196, FR-551): the mark plus the wordmark, no subtitle. It reads as "Tevrin" to assistive tech.
 * `wordmarkClassName` can hide the wordmark visually (e.g. `sr-only` when the sidebar is collapsed) while the name is
 * still announced. The ink is `text-foreground` unless `className` sets another text colour. `size` is the mark's and
 * the wordmark's height (under 32 px the small mark, FR-552).
 */
export function BrandLockup({
  className,
  wordmarkClassName,
  mono = false,
  size = 32,
}: {
  className?: string
  wordmarkClassName?: string
  mono?: boolean
  size?: BrandSize
}) {
  return (
    <span data-slot="brand-lockup" className={cn('flex items-center gap-2 text-foreground', className)}>
      <BrandMark mono={mono} size={size} />
      <span className={cn('flex items-center', wordmarkClassName)}>
        <Wordmark className={heightClass[size]} />
        <span className="sr-only">Tevrin</span>
      </span>
    </span>
  )
}
