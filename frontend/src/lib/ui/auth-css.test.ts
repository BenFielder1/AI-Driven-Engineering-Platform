import { readFileSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

import { authCss } from './auth-css'
import { RADIUS, tokens } from './tokens'

// Vitest runs from frontend/.
const committed = path.resolve(process.cwd(), '../backend/src/Tevrin.Auth/wwwroot/css/auth.css')
const css = authCss()

describe('FR-557: auth.css is generated from tokens.ts', () => {
  it('FR557_fresh: the committed auth.css is exactly what the generator writes (run `npm run brand:assets`)', () => {
    expect(readFileSync(committed, 'utf8').replace(/\r\n/g, '\n')).toBe(css)
  })

  it('FR557_tokens: light by default and dark under prefers-color-scheme, with the token values, radius and Geist', () => {
    const dark = css.slice(css.indexOf('@media (prefers-color-scheme: dark)'))
    const light = css.slice(0, css.indexOf('@media (prefers-color-scheme: dark)'))
    for (const name of ['background', 'card', 'foreground', 'muted-foreground', 'primary', 'signal', 'ring', 'border'] as const) {
      expect(light).toContain(`--${name}: ${tokens.light[name]};`)
      expect(dark).toContain(`--${name}: ${tokens.dark[name]};`)
    }
    expect(css).toContain(`--radius: ${RADIUS};`)
    expect(css).toContain("--font-sans: 'Geist Sans'")
    expect(css).toContain("--font-mono: 'Geist Mono'")
  })

  it('FR557_selectors: keeps every selector the Razor pages use, and adds .heading-second and .label (FR-555)', () => {
    for (const selector of [
      '.skip-link',
      '.auth-main',
      '.auth-card',
      '.auth-logo img',
      '.muted',
      '.center',
      '.field',
      '.hint',
      '.field-error',
      '.form-error',
      '.button-primary',
      '.button-secondary',
      '.providers',
      '.auth-footer',
      "input[aria-invalid='true']",
      '.heading-second',
      '.label',
    ]) {
      expect(css, selector).toContain(`${selector} {`)
    }
    expect(css).toMatch(/\.label \{[^}]*font-family: var\(--font-mono\);[^}]*letter-spacing: 0\.04em;[^}]*text-transform: uppercase;/)
  })

  it('FR557_csp: nothing external, no font files, no retired colours', () => {
    expect(css).not.toMatch(/url\(|@import|@font-face|https?:/)
    expect(css).not.toMatch(/#0891b2|#22d3ee|cyan|gradient/i)
  })
})
