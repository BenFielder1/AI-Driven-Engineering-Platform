import { render } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'

import type { RunWord } from './segment-states'
import { useRunFavicon } from './use-run-favicon'

function Probe({ word }: { word: RunWord | undefined }) {
  useRunFavicon(word)
  return null
}

const svgIcon = () => document.head.querySelector<HTMLLinkElement>('link[rel~="icon"][type="image/svg+xml"]')

describe('FR-553: useRunFavicon', () => {
  beforeEach(() => {
    const link = document.createElement('link')
    link.rel = 'icon'
    link.type = 'image/svg+xml'
    link.setAttribute('href', '/favicon.svg')
    document.head.appendChild(link)
  })

  afterEach(() => {
    document.head.querySelectorAll('link[rel~="icon"]').forEach((l) => {
      l.remove()
    })
  })

  it('FR553_favicon_waiting: a run waiting on a gate the viewer can decide shows favicon-waiting.svg; leaving restores the default', () => {
    const { unmount } = render(<Probe word="Waiting for you" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-waiting.svg')
    unmount()
    expect(svgIcon()).toHaveAttribute('href', '/favicon.svg')
  })

  it('FR553_favicon_states: the icon follows the run word as it changes', () => {
    const { rerender, unmount } = render(<Probe word="Running" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-running.svg')
    rerender(<Probe word="Waiting for approval" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-running.svg')
    rerender(<Probe word="Failed" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-failed.svg')
    rerender(<Probe word="Done" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-done.svg')
    rerender(<Probe word="Cancelled" />)
    expect(svgIcon()).toHaveAttribute('href', '/favicon.svg')
    rerender(<Probe word={undefined} />)
    expect(svgIcon()).toHaveAttribute('href', '/favicon.svg')
    unmount()
    expect(svgIcon()).toHaveAttribute('href', '/favicon.svg')
    expect(document.head.querySelectorAll('link[rel~="icon"]')).toHaveLength(1)
  })

  it('FR553_favicon_added: with no SVG icon link it adds one and removes it on unmount', () => {
    svgIcon()?.remove()
    const { unmount } = render(<Probe word="Running" />)
    expect(svgIcon()).toHaveAttribute('href', '/brand/favicon-running.svg')
    unmount()
    expect(svgIcon()).toBeNull()
  })
})
