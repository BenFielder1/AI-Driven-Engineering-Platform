import { cn } from '../../lib/utils'
import { brandSizeClass, type BrandSize } from '../brand'
import { linePath, markForSize, PENDING_OPACITY, SMALL_MARK, type SegmentState } from '../brand-geometry'
import { indicatorLabel, segmentStates, type RunWord } from './segment-states'

/** Stroke per segment state: done is ink, current the signal, failed destructive, pending faded ink. */
const stroke: Record<SegmentState, string> = {
  done: 'currentColor',
  current: 'var(--signal)',
  failed: 'var(--destructive)',
  pending: 'currentColor',
}

export interface SegmentIndicatorProps {
  /** Stage nodes in the run's definition graph (not start or end); undefined while not loaded. */
  n?: number
  /** Stages completed or skipped. */
  c?: number
  /** The §4.127 run word; without one, the indeterminate loader. */
  word?: RunWord
  /** CSS pixels; under 32 the small mark (FR-552). */
  size?: BrandSize
  /** The accessible name; defaults to "Run 3 of 8 stages done, waiting for you" (or "Loading" for the loader). */
  label?: string
  /** Hidden from assistive tech, when text next to it says the same (e.g. LoadingState). */
  decorative?: boolean
  className?: string
}

/**
 * FR-553 (§4.126): the mark as Tevrin's live indicator, a pure function of its props. Each segment is done (ink),
 * current (signal), failed (destructive) or pending (faded ink). The current segment pulses (opacity, 1.2 s) while the
 * run is Running and is steady while it waits; without a run word it is the loader, one signal segment stepping
 * clockwise. The motion is in index.css under `prefers-reduced-motion: no-preference` only (FR-556): with reduced
 * motion nothing moves, and the states stay distinct by fill and by the accessible name.
 */
export function SegmentIndicator({ n, c = 0, word, size = 32, label, decorative = false, className }: SegmentIndicatorProps) {
  const state = word ? segmentStates(n, c, word) : ({ kind: 'indeterminate' } as const)
  const name = label ?? (word ? indicatorLabel(n, c, word) : 'Loading')
  const mark = markForSize(size)
  const segments: readonly SegmentState[] = state.kind === 'segments' ? state.segments : Array<SegmentState>(6).fill('pending')
  return (
    <svg
      viewBox="0 0 64 64"
      data-slot="segment-indicator"
      data-kind={state.kind}
      data-variant={mark === SMALL_MARK ? 'small' : 'full'}
      data-pulse={state.kind === 'segments' && state.pulse ? '' : undefined}
      className={cn(brandSizeClass[size], 'shrink-0 text-foreground', className)}
      role={decorative ? undefined : 'img'}
      aria-hidden={decorative ? true : undefined}
      aria-label={decorative ? undefined : name}
      focusable="false"
    >
      <g fill="none" strokeWidth={mark.segmentWidth} strokeLinecap="round" data-part="segments">
        {mark.segments.map((s, i) => {
          const segment = segments[i] ?? 'pending'
          const pulsing = state.kind === 'segments' && state.pulse && segment === 'current'
          return (
            <path
              key={linePath(s)}
              d={linePath(s)}
              stroke={stroke[segment]}
              opacity={segment === 'pending' ? PENDING_OPACITY : undefined}
              className={pulsing ? 'segment-pulse' : undefined}
              data-segment={i}
              data-state={segment}
            />
          )
        })}
      </g>
      {state.kind === 'indeterminate' && (
        <g fill="none" stroke="var(--signal)" strokeWidth={mark.segmentWidth} strokeLinecap="round" data-part="loader">
          {mark.segments.map((s, i) => (
            <path key={linePath(s)} d={linePath(s)} opacity={i === 0 ? 1 : 0} className="segment-step" data-step={i} />
          ))}
        </g>
      )}
      <g fill="none" stroke="currentColor" strokeWidth={mark.monogramWidth} strokeLinecap="round" data-part="monogram">
        {mark.monogram.map((s) => (
          <path key={linePath(s)} d={linePath(s)} />
        ))}
      </g>
    </svg>
  )
}

/** FR-553: the indeterminate loader (one signal segment stepping clockwise), for page-level loading. */
export function SegmentLoader({ size = 24, label = 'Loading', decorative = false, className }: Omit<SegmentIndicatorProps, 'n' | 'c' | 'word'>) {
  return <SegmentIndicator size={size} label={label} decorative={decorative} className={className} />
}
