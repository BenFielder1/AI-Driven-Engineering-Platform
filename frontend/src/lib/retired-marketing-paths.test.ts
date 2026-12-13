import { describe, expect, it } from 'vitest'

import { retiredMarketingRedirectLocation } from './retired-marketing-paths'

describe('FR-545: /self-host redirects to /', () => {
  it.each([
    ['/self-host', '/'],
    ['/self-host/', '/'],
    ['/self-host?ref=docs', '/?ref=docs'],
    ['/self-host/kubernetes?x=1', '/?x=1'],
  ])('FR545_self_host_redirect: %s → %s', (url, location) => {
    expect(retiredMarketingRedirectLocation(url)).toBe(location)
  })

  it.each(['/', '/self-hosting', '/selfhost', '/product', '/api/self-host', '/faq?q=self-host'])('FR545_other_paths_untouched: %s', (url) => {
    expect(retiredMarketingRedirectLocation(url)).toBeUndefined()
  })
})
