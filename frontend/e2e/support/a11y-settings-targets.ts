import type { A11yTarget } from './a11y-lifecycle-targets.ts'

/**
 * FR-586 (1.1.0): the Settings pages, scanned by axe in both themes and checked at 375 px (a11y.spec.ts). `/account`
 * redirects to Profile; Connections is with the lifecycle targets.
 */
export function settingsTargets(): A11yTarget[] {
  return [
    {
      name: 'settings (profile)',
      path: () => '/settings/profile',
      signedIn: true,
      ready: (p) => p.getByRole('region', { name: 'Email' }),
    },
    {
      name: 'settings (security)',
      path: () => '/settings/security',
      signedIn: true,
      ready: (p) => p.getByRole('region', { name: 'Password' }),
    },
    {
      name: 'settings (appearance)',
      path: () => '/settings/appearance',
      signedIn: true,
      ready: (p) => p.getByRole('group', { name: 'Theme' }),
    },
    {
      name: 'settings (notifications)',
      path: () => '/settings/notifications',
      signedIn: true,
      ready: (p) => p.getByRole('region', { name: 'Personal channels' }),
    },
    {
      name: 'settings (API tokens)',
      path: () => '/settings/tokens',
      signedIn: true,
      ready: (p) => p.getByRole('heading', { level: 1, name: 'API tokens', exact: true }),
    },
  ]
}
