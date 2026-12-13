import { vi } from 'vitest'

import { fullPageNavigation } from '../lib/navigation'

/** FR-536, FR-538: the full-page navigations made in this test (stubbed in src/test/setup.ts), oldest first. */
export function fullPageNavigations(): string[] {
  return vi.mocked(fullPageNavigation.assign).mock.calls.map(([href]) => href)
}
