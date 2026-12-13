/**
 * FR-551–FR-553: the static SVG brand files, by path, as the generator writes them. scripts/brand-assets.ts writes these
 * maps; brand-files.test.ts checks the committed files equal them. Imports use the `.ts` extension: the script runs this
 * with Node's type stripping.
 */
import { faviconSvg, lockupSvg, markSvg, type RunFavicon } from './brand-geometry.ts'
import { BRAND_COLORS } from '../lib/ui/tokens.ts'

const { light, dark } = BRAND_COLORS

/** The run-state favicons (§4.126), served from public/brand/ and kept as sources in docs/1.0.0/brand/. */
export const RUN_FAVICONS: readonly RunFavicon[] = ['default', 'running', 'waiting', 'failed', 'done']

/** The SVGs for docs/1.0.0/brand/ (sources) and public/ (served copies), each keyed by its path in that folder. */
export function brandSvgFiles(): { docs: Record<string, string>; public: Record<string, string> } {
  const marks: Record<string, string> = {
    'tevrin-mark-light.svg': markSvg(light),
    'tevrin-mark-dark.svg': markSvg(dark),
    'tevrin-mark-mono-light.svg': markSvg(light, { mono: true }),
    'tevrin-mark-mono-dark.svg': markSvg(dark, { mono: true }),
    'tevrin-mark-small-light.svg': markSvg(light, { small: true, size: 24 }),
    'tevrin-mark-small-dark.svg': markSvg(dark, { small: true, size: 24 }),
    'tevrin-mark-small-mono-light.svg': markSvg(light, { small: true, mono: true, size: 24 }),
    'tevrin-mark-small-mono-dark.svg': markSvg(dark, { small: true, mono: true, size: 24 }),
    'tevrin-lockup-light.svg': lockupSvg(light),
    'tevrin-lockup-dark.svg': lockupSvg(dark),
    'tevrin-lockup-mono-light.svg': lockupSvg(light, { mono: true }),
    'tevrin-lockup-mono-dark.svg': lockupSvg(dark, { mono: true }),
  }
  const favicons = Object.fromEntries(RUN_FAVICONS.map((state) => [`favicon-${state}.svg`, faviconSvg(light, dark, state)]))
  return {
    docs: { ...marks, ...favicons, 'tevrin-favicon.svg': faviconSvg(light, dark) },
    public: {
      'favicon.svg': faviconSvg(light, dark),
      ...Object.fromEntries(Object.entries({ ...marks, ...favicons }).map(([name, svg]) => [`brand/${name}`, svg])),
    },
  }
}

/**
 * FR-557: the auth host's marks (wwwroot/brand/): the small mark for the pages' logo (FR-552) and the favicon.
 */
export function authBrandFiles(): Record<string, string> {
  return {
    'tevrin-mark-small-light.svg': markSvg(light, { small: true, size: 24 }),
    'tevrin-mark-small-dark.svg': markSvg(dark, { small: true, size: 24 }),
    'tevrin-favicon.svg': faviconSvg(light, dark),
  }
}
