import { render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../test/axe'
import { BrandLockup, BrandMark } from './brand'
import { FULL_MARK_MIN_PX, MARK, markForSize, narrowestGap, SMALL_MARK } from './brand-geometry'

afterEach(() => {
  document.documentElement.className = ''
})

describe('FR-196, FR-551: BrandMark and BrandLockup', () => {
  for (const theme of THEMES) {
    it(`FR196_lockup_${theme}: the lockup reads "Tevrin" (no subtitle) and axe finds no violations`, async () => {
      setTheme(theme)
      const { container } = render(
        <a href="#brand">
          <BrandLockup />
        </a>,
      )
      const link = screen.getByRole('link')
      expect(link).toHaveAccessibleName('Tevrin')
      expect(link).toHaveTextContent(/^Tevrin$/)
      expect(container.querySelectorAll('svg[aria-hidden="true"]')).toHaveLength(2)
      expect(await axeViolations(container)).toEqual([])
    })

    it(`FR196_mark_${theme}: the mark is decorative by default, an image with a name when titled, and passes axe`, async () => {
      setTheme(theme)
      const { container } = render(
        <div>
          <BrandMark />
          <BrandMark title="Tevrin" />
        </div>,
      )
      expect(screen.getAllByRole('img', { name: 'Tevrin' })).toHaveLength(1)
      expect(await axeViolations(container)).toEqual([])
    })
  }

  it('FR551_mark_colours: the T and five segments are currentColor (ink), the top-right segment is --signal; no gradient', () => {
    const { container } = render(<BrandMark />)
    const segments = [...(container.querySelector('[data-part="segments"]')?.querySelectorAll('path') ?? [])]
    expect(segments).toHaveLength(6)
    expect(segments.map((p) => p.getAttribute('stroke'))).toEqual(['var(--signal)', ...Array<string>(5).fill('currentColor')])
    expect(container.querySelector('[data-part="monogram"]')?.getAttribute('stroke')).toBe('currentColor')
    expect(container.querySelector('linearGradient')).toBeNull()
    expect(container.innerHTML).not.toMatch(/brand-from|brand-to/)
  })

  it('FR551_mono: the mono mark is one colour (currentColor), the T and all six segments', () => {
    const { container } = render(<BrandMark mono />)
    expect(container.querySelector('linearGradient')).toBeNull()
    const strokes = [...container.querySelectorAll('[data-part="segments"] path')].map((p) => p.getAttribute('stroke'))
    expect(strokes).toEqual(Array<string>(6).fill('currentColor'))
  })

  it('FR552_small_in_ui: BrandMark and BrandLockup draw the small mark at 16-24 px and the full mark from 32 px', () => {
    const { container } = render(
      <div>
        {([16, 20, 24, 32, 40, 48] as const).map((size) => (
          <BrandMark key={size} size={size} />
        ))}
        <BrandLockup size={24} />
      </div>,
    )
    const variants = [...container.querySelectorAll('[data-slot="brand-mark"]')].map((m) => m.getAttribute('data-variant'))
    expect(variants).toEqual(['small', 'small', 'small', 'full', 'full', 'full', 'small'])
    const small = container.querySelector('[data-slot="brand-mark"]')
    expect(small?.querySelector('[data-part="segments"]')?.getAttribute('stroke-width')).toBe(String(SMALL_MARK.segmentWidth))
  })

  it('FR196_wordmark_hidden: a visually hidden wordmark (collapsed sidebar) still names the product', () => {
    render(
      <a href="#brand">
        <BrandLockup wordmarkClassName="sr-only" />
      </a>,
    )
    expect(screen.getByRole('link')).toHaveAccessibleName('Tevrin')
  })
})

describe('FR-552: brand geometry', () => {
  it('FR196_gates: six segments, and the gaps (gates) between them are visible', () => {
    expect(MARK.segments).toHaveLength(6)
    expect(narrowestGap(MARK)).toBeGreaterThan(3)
  })

  it('FR552_small_16px: at 16 px every gap of the small mark is at least 1.5 px and each segment at least 2 px wide', () => {
    // 64 units -> 16 px: 4 units per pixel.
    const unitsPerPx = 64 / 16
    expect(narrowestGap(SMALL_MARK) / unitsPerPx).toBeGreaterThanOrEqual(1.5)
    expect(SMALL_MARK.segmentWidth / unitsPerPx).toBeGreaterThanOrEqual(2)
    for (const s of SMALL_MARK.segments) {
      // Visible length along the edge, round caps included.
      expect((Math.hypot(s.x2 - s.x1, s.y2 - s.y1) + SMALL_MARK.segmentWidth) / unitsPerPx).toBeGreaterThanOrEqual(2)
    }
    // Thicker segments and wider gaps than the full mark.
    expect(SMALL_MARK.segmentWidth).toBeGreaterThan(MARK.segmentWidth)
    expect(narrowestGap(SMALL_MARK)).toBeGreaterThan(narrowestGap(MARK))
    // The ring stays inside the 64-unit box.
    for (const s of SMALL_MARK.segments) {
      for (const v of [s.x1, s.y1, s.x2, s.y2]) {
        expect(Math.abs(v - 32) + SMALL_MARK.segmentWidth / 2).toBeLessThanOrEqual(32)
      }
    }
  })

  it('FR552_full_min: the full mark is never drawn below 32 px', () => {
    expect(FULL_MARK_MIN_PX).toBe(32)
    for (let px = 1; px < 32; px++) {
      expect(markForSize(px), `${String(px)} px`).toBe(SMALL_MARK)
    }
    for (const px of [32, 40, 48, 64, 256]) {
      expect(markForSize(px), `${String(px)} px`).toBe(MARK)
    }
  })
})
