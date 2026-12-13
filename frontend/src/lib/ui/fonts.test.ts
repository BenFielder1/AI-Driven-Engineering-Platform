import { readdirSync, readFileSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

import { authCss } from './auth-css'
import { FONT_FAMILIES } from './tokens'

/**
 * FR-555 (D-1.0.0-91): Geist only. No page loads a font other than Geist Sans and Geist Mono: the root layout imports
 * only the two @fontsource Geist packages, nothing uses next/font or a font CDN, no stylesheet declares @font-face, and
 * every font-family in a stylesheet is one of the Geist stacks. (No route is excepted today; §3.14 would allow `/` and
 * the product pages one, and this test is where it would be listed.)
 */

// Vitest runs from frontend/.
const frontend = process.cwd()
const src = path.join(frontend, 'src')

const sources = readdirSync(src, { recursive: true, encoding: 'utf8' })
  .map((f) => f.replace(/\\/g, '/'))
  .filter((f) => /\.(tsx?|css)$/.test(f) && !/\.test\.tsx?$/.test(f) && !f.startsWith('api/generated/'))
const read = (f: string) => readFileSync(path.join(src, f), 'utf8')

const GEIST_PACKAGES = new Set(['@fontsource/geist-sans', '@fontsource/geist-mono'])

describe('FR-555: Geist Sans and Geist Mono only', () => {
  it('FR555_imports: only the two Geist @fontsource packages are imported; no next/font, no font CDN', () => {
    const offenders: string[] = []
    for (const f of sources) {
      const text = read(f)
      for (const m of text.matchAll(/['"](@fontsource(?:-variable)?\/[\w-]+)/g)) {
        if (!GEIST_PACKAGES.has(m[1] ?? '')) offenders.push(`${f}: ${m[1] ?? ''}`)
      }
      if (/['"]next\/font|fonts\.googleapis|fonts\.gstatic|use\.typekit/.test(text)) offenders.push(`${f}: font loader or CDN`)
    }
    expect(offenders).toEqual([])
    const layout = read('app/layout.tsx')
    expect(layout).toMatch(/import '@fontsource\/geist-sans\//)
    expect(layout).toMatch(/import '@fontsource\/geist-mono\//)
  })

  it('FR555_dependencies: the only font packages the frontend depends on are the Geist ones', () => {
    const pkg = JSON.parse(readFileSync(path.join(frontend, 'package.json'), 'utf8')) as {
      dependencies?: Record<string, string>
      devDependencies?: Record<string, string>
    }
    const names = Object.keys({ ...pkg.dependencies, ...pkg.devDependencies }).filter((n) => n.startsWith('@fontsource'))
    expect(names.sort()).toEqual([...GEIST_PACKAGES].sort())
  })

  it('FR555_stylesheets: no @font-face, and every font-family is a Geist stack', () => {
    const sheets = [...sources.filter((f) => f.endsWith('.css')).map((f) => ({ f, text: read(f) })), { f: 'auth.css', text: authCss() }]
    expect(FONT_FAMILIES.sans.startsWith("'Geist Sans'")).toBe(true)
    expect(FONT_FAMILIES.mono.startsWith("'Geist Mono'")).toBe(true)
    for (const { f, text } of sheets) {
      expect(text, f).not.toContain('@font-face')
      for (const m of text.matchAll(/font-family:\s*([^;]+);/g)) {
        expect(m[1], f).toMatch(/^var\(--font-(sans|heading|mono)\)$/)
      }
      for (const m of text.matchAll(/--font-(?:sans|heading|mono):\s*([^;]+);/g)) {
        expect(m[1], f).toMatch(/^'Geist (Sans|Mono)'/)
      }
    }
  })
})
