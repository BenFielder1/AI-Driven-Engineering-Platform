/**
 * FR-196, FR-551–FR-553, FR-557: writes every Tevrin brand file from one source (src/components/brand-geometry.ts and
 * the colours in src/lib/ui/tokens.ts). Reproducible: `npm run brand:assets`, then commit the output.
 *
 * - docs/1.0.0/brand/  sources (D-1.0.0-90; docs/0.6.0/brand stays frozen as history): the mark and lockup in light
 *                      (#1C1917 ink) and dark (#F5F5F4 ink), each also mono; the small mark; the favicon and the four
 *                      run-state favicons
 * - public/            served copies: favicon.svg, icon-32.png (small mark), apple-touch-icon.png (180 px), og.png
 *                      (1200 × 630), and the SVGs under public/brand/ (incl. favicon-{default,running,waiting,failed,done})
 * - backend/src/Tevrin.Auth/wwwroot/  the auth host's auth.css (from tokens.ts, FR-557) and its marks under brand/
 *
 * PNGs are rendered with resvg; og.png's text uses Geist (the TTF from the `geist` devDependency, no system fonts), so
 * the output doesn't depend on the machine. Runs with Node's type stripping (Node 24).
 */
import { mkdirSync, statSync, writeFileSync } from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

import { Resvg } from '@resvg/resvg-js'

import { authBrandFiles, brandSvgFiles } from '../src/components/brand-files.ts'
import { ogSvg, tileIconSvg } from '../src/components/brand-geometry.ts'
import { authCss } from '../src/lib/ui/auth-css.ts'
import { BRAND_COLORS } from '../src/lib/ui/tokens.ts'

const frontend = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const repo = path.resolve(frontend, '..')
const docsBrand = path.join(repo, 'docs/1.0.0/brand')
const publicDir = path.join(frontend, 'public')
const authRoot = path.join(repo, 'backend/src/Tevrin.Auth/wwwroot')
const geistMedium = path.join(frontend, 'node_modules/geist/dist/fonts/geist-sans/Geist-Medium.ttf')

const { dark } = BRAND_COLORS
const OG_MAX_BYTES = 100 * 1024

function write(file: string, content: string | Buffer) {
  mkdirSync(path.dirname(file), { recursive: true })
  writeFileSync(file, content)
  console.log(`wrote ${path.relative(repo, file)}`)
}

function png(svg: string, width: number, fonts = false): Buffer {
  const resvg = new Resvg(svg, {
    fitTo: { mode: 'width', value: width },
    font: fonts ? { fontFiles: [geistMedium], loadSystemFonts: false, defaultFontFamily: 'Geist' } : { loadSystemFonts: false },
  })
  return resvg.render().asPng()
}

const files = brandSvgFiles()
for (const [name, svg] of Object.entries(files.docs)) {
  write(path.join(docsBrand, name), svg)
}
for (const [name, svg] of Object.entries(files.public)) {
  write(path.join(publicDir, name), svg)
}
for (const [name, svg] of Object.entries(authBrandFiles())) {
  write(path.join(authRoot, 'brand', name), svg)
}
write(path.join(authRoot, 'css/auth.css'), authCss())

write(path.join(publicDir, 'icon-32.png'), png(tileIconSvg(dark, { size: 32, radius: 14, scale: 0.86, small: true }), 32))
write(path.join(publicDir, 'apple-touch-icon.png'), png(tileIconSvg(dark, { size: 180, radius: 0, scale: 0.72, small: false }), 180))

const og = path.join(publicDir, 'og.png')
write(og, png(ogSvg(dark, 'Geist'), 1200, true))
const ogBytes = statSync(og).size
if (ogBytes > OG_MAX_BYTES) {
  throw new Error(`og.png is ${String(ogBytes)} bytes, over the ${String(OG_MAX_BYTES)}-byte budget (SPEC §8)`)
}
