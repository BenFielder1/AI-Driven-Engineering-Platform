import '@testing-library/jest-dom/vitest'
import { cleanup, configure } from '@testing-library/react'
import type { ReactNode } from 'react'
import { afterAll, afterEach, beforeAll, beforeEach, vi } from 'vitest'

import { fullPageNavigation } from '../lib/navigation'
import { resetAdminDb } from '../mocks/handlers/admin'
import { resetAccessDb } from '../mocks/handlers/app-access'
import { resetAppsDb } from '../mocks/handlers/apps'
import { resetAuthDb } from '../mocks/handlers/auth'
import { resetBitbucketDb } from '../mocks/handlers/bitbucket'
import { resetConnectionsDb } from '../mocks/handlers/connections'
import { resetDeploymentDb } from '../mocks/handlers/deployments'
import { resetPlatformDb } from '../mocks/handlers/platform-connections'
import { resetGitHubDb } from '../mocks/handlers/github'
import { resetGitLabDb } from '../mocks/handlers/gitlab'
import { resetLlmDb } from '../mocks/handlers/llm'
import { resetMarketDb } from '../mocks/handlers/marketplace'
import { resetNotificationsDb } from '../mocks/handlers/notifications'
import { resetNotificationSettingsDb } from '../mocks/handlers/notification-settings'
import { resetPipelineGraphs } from '../mocks/handlers/pipeline-graph'
import { resetPipelinesDb } from '../mocks/handlers/pipeline-store'
import { resetProjectsDb } from '../mocks/handlers/projects'
import { resetStackDb } from '../mocks/handlers/stack'
import { resetTrackersDb } from '../mocks/handlers/trackers'
import { resetUserPacksDb } from '../mocks/handlers/user-pack-store'
import { server } from '../mocks/server'
import { router } from './memory-router'

// Next.js routing runs on an in-memory router in tests (src/test/memory-router.ts): `next/navigation` hooks and
// `next/link` read and drive it. `renderRoute` (src/test/render.tsx) renders the src/app tree for its URL.
vi.mock('next/navigation', async () => (await import('./next-mocks')).navigationMock)
vi.mock('next/link', async () => ({ default: (await import('./next-mocks')).LinkMock }))
// The `(app)` and `(public)` layouts wrap themselves in the app's client providers (src/app/providers.tsx). Tests render
// those layouts under their own providers instead (a fresh retry-free QueryClient, a fake live hub: src/test/render.tsx),
// so the layouts' Providers passes its children through.
vi.mock('../app/providers', () => ({ Providers: ({ children }: { children: ReactNode }) => children }))

// findBy*/waitFor default to 1 s, too short for whole-app renders (MSW round trips, route loaders) when the whole
// suite runs in parallel on a busy machine (NFR-TEST: no flaky tests).
configure({ asyncUtilTimeout: 5000 })

// jsdom lacks APIs that radix-ui (menus, dialogs), cmdk and recharts call: minimal no-op stand-ins.
class ResizeObserverStub {
  observe() {
    // no layout in jsdom
  }
  unobserve() {
    // no layout in jsdom
  }
  disconnect() {
    // no layout in jsdom
  }
}
// Partial: jsdom declares some of these as properties without implementing them, so check the value.
const win = globalThis as Partial<typeof globalThis>
const proto = Element.prototype as Partial<Element>
if (typeof win.ResizeObserver !== 'function') {
  globalThis.ResizeObserver = ResizeObserverStub
}
if (typeof proto.scrollIntoView !== 'function') {
  Element.prototype.scrollIntoView = () => undefined
}
// No media queries match: below xl, and no OS dark preference, so System is light (FR-204). Tests that need a match stub it.
if (typeof win.matchMedia !== 'function') {
  globalThis.matchMedia = (query: string): MediaQueryList => ({
    matches: false,
    media: query,
    onchange: null,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
    // MediaQueryList still declares the deprecated listener methods, so the stub must define them.
    // eslint-disable-next-line @typescript-eslint/no-deprecated
    addListener: () => undefined,
    // eslint-disable-next-line @typescript-eslint/no-deprecated
    removeListener: () => undefined,
    dispatchEvent: () => false,
  })
}
if (typeof proto.hasPointerCapture !== 'function') {
  Element.prototype.hasPointerCapture = () => false
  Element.prototype.releasePointerCapture = () => undefined
}

beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
})
// FR-536, FR-538: jsdom can't leave the page. Full-page navigations (the sign-in start, the auth host's end-session URL) are
// recorded instead: tests assert on `fullPageNavigation.assign`. `restoreMocks` restores spies before each test, so the
// stub is set again then; the beforeAll one covers test files' own beforeAll renders.
function stubFullPageNavigation() {
  vi.spyOn(fullPageNavigation, 'assign').mockImplementation(() => undefined)
}
beforeAll(stubFullPageNavigation)
beforeEach(stubFullPageNavigation)
afterEach(() => {
  cleanup()
  server.resetHandlers()
  resetAuthDb()
  resetProjectsDb()
  resetNotificationsDb()
  resetNotificationSettingsDb()
  resetPipelinesDb()
  resetUserPacksDb()
  resetPipelineGraphs()
  resetAdminDb()
  resetAppsDb()
  resetAccessDb()
  resetMarketDb()
  resetConnectionsDb()
  resetLlmDb()
  resetDeploymentDb()
  resetPlatformDb()
  resetGitHubDb()
  resetGitLabDb()
  resetBitbucketDb()
  resetStackDb()
  resetTrackersDb()
  localStorage.clear()
  sessionStorage.clear()
  router.reset('/')
})
afterAll(() => {
  server.close()
})
