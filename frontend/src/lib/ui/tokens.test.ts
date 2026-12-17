import { describe, expect, it } from 'vitest'

import css from '../../index.css?raw'
import { compositeOver, contrastOnSrgb, contrastRatio, oklchToSrgb, parseOklch, relativeLuminance, WCAG_AA_NON_TEXT, WCAG_AA_TEXT } from './contrast'
import {
  BRAND_COLORS,
  BRAND_INK_PAIRS,
  DISPLAY_TYPE,
  MOTION,
  NON_TEXT_PAIRS,
  RADIUS,
  TEXT_PAIRS,
  TINTED_TEXT_PAIRS,
  TOKEN_NAMES,
  tokens,
  TYPE_SCALE,
  type ThemeName,
} from './tokens'

const THEMES: ThemeName[] = ['dark', 'light']

describe('oklch colour maths', () => {
  it('parses oklch() strings and rejects anything else', () => {
    expect(parseOklch('oklch(0.78 0.18 195)')).toEqual({ l: 0.78, c: 0.18, h: 195 })
    expect(parseOklch('oklch(50% 0 0)')).toEqual({ l: 0.5, c: 0, h: 0 })
    expect(() => parseOklch('#fff')).toThrow()
  })

  it('maps white and black to the luminance extremes (21:1)', () => {
    expect(relativeLuminance(oklchToSrgb(parseOklch('oklch(1 0 0)')))).toBeCloseTo(1, 3)
    expect(relativeLuminance(oklchToSrgb(parseOklch('oklch(0 0 0)')))).toBeCloseTo(0, 6)
    expect(contrastRatio('oklch(1 0 0)', 'oklch(0 0 0)')).toBeCloseTo(21, 1)
  })

  it('composites a tint over a surface in sRGB (the 0.2.0 axe run: #007f84 at 15% over the light sidebar)', () => {
    const surface = compositeOver('oklch(0.50 0.19 195)', 0.15, 'oklch(0.98 0.003 260)')
    // axe measured 3.74:1 for the old light primary on this surface (#d3e7e9).
    expect(contrastOnSrgb('oklch(0.50 0.19 195)', surface)).toBeCloseTo(3.7, 1)
    expect(contrastOnSrgb('oklch(1 0 0)', compositeOver('oklch(0 0 0)', 0, 'oklch(1 0 0)'))).toBeCloseTo(1, 3)
  })

  it('is symmetric', () => {
    expect(contrastRatio('oklch(0.97 0.005 260)', 'oklch(0.06 0.01 260)')).toBe(
      contrastRatio('oklch(0.06 0.01 260)', 'oklch(0.97 0.005 260)'),
    )
  })
})

describe('FR-202 / FR-554: design tokens meet WCAG 2.2 AA in both themes', () => {
  for (const theme of THEMES) {
    for (const [fg, bg] of TEXT_PAIRS) {
      const ratio = contrastRatio(tokens[theme][fg], tokens[theme][bg])
      it(`FR202_${theme}: text ${fg} on ${bg} >= 4.5:1 (${ratio.toFixed(2)}:1)`, () => {
        expect(ratio).toBeGreaterThanOrEqual(WCAG_AA_TEXT)
      })
    }
    for (const [fg, tint, alpha, surface] of TINTED_TEXT_PAIRS) {
      const t = tokens[theme]
      const ratio = contrastOnSrgb(t[fg], compositeOver(t[tint], alpha, t[surface]))
      it(`FR202_${theme}: text ${fg} on ${tint}/${String(alpha * 100)} over ${surface} >= 4.5:1 (${ratio.toFixed(2)}:1)`, () => {
        expect(ratio).toBeGreaterThanOrEqual(WCAG_AA_TEXT)
      })
    }
    for (const [fg, bg] of NON_TEXT_PAIRS) {
      const ratio = contrastRatio(tokens[theme][fg], tokens[theme][bg])
      it(`FR554_${theme}: UI ${fg} on ${bg} >= 3:1 (${ratio.toFixed(2)}:1)`, () => {
        expect(ratio).toBeGreaterThanOrEqual(WCAG_AA_NON_TEXT)
      })
    }
  }
})

describe('FR-196: the mark and wordmark ink is visible where the brand renders', () => {
  for (const theme of THEMES) {
    for (const [ink, surface, where] of BRAND_INK_PAIRS) {
      const ratio = contrastRatio(tokens[theme][ink], tokens[theme][surface])
      it(`FR196_${theme}: ${where} (${ink} on ${surface}) >= 3:1 (${ratio.toFixed(2)}:1)`, () => {
        expect(ratio).toBeGreaterThanOrEqual(WCAG_AA_NON_TEXT)
      })
    }
  }
})

describe('FR-202 (amends FR-53): index.css declares exactly the tokens in tokens.ts', () => {
  const block = (selector: RegExp): string => {
    const match = selector.exec(css)
    if (!match) {
      throw new Error(`Block ${String(selector)} not found in index.css`)
    }
    const start = match.index + match[0].length
    return css.slice(start, css.indexOf('}', start))
  }
  const blocks: Record<ThemeName, string> = {
    light: block(/:root,\s*\.light\s*\{/),
    dark: block(/\n\.dark\s*\{/),
  }

  for (const theme of THEMES) {
    it(`FR202_tokens_${theme}: the ${theme} block declares every token with the exact value`, () => {
      for (const name of TOKEN_NAMES) {
        expect(blocks[theme], `--${name} (${theme})`).toContain(`--${name}: ${tokens[theme][name]};`)
      }
    })
  }

  it('FR202_tokens: light is the pre-script default (:root), the radius is 0.625rem (1.1.0 §7.2, FR-583), and every token maps into @theme', () => {
    expect(blocks.light).toContain('color-scheme: light;')
    expect(blocks.dark).toContain('color-scheme: dark;')
    expect(blocks.light).toContain(`--radius: ${RADIUS};`)
    for (const name of TOKEN_NAMES) {
      expect(css).toContain(`--color-${name}: var(--${name});`)
    }
  })

  it('FR551_brand_colours: the hex colours of the static files are the tokens (ink = foreground, signal, surface, muted)', () => {
    const rgb = (hex: string) => [1, 3, 5].map((i) => Number.parseInt(hex.slice(i, i + 2), 16) / 255)
    for (const theme of THEMES) {
      const t = tokens[theme]
      const c = BRAND_COLORS[theme]
      const pairs: [string, string][] = [
        [t.foreground, c.ink],
        [t.signal, c.signal],
        [t.background, c.surface],
        [t['muted-foreground'], c.muted],
        [t.success, c.success],
        [t.destructive, c.destructive],
      ]
      for (const [oklch, hex] of pairs) {
        const actual = oklchToSrgb(parseOklch(oklch))
        rgb(hex).forEach((channel, i) => {
          // Within 3/255 per channel: the oklch values are rounded to three decimals.
          expect(Math.abs((actual[i] ?? 0) - channel), `${theme} ${oklch} vs ${hex}`).toBeLessThanOrEqual(3 / 255)
        })
      }
    }
  })

  it('FR203_type_scale: the type scale is 12/14/16/20/24/30/36/48/60 px, declared once in index.css', () => {
    const px = new Set(Object.values(TYPE_SCALE).map((rem) => Number.parseFloat(rem) * 16))
    expect([...px].sort((a, b) => a - b)).toEqual([12, 14, 16, 20, 24, 30, 36, 48, 60])
    expect(css).toContain('--text-*: initial;')
    for (const [step, size] of Object.entries(TYPE_SCALE)) {
      expect(css).toContain(`--text-${step}: ${size};`)
    }
  })

  it('FR203_fonts: Geist Sans and Geist Mono only; DM Sans and Outfit are gone', () => {
    expect(css).toContain("--font-sans: 'Geist Sans'")
    expect(css).toContain("--font-mono: 'Geist Mono'")
    expect(css).not.toMatch(/DM Sans|Outfit/)
    expect(css).not.toMatch(/@import\s+url\(\s*['"]?https?:/)
  })

  it('FR205_motion: durations are 150-250 ms, and the prefers-reduced-motion kill switch is there', () => {
    for (const [name, value] of Object.entries(MOTION)) {
      const ms = Number.parseInt(value, 10)
      expect(ms).toBeGreaterThanOrEqual(150)
      expect(ms).toBeLessThanOrEqual(250)
      expect(css).toContain(`--duration-${name}: ${value};`)
    }
    expect(css).toMatch(/@media \(prefers-reduced-motion: reduce\)\s*\{[^}]*animation-duration: 0\.01ms !important/)
  })

  it('FR202_no_orbs: the 0.2.0/0.3.0 primary glow utility is gone', () => {
    expect(css).not.toContain('.glow-primary')
  })

  it('FR555_display: text-4xl and up are weight 500 with -0.02em tracking', () => {
    for (const step of DISPLAY_TYPE.steps) {
      expect(css).toContain(`--text-${step}--font-weight: ${String(DISPLAY_TYPE.weight)};`)
      expect(css).toContain(`--text-${step}--letter-spacing: ${DISPLAY_TYPE.tracking};`)
    }
    expect(css).toMatch(/\.label,\s*\.eyebrow\s*\{[^}]*font-family: var\(--font-mono\);[^}]*letter-spacing: 0\.04em;[^}]*text-transform: uppercase;/)
  })
})

/** The hue of an oklch() colour, in degrees. */
const hue = (value: string) => parseOklch(value).h

describe('FR-554: colour roles (§7.3)', () => {
  it('FR554_retired: no brand-from, brand-to or cyan accent token remains, in tokens.ts or index.css', () => {
    for (const name of TOKEN_NAMES) {
      expect(name).not.toMatch(/brand-from|brand-to|cyan/)
    }
    expect(css).not.toMatch(/--brand-from|--brand-to|bg-brand-gradient|linear-gradient/)
    // Cyan (hue 180-240) is only a chart series now: never the ring, the signal, the primary or an accent.
    for (const theme of THEMES) {
      for (const name of ['ring', 'sidebar-ring', 'signal', 'primary', 'accent', 'sidebar-primary'] as const) {
        const h = hue(tokens[theme][name])
        expect(h >= 180 && h <= 240, `${theme} ${name} hue ${String(h)}`).toBe(false)
      }
    }
  })

  it('FR554_signal: --signal is the indigo primary, and the focus ring is the signal, in both themes', () => {
    expect(tokens.light.signal).toBe('oklch(0.511 0.23 277)')
    expect(tokens.dark.signal).toBe('oklch(0.673 0.182 276.9)')
    for (const theme of THEMES) {
      expect(tokens[theme].primary).toBe(tokens[theme].signal)
      expect(tokens[theme].ring).toBe(tokens[theme].signal)
    }
  })

  for (const theme of THEMES) {
    it(`FR554_hue_${theme}: --signal and --warning differ in hue by at least 60 degrees`, () => {
      const d = Math.abs(hue(tokens[theme].signal) - hue(tokens[theme].warning)) % 360
      expect(Math.min(d, 360 - d)).toBeGreaterThanOrEqual(60)
    })
  }

  it('FR554_warm: the neutrals are warm stone (§7.3 page, card and ink values)', () => {
    const hex = (value: string) =>
      `#${oklchToSrgb(parseOklch(value))
        .map((v) => Math.round(v * 255).toString(16).padStart(2, '0'))
        .join('')
        .toUpperCase()}`
    expect(hex(tokens.light.background)).toBe('#FAFAF9')
    expect(hex(tokens.light.card)).toBe('#FFFFFF')
    expect(hex(tokens.light.foreground)).toBe('#1C1917')
    expect(hex(tokens.light['muted-foreground'])).toBe('#57534E')
    expect(hex(tokens.light.border)).toBe('#E7E5E4')
    expect(hex(tokens.dark.background)).toBe('#0C0A09')
    expect(hex(tokens.dark.card)).toBe('#161412')
    expect(hex(tokens.dark.foreground)).toBe('#F5F5F4')
    expect(hex(tokens.dark['muted-foreground'])).toBe('#A8A29E')
    expect(hex(tokens.dark.border)).toBe('#292524')
  })
})
