import { readdirSync, readFileSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * FR-556: every animation has a reduced-motion fallback. Stylesheets declare animations (`@keyframes`, `animation:`,
 * `animation-name:`) only inside a `@media (prefers-reduced-motion: no-preference)` block, and components use Tailwind
 * `animate-*` only through the `motion-safe:` variant (or `animate-none`).
 */

// Vitest runs from frontend/.
const src = path.resolve(process.cwd(), 'src')

function files(ext: RegExp): string[] {
  return readdirSync(src, { recursive: true, encoding: 'utf8' })
    .map((f) => f.replace(/\\/g, '/'))
    .filter((f) => ext.test(f) && !/\.test\.tsx?$/.test(f) && !f.startsWith('api/generated/'))
}

const NO_PREFERENCE = /@media\s*\(\s*prefers-reduced-motion\s*:\s*no-preference\s*\)\s*\{/g

/** The stylesheet without comments and without its no-preference blocks (matched braces). */
function outsideMotionSafe(css: string): string {
  let text = css.replace(/\/\*[\s\S]*?\*\//g, '')
  for (;;) {
    NO_PREFERENCE.lastIndex = 0
    const match = NO_PREFERENCE.exec(text)
    if (!match) {
      return text
    }
    let depth = 1
    let i = match.index + match[0].length
    for (; i < text.length && depth > 0; i++) {
      if (text[i] === '{') depth++
      else if (text[i] === '}') depth--
    }
    text = text.slice(0, match.index) + text.slice(i)
  }
}

const DECLARES_ANIMATION = /@keyframes|(?:^|[\s;{])animation(?:-name)?\s*:/

/** Class tokens that use a Tailwind animate-* utility without motion-safe (animate-none is the reduced-motion reset). */
function unsafeAnimateClasses(source: string): string[] {
  return source
    .split(/[\s'"`{}]+/)
    .filter((token) => /(?:^|:)!?animate-[\w[\]-]/.test(token))
    .filter((token) => !token.split(':').includes('motion-safe') && !token.endsWith('animate-none'))
}

describe('FR-556: reduced-motion fallbacks', () => {
  it('FR556_detector: the checks catch a bare animation and accept the motion-safe forms', () => {
    expect(DECLARES_ANIMATION.test(outsideMotionSafe('.a { animation: spin 1s; }'))).toBe(true)
    expect(DECLARES_ANIMATION.test(outsideMotionSafe('@keyframes x { to { opacity: 0 } }'))).toBe(true)
    expect(
      DECLARES_ANIMATION.test(
        outsideMotionSafe('@media (prefers-reduced-motion: no-preference) { @keyframes x { to { opacity: 0 } } .a { animation: x 1s; } }'),
      ),
    ).toBe(false)
    expect(DECLARES_ANIMATION.test(outsideMotionSafe('* { animation-duration: 0.01ms !important; }'))).toBe(false)
    expect(unsafeAnimateClasses(`className="size-4 animate-spin data-[state=open]:animate-in"`)).toEqual([
      'animate-spin',
      'data-[state=open]:animate-in',
    ])
    expect(unsafeAnimateClasses(`'motion-safe:animate-pulse motion-safe:data-[state=open]:animate-in motion-reduce:animate-none'`)).toEqual([])
  })

  it('FR556_css: no stylesheet in src declares an animation outside a prefers-reduced-motion: no-preference block', () => {
    const sheets = files(/\.css$/)
    expect(sheets).toContain('index.css')
    const offenders = sheets.filter((f) => DECLARES_ANIMATION.test(outsideMotionSafe(readFileSync(path.join(src, f), 'utf8'))))
    expect(offenders).toEqual([])
  })

  it('FR556_tailwind: every Tailwind animate-* class in src goes through motion-safe:', () => {
    const sources = files(/\.tsx?$/)
    expect(sources.length).toBeGreaterThan(100)
    const offenders = sources.flatMap((f) => unsafeAnimateClasses(readFileSync(path.join(src, f), 'utf8')).map((c) => `${f}: ${c}`))
    expect(offenders).toEqual([])
  })
})
