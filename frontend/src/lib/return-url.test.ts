import { describe, expect, it } from 'vitest'

import { safeAppPath, safeReturnUrl } from './return-url'

// FR-535, §4.123: the web app sanitises a return URL with the same rules as the API's ReturnUrls.Sanitize.
describe('safeReturnUrl matches ReturnUrls.Sanitize', () => {
  it.each([
    ['/api', '/home'],
    ['/api/auth/me', '/home'],
    ['/api?x=1', '/home'],
    ['/api#top', '/home'],
    ['/API/auth/me', '/home'],
    ['/Api', '/home'],
    ['/LOGIN', '/home'],
    ['/Login?returnUrl=%2Fhome', '/home'],
    ['/login/', '/home'],
    ['/Register', '/home'],
    ['/REGISTER#form', '/home'],
    // Like the API's ReturnUrls.Sanitize, anything starting /api is refused, not only /api and its sub-paths.
    ['/api-docs', '/home'],
    ['/APIary/x', '/home'],
  ])('FR535: %s is sign-in or the API in any letter case → %s', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected)
  })

  it.each([
    ['/logins', '/logins'],
    ['/registered?x=1', '/registered?x=1'],
  ])('FR535: %s only starts with those letters, so it is an app path → %s', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected)
  })

  it.each([
    ['/home\u0000'],
    ['/\t/evil.example'],
    ['/\n/evil.example'],
    ['/build\r\n/x'],
    ['/home\u007f'],
    ['/home\u0085'],
    ['/home\u009f'],
  ])('FR535: %j carries a control character → /home', (input) => {
    expect(safeReturnUrl(input)).toBe('/home')
  })

  it.each([
    ['/', '/'],
    ['/build/42?tab=gates', '/build/42?tab=gates'],
    ['/home x', '/home x'],
  ])('FR535: %j is a local path → %s', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected)
  })

  it.each([['//evil.example/x'], ['/\\evil.example'], ['https://evil.example'], ['home'], [''], [42], [null]])(
    'FR535: %j is not a local path → /home',
    (input) => {
      expect(safeReturnUrl(input)).toBe('/home')
    },
  )

  it('FR535: safeAppPath refuses the same paths', () => {
    expect(safeAppPath('/API/x')).toBeNull()
    expect(safeAppPath('/home\u0000')).toBeNull()
    expect(safeAppPath('/apiary')).toBeNull()
  })
})
