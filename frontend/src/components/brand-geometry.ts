/**
 * FR-196, FR-551–FR-553: the Tevrin mark, wordmark and static brand files, as pure data and string builders. One source
 * for the inline React components (components/brand.tsx, components/brand/segment-indicator.tsx), the files in
 * docs/1.0.0/brand, public/ and the auth host's wwwroot (scripts/brand-assets.ts writes them) and the tests. No imports:
 * scripts/brand-assets.ts runs it with Node's type stripping.
 *
 * The mark (D-1.0.0-90): six stroked hexagon segments and a `T` monogram. Segments are stages, gaps are gates; six is the
 * shape, not a count of phases. The T and five segments are ink; segment 0, the top-right one, is the indigo signal.
 * Segments are numbered 0 to 5 clockwise from the top-right one (§4.126). Coordinates are in a 64 × 64 box.
 */

export interface Line {
  x1: number
  y1: number
  x2: number
  y2: number
}

export interface MarkGeometry {
  /** The six segments, clockwise from the top-right one (segment 0, the signal segment). */
  segments: readonly Line[]
  segmentWidth: number
  /** The `T`: the bar, then the stem. */
  monogram: readonly Line[]
  monogramWidth: number
}

const round = (n: number) => Math.round(n * 1000) / 1000

/**
 * A pointy-top hexagon around (32, 32) with circumradius `r`; each edge keeps the part from `inset` to `r - inset`
 * along it, so the gap at each vertex (a gate) is `inset * √3` between segment ends, minus the stroke width. Edge k runs
 * from vertex k to vertex k + 1, vertex 0 being the top one: edge 0 is the top-right segment.
 */
function hexagonSegments(r: number, inset: number): Line[] {
  const vertex = (k: number) => {
    const a = ((-90 + 60 * k) * Math.PI) / 180
    return { x: 32 + r * Math.cos(a), y: 32 + r * Math.sin(a) }
  }
  return Array.from({ length: 6 }, (_, k) => {
    const from = vertex(k)
    const to = vertex(k + 1)
    const t1 = inset / r
    const t2 = 1 - inset / r
    return {
      x1: round(from.x + (to.x - from.x) * t1),
      y1: round(from.y + (to.y - from.y) * t1),
      x2: round(from.x + (to.x - from.x) * t2),
      y2: round(from.y + (to.y - from.y) * t2),
    }
  })
}

/** The full mark, for 32 px and up (FR-552: never drawn smaller). */
export const MARK: MarkGeometry = {
  segments: hexagonSegments(27, 5),
  segmentWidth: 5,
  monogram: [
    { x1: 21, y1: 24, x2: 43, y2: 24 },
    { x1: 32, y1: 24, x2: 32, y2: 42 },
  ],
  monogramWidth: 6.5,
}

/**
 * FR-552: the small mark, for 16 to 24 px (and anything under 32 px): thicker segments (8 units, 2 px at 16 px) and
 * wider gaps (every gap, between segments and between the `T` and the ring, at least 6 units, 1.5 px at 16 px; asserted
 * in brand.test.tsx). The favicon, icon-32.png and every mark drawn under 32 px use it.
 */
export const SMALL_MARK: MarkGeometry = {
  segments: hexagonSegments(28, 9.5),
  segmentWidth: 8,
  monogram: [
    { x1: 24.5, y1: 26.5, x2: 39.5, y2: 26.5 },
    { x1: 32, y1: 26.5, x2: 32, y2: 40.5 },
  ],
  monogramWidth: 8,
}

/** FR-552: the full mark's minimum size in CSS pixels; anything smaller draws SMALL_MARK. */
export const FULL_MARK_MIN_PX = 32

/** FR-552: the geometry to draw at `px` CSS pixels. */
export function markForSize(px: number): MarkGeometry {
  return px < FULL_MARK_MIN_PX ? SMALL_MARK : MARK
}

/**
 * The wordmark "tevrin" as stroked letterforms (no font dependency), from the docs/0.6.0 concept. Coordinates are in the
 * lockup's 64-high box: the wordmark starts at x ≈ 78 and the letters sit on the mark's vertical centre.
 */
export const WORDMARK = {
  paths: [
    // t
    'M88 10 V42 Q88 52 98 52',
    'M81 24 H97',
    // e
    'M108 37 H136 A14 14 0 1 0 131.9 46.9',
    // v
    'M146 23 L158.5 51 L171 23',
    // r
    'M183 23 V52',
    'M183 35 Q183 23 196 23',
    // i
    'M209 23 V52',
    // n
    'M223 23 V52',
    'M223 36 A12.5 12.5 0 0 1 248 36 V52',
  ],
  /** The dot of the i. */
  dot: { cx: 209, cy: 11, r: 4 },
  strokeWidth: 6.5,
  /** The wordmark's own box, for an inline SVG next to the mark (same height, so the two line up). */
  viewBox: '76 0 176 64',
} as const

/** The lockup (mark + wordmark) box. */
export const LOCKUP_VIEWBOX = '0 0 258 64'

export const linePath = ({ x1, y1, x2, y2 }: Line) => `M${String(x1)} ${String(y1)} L${String(x2)} ${String(y2)}`

/** Shortest distance between two line segments (0 if they cross). */
export function segmentDistance(a: Line, b: Line): number {
  const pointToSegment = (px: number, py: number, s: Line) => {
    const dx = s.x2 - s.x1
    const dy = s.y2 - s.y1
    const len2 = dx * dx + dy * dy
    const t = len2 === 0 ? 0 : Math.max(0, Math.min(1, ((px - s.x1) * dx + (py - s.y1) * dy) / len2))
    return Math.hypot(px - (s.x1 + t * dx), py - (s.y1 + t * dy))
  }
  const cross = (o: { x: number; y: number }, p: { x: number; y: number }, q: { x: number; y: number }) =>
    (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x)
  const a1 = { x: a.x1, y: a.y1 }
  const a2 = { x: a.x2, y: a.y2 }
  const b1 = { x: b.x1, y: b.y1 }
  const b2 = { x: b.x2, y: b.y2 }
  if (cross(a1, a2, b1) * cross(a1, a2, b2) < 0 && cross(b1, b2, a1) * cross(b1, b2, a2) < 0) {
    return 0
  }
  return Math.min(
    pointToSegment(a.x1, a.y1, b),
    pointToSegment(a.x2, a.y2, b),
    pointToSegment(b.x1, b.y1, a),
    pointToSegment(b.x2, b.y2, a),
  )
}

/**
 * The narrowest visible gap in a mark, in its 64-unit box: between any two stroked shapes (round caps), i.e. the
 * centre-line distance minus half of each stroke. The `T`'s bar and stem join, so that pair is skipped.
 */
export function narrowestGap(mark: MarkGeometry): number {
  const shapes = [
    ...mark.segments.map((line) => ({ line, half: mark.segmentWidth / 2, t: false })),
    ...mark.monogram.map((line) => ({ line, half: mark.monogramWidth / 2, t: true })),
  ]
  let min = Number.POSITIVE_INFINITY
  shapes.forEach((a, i) => {
    shapes.slice(i + 1).forEach((b) => {
      if (a.t && b.t) {
        return
      }
      min = Math.min(min, segmentDistance(a.line, b.line) - a.half - b.half)
    })
  })
  return min
}

// ---------------------------------------------------------------------------------------------------------------------
// Segment states (FR-553, §4.126). The pure rules are in components/brand/segment-states.ts.

export type SegmentState = 'done' | 'current' | 'failed' | 'pending'

/** The resting mark (FR-551): segment 0 is the signal, the other five ink. */
export const BRAND_SEGMENTS: readonly SegmentState[] = ['current', 'done', 'done', 'done', 'done', 'done']

/** Pending segments are ink at this opacity, in the indicator and the run-state favicons. */
export const PENDING_OPACITY = 0.25

// ---------------------------------------------------------------------------------------------------------------------
// Static SVG files (FR-551–FR-553). Hex colours, because files can't read the theme's CSS variables.

export interface BrandPalette {
  /** The `T`, the five ink segments and the wordmark. */
  ink: string
  /** The top-right segment (`--signal`, indigo). */
  signal: string
}

const svgOpen = (viewBox: string, width: number, height: number, label: string) =>
  `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${viewBox}" width="${String(width)}" height="${String(height)}" role="img" aria-label="${label}">`

const strokeGroup = (attrs: string, width: number, lines: readonly Line[]) =>
  `<g ${attrs} fill="none" stroke-width="${String(width)}" stroke-linecap="round">${lines.map((s) => `<path d="${linePath(s)}"/>`).join('')}</g>`

/**
 * The mark's shapes with a colour per segment: `segmentPaint[i]` is an attribute string for segment i (a `stroke` or a
 * `class`, plus an optional `opacity`), `inkPaint` the T's.
 */
function markShapes(mark: MarkGeometry, segmentPaint: readonly string[], inkPaint: string) {
  const segments = mark.segments.map((s, i) => `<path d="${linePath(s)}" ${segmentPaint[i] ?? ''}/>`).join('')
  return (
    `<g fill="none" stroke-width="${String(mark.segmentWidth)}" stroke-linecap="round">${segments}</g>` +
    strokeGroup(inkPaint, mark.monogramWidth, mark.monogram)
  )
}

/** Segment paints for the brand mark: the signal on segment 0, ink elsewhere (or ink everywhere when `mono`). */
const brandPaint = (palette: BrandPalette, mono: boolean) =>
  BRAND_SEGMENTS.map((state) => `stroke="${state === 'current' && !mono ? palette.signal : palette.ink}"`)

function wordmarkShapes(ink: string) {
  const paths = WORDMARK.paths.map((d) => `<path d="${d}"/>`).join('')
  const { cx, cy, r } = WORDMARK.dot
  return (
    `<g fill="none" stroke="${ink}" stroke-width="${String(WORDMARK.strokeWidth)}" stroke-linecap="round" stroke-linejoin="round">${paths}</g>` +
    `<circle cx="${String(cx)}" cy="${String(cy)}" r="${String(r)}" fill="${ink}"/>`
  )
}

const COMMENT =
  '<!-- Tevrin. Segments are stages, gaps are gates; the top-right segment is the signal. Generated by frontend/scripts/brand-assets.ts. -->'

/**
 * The mark (FR-551): an ink `T` and five ink segments, the top-right one in the signal colour; `mono` draws all of it in
 * ink. `small` draws the FR-552 small mark (for files shown under 32 px).
 */
export function markSvg(palette: BrandPalette, options: { mono?: boolean; size?: number; small?: boolean } = {}) {
  const size = options.size ?? 256
  const mark = options.small ? SMALL_MARK : MARK
  return (
    `${svgOpen('0 0 64 64', size, size, 'Tevrin')}${COMMENT}` +
    `${markShapes(mark, brandPaint(palette, options.mono ?? false), `stroke="${palette.ink}"`)}</svg>\n`
  )
}

/** The lockup: the mark and the wordmark "tevrin" (FR-551 keeps the wordmark). */
export function lockupSvg(palette: BrandPalette, options: { mono?: boolean } = {}) {
  return (
    `${svgOpen(LOCKUP_VIEWBOX, 774, 192, 'Tevrin')}${COMMENT}` +
    `${markShapes(MARK, brandPaint(palette, options.mono ?? false), `stroke="${palette.ink}"`)}${wordmarkShapes(palette.ink)}</svg>\n`
  )
}

/** A favicon palette: the brand colours plus the status tones the run-state icons use. */
export interface FaviconPalette extends BrandPalette {
  success: string
  destructive: string
}

/** FR-553 (§4.126): the run-state favicons. `default` is the brand mark. */
export type RunFavicon = 'default' | 'running' | 'waiting' | 'failed' | 'done'

/** The colour class of each segment per favicon: ink, signal (`sig`), success (`ok`), destructive (`bad`), or `pending`. */
const FAVICON_SEGMENTS: Record<RunFavicon, readonly ('ink' | 'sig' | 'ok' | 'bad' | 'pending')[]> = {
  // The brand mark: segment 0 the signal, the other five ink.
  default: ['sig', 'ink', 'ink', 'ink', 'ink', 'ink'],
  // Running: one signal segment, the rest still to come.
  running: ['sig', 'pending', 'pending', 'pending', 'pending', 'pending'],
  // Waiting for you: the whole ring in the signal colour (the "filled" style of §4.127).
  waiting: ['sig', 'sig', 'sig', 'sig', 'sig', 'sig'],
  failed: ['bad', 'bad', 'bad', 'bad', 'bad', 'bad'],
  done: ['ok', 'ok', 'ok', 'ok', 'ok', 'ok'],
}

/**
 * favicon.svg and the run-state icons (FR-552, FR-553): the small mark, light colours by default and dark ones when the
 * browser UI is dark (SVG favicons honour prefers-color-scheme). Static files, so the CSP's `img-src` is unchanged.
 */
export function faviconSvg(light: FaviconPalette, dark: FaviconPalette, state: RunFavicon = 'default') {
  const rules = (p: FaviconPalette) =>
    `.ink{stroke:${p.ink}}.sig{stroke:${p.signal}}.ok{stroke:${p.success}}.bad{stroke:${p.destructive}}`
  const style = `<style>${rules(light)}@media (prefers-color-scheme: dark){${rules(dark)}}</style>`
  const paint = FAVICON_SEGMENTS[state].map((c) => (c === 'pending' ? `class="ink" opacity="${String(PENDING_OPACITY)}"` : `class="${c}"`))
  const label = state === 'default' ? 'Tevrin' : `Tevrin: ${state}`
  return `${svgOpen('0 0 64 64', 32, 32, label)}${COMMENT}${style}${markShapes(SMALL_MARK, paint, 'class="ink"')}</svg>\n`
}

/**
 * An app icon on a solid tile (icon-32.png, apple-touch-icon.png). `small` draws the FR-552 small mark (icon-32.png);
 * `radius` 0 gives a full-bleed square (iOS rounds it itself).
 */
export function tileIconSvg(
  palette: BrandPalette & { surface: string },
  options: { size: number; radius: number; scale: number; small: boolean },
) {
  const offset = 32 * (1 - options.scale)
  const mark = options.small ? SMALL_MARK : MARK
  return (
    svgOpen('0 0 64 64', options.size, options.size, 'Tevrin') +
    `<rect width="64" height="64" rx="${String(options.radius)}" fill="${palette.surface}"/>` +
    `<g transform="translate(${String(offset)} ${String(offset)}) scale(${String(options.scale)})">${markShapes(mark, brandPaint(palette, false), `stroke="${palette.ink}"`)}</g></svg>\n`
  )
}

/** The product's tagline (metadata descriptions). */
export const TAGLINE = 'Ship software with AI agents, under human control.'

/** §7.1 (D-1.0.0-93): the hero headline and its FR-555 second line, also on og.png. */
export const HEADLINE = ['AI workflows you can watch,', 'approve and ship.'] as const
export const HEADLINE_SECOND = 'Agents do the work. You decide at the gates.'

/**
 * og.png (1200 × 630, FR-551): the dark lockup and the §7.1 headline, two-tone (the second line muted), on the dark
 * surface. No gradient. `fontFamily` is the family the renderer has loaded (Geist).
 */
export function ogSvg(palette: BrandPalette & { surface: string; muted: string }, fontFamily: string) {
  const lockupScale = 1.25
  const text = (y: number, size: number, fill: string, content: string) =>
    `<text x="96" y="${String(y)}" font-family="${fontFamily}" font-size="${String(size)}" font-weight="500" letter-spacing="${String(-0.02 * size)}" fill="${fill}">${content}</text>`
  return (
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1200 630" width="1200" height="630">` +
    `<rect width="1200" height="630" fill="${palette.surface}"/>` +
    `<g transform="translate(96 80) scale(${String(lockupScale)})">${markShapes(MARK, brandPaint(palette, false), `stroke="${palette.ink}"`)}${wordmarkShapes(palette.ink)}</g>` +
    text(330, 72, palette.ink, HEADLINE[0]) +
    text(414, 72, palette.ink, HEADLINE[1]) +
    text(500, 40, palette.muted, HEADLINE_SECOND) +
    `</svg>`
  )
}
