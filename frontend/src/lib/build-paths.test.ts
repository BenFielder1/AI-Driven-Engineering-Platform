import { describe, expect, it } from 'vitest'

import { buildRedirectLocation } from './build-paths'

describe('FR-528, SPEC §4.124: /projects… redirects to /build…', () => {
  it.each([
    ['/projects', '/build'],
    ['/projects/new', '/build/new'],
    ['/projects/import', '/build/import'],
    ['/projects/abc', '/build/abc'],
    ['/projects/abc/settings/git', '/build/abc/settings/git'],
    ['/projects?status=active&page=2', '/build?status=active&page=2'],
    ['/projects/new?source=import', '/build/new?source=import'],
    ['/projects/abc/artifacts?tab=history', '/build/abc/artifacts?tab=history'],
    // A removed page (FR-447) still redirects, then gets the not-found page: one rule.
    ['/projects/abc/pipeline', '/build/abc/pipeline'],
    ['/projects/', '/build/'],
  ])('FR528_build_redirect: %s → %s', (from, to) => {
    expect(buildRedirectLocation(from)).toBe(to)
  })

  it('FR528_build_redirect_example: the §4.124 example keeps the path and the query', () => {
    expect(buildRedirectLocation('/projects/0193b2/artifacts/spec?version=3')).toBe('/build/0193b2/artifacts/spec?version=3')
  })

  it.each(['/projectsx', '/projects-old/abc', '/api/projects', '/api/projects/abc/artifacts', '/build', '/build/abc', '/engine/e1', '/marketplace', '/apps', '/home', '/'])(
    'FR528_no_redirect: %s is left alone (whole segments only; the API is unchanged)',
    (url) => {
      expect(buildRedirectLocation(url)).toBeUndefined()
    },
  )

  it('FR528_build_redirect_same_origin: the Location is always a same-origin /build path', () => {
    expect(buildRedirectLocation('/projects//evil.example')).toBe('/build//evil.example')
    expect(buildRedirectLocation('/projects/..%2F..%2Fadmin')).toBe('/build/..%2F..%2Fadmin')
  })
})
