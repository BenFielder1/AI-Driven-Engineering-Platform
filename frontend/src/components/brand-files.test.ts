import { existsSync, readFileSync, statSync } from 'node:fs'
import path from 'node:path'
import { describe, expect, it } from 'vitest'

import { BRAND_COLORS } from '../lib/ui/tokens'
import { authBrandFiles, brandSvgFiles, RUN_FAVICONS } from './brand-files'

/** FR-551–FR-553: the static brand files `npm run brand:assets` writes, checked against the generator. */

// Vitest runs from frontend/.
const frontend = process.cwd()
const repo = path.resolve(frontend, '..')
const docsBrand = path.join(repo, 'docs/1.0.0/brand')
const publicDir = path.join(frontend, 'public')
const authBrand = path.join(repo, 'backend/src/Tevrin.Auth/wwwroot/brand')

/** The file as text, line endings normalised (a Windows checkout may have CRLF). */
const read = (file: string) => readFileSync(file, 'utf8').replace(/\r\n/g, '\n')

/** Width and height from a PNG's IHDR chunk. */
function pngSize(file: string): { width: number; height: number } {
  const bytes = readFileSync(file)
  expect(bytes.subarray(1, 4).toString('ascii')).toBe('PNG')
  return { width: bytes.readUInt32BE(16), height: bytes.readUInt32BE(20) }
}

const files = brandSvgFiles()
const { light, dark } = BRAND_COLORS

describe('FR-551: the brand files are fresh and have no gradient', () => {
  it('FR551_files_fresh: docs/1.0.0/brand, public/ and the auth wwwroot hold exactly what the generator writes', () => {
    for (const [name, svg] of Object.entries(files.docs)) {
      expect(read(path.join(docsBrand, name)), `docs/1.0.0/brand/${name}`).toBe(svg)
    }
    for (const [name, svg] of Object.entries(files.public)) {
      expect(read(path.join(publicDir, name)), `public/${name}`).toBe(svg)
    }
    for (const [name, svg] of Object.entries(authBrandFiles())) {
      expect(read(path.join(authBrand, name)), `Tevrin.Auth/wwwroot/brand/${name}`).toBe(svg)
    }
  })

  it('FR551_no_gradient: no generated SVG contains a linearGradient', () => {
    for (const svg of [...Object.values(files.docs), ...Object.values(files.public), ...Object.values(authBrandFiles())]) {
      expect(svg).not.toContain('linearGradient')
      expect(svg).not.toContain('url(#')
    }
  })

  it('FR551_frozen: docs/0.6.0/brand keeps the 0.6.0 files as history (the generator no longer writes there)', () => {
    const old = path.join(repo, 'docs/0.6.0/brand/tevrin-lockup-light.svg')
    expect(existsSync(old)).toBe(true)
    expect(read(old)).toContain('linearGradient')
  })

  it('FR551_colours: full-colour files have ink segments and one signal segment; mono files are ink only', () => {
    const count = (svg: string, colour: string) => svg.split(`stroke="${colour}"`).length - 1
    const markLight = files.docs['tevrin-mark-light.svg'] ?? ''
    const markDark = files.docs['tevrin-mark-dark.svg'] ?? ''
    // Five ink segments plus the T group; one signal segment.
    expect(count(markLight, light.signal)).toBe(1)
    expect(count(markLight, light.ink)).toBe(6)
    expect(count(markDark, dark.signal)).toBe(1)
    expect(count(markDark, dark.ink)).toBe(6)
    expect(markLight).not.toContain(dark.ink)
    expect(markDark).not.toContain(light.ink)
    for (const name of ['tevrin-mark-mono-light.svg', 'tevrin-lockup-mono-dark.svg', 'tevrin-mark-small-mono-light.svg']) {
      const svg = files.docs[name] ?? ''
      expect(svg, name).not.toContain(light.signal)
      expect(svg, name).not.toContain(dark.signal)
    }
    expect(files.docs['tevrin-lockup-light.svg']).toContain(light.signal)
  })

  it('FR551_png: icon-32.png is 32 px, apple-touch-icon.png 180 px, og.png 1200 x 630 and under 100 KB', () => {
    expect(pngSize(path.join(publicDir, 'icon-32.png'))).toEqual({ width: 32, height: 32 })
    expect(pngSize(path.join(publicDir, 'apple-touch-icon.png'))).toEqual({ width: 180, height: 180 })
    expect(pngSize(path.join(publicDir, 'og.png'))).toEqual({ width: 1200, height: 630 })
    expect(statSync(path.join(publicDir, 'og.png')).size).toBeLessThan(100 * 1024)
  })
})

describe('FR-552, FR-553: favicons', () => {
  it('FR552_favicon_small: favicon.svg draws the small mark and switches to the dark colours when the browser UI is dark', () => {
    const svg = files.public['favicon.svg'] ?? ''
    expect(svg).toContain(`stroke-width="8"`)
    expect(svg).toContain(`@media (prefers-color-scheme: dark){.ink{stroke:${dark.ink}}.sig{stroke:${dark.signal}}`)
    expect(svg).toContain(`.ink{stroke:${light.ink}}.sig{stroke:${light.signal}}`)
  })

  it('FR553_run_favicons: five static run-state icons in public/brand/, the default being the brand mark', () => {
    expect(RUN_FAVICONS).toEqual(['default', 'running', 'waiting', 'failed', 'done'])
    for (const state of RUN_FAVICONS) {
      expect(existsSync(path.join(publicDir, 'brand', `favicon-${state}.svg`)), state).toBe(true)
    }
    const classes = (state: string) =>
      [...(files.public[`brand/favicon-${state}.svg`] ?? '').matchAll(/<path d="[^"]+" class="(\w+)"( opacity)?/g)].map(
        (m) => (m[2] ? 'pending' : m[1]),
      )
    expect(classes('default')).toEqual(['sig', 'ink', 'ink', 'ink', 'ink', 'ink'])
    expect(classes('running')).toEqual(['sig', 'pending', 'pending', 'pending', 'pending', 'pending'])
    expect(classes('waiting')).toEqual(Array<string>(6).fill('sig'))
    expect(classes('failed')).toEqual(Array<string>(6).fill('bad'))
    expect(classes('done')).toEqual(Array<string>(6).fill('ok'))
    expect(files.public['brand/favicon-default.svg']).toBe(files.public['favicon.svg'])
  })
})
