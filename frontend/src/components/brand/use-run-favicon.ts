import { useEffect } from 'react'

import type { RunFavicon } from '../brand-geometry'
import { runFaviconFor, type RunWord } from './segment-states'

/** FR-553: the served run-state icons (public/brand/, written by `npm run brand:assets`). */
export const runFaviconHref = (icon: RunFavicon) => `/brand/favicon-${icon}.svg`

/**
 * FR-553 (§4.126): while mounted, the tab's SVG icon shows the run's state (`favicon-waiting.svg` for "Waiting for you",
 * `favicon-running.svg` for Running and the other waiting words, failed, done); Cancelled, `undefined` (not loaded) and
 * unmounting (leaving the page) restore the default icon. It changes the `href` of the existing
 * `<link rel="icon" type="image/svg+xml">` (adding one if there is none) and puts the original back on cleanup. Static
 * files, so the CSP's `img-src` is unchanged.
 */
export function useRunFavicon(word: RunWord | undefined) {
  useEffect(() => {
    const icon = word ? runFaviconFor(word) : 'default'
    let link = document.head.querySelector<HTMLLinkElement>('link[rel~="icon"][type="image/svg+xml"]')
    const added = link === null
    if (link === null) {
      link = document.createElement('link')
      link.rel = 'icon'
      link.type = 'image/svg+xml'
      document.head.appendChild(link)
    }
    const original = link.getAttribute('href')
    if (icon === 'default') {
      if (added) {
        link.setAttribute('href', runFaviconHref('default'))
      }
    } else {
      link.setAttribute('href', runFaviconHref(icon))
    }
    const target = link
    return () => {
      if (added) {
        target.remove()
      } else if (original !== null) {
        target.setAttribute('href', original)
      }
    }
  }, [word])
}
