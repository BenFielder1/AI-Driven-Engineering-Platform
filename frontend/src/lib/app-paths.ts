/**
 * 0.6.0 FR-210, FR-211: the marketing routes (route group `(marketing)`); `/` is the marketing Home for visitors.
 * 1.0.0 FR-543, FR-546, §7.1: the five product pages, `/pricing` and `/demo` are added; `/self-host` is gone (FR-545,
 * a 308 to `/` in server.ts).
 */
export const marketingPaths = [
  '/',
  '/product',
  '/product/engine',
  '/product/packs',
  '/product/marketplace',
  '/product/developers',
  '/product/build',
  '/how-it-works',
  '/integrations',
  '/security',
  '/faq',
  '/changelog',
  '/pricing',
  '/demo',
] as const

/** Routes a visitor can open signed out: the marketing site and the auth pages. Everything else is an app route. */
export const publicPaths = [...marketingPaths, '/login', '/register'] as const

/**
 * Every 0.2.0 route pattern (0.2.0 SPEC §7.2 + the 0.2.0 TanStack route tree), in TanStack `$param` form as used by `Link to`
 * and nav-config. FR-95: each must have a matching `src/app` page (src/test/route-parity.test.ts).
 */
export const appPaths = [
  ...publicPaths,
  // 0.6.0 FR-207: Home, the signed-in landing page.
  '/home',
  '/build',
  '/build/new',
  '/build/$projectId',
  '/build/$projectId/activity',
  // 0.5.0 FR-182: the Analysis page.
  '/build/$projectId/analysis',
  '/build/$projectId/artifacts',
  '/build/$projectId/artifacts/$type',
  '/build/$projectId/deployments',
  '/build/$projectId/execution',
  '/build/$projectId/migrations',
  '/build/$projectId/planning',
  '/build/$projectId/refinement',
  '/build/$projectId/release',
  '/build/$projectId/review',
  '/build/$projectId/runs',
  '/build/$projectId/settings',
  '/build/$projectId/settings/$section',
  '/build/$projectId/specification',
  // 1.0.0 FR-445: engine projects (`/engine`), creating one (FR-441), and an engine project's pages (FR-446) and
  // settings (FR-442). FR-447: the SDLC Pipeline tab and its replay are gone.
  '/engine',
  '/engine/new',
  '/engine/$id',
  '/engine/$id/runs',
  '/engine/$id/runs/$runId',
  '/engine/$id/runs/$runId/replay',
  '/engine/$id/artifacts',
  '/engine/$id/triggers',
  // FR-451: an official pack's read-only page.
  '/engine/$id/pack',
  // FR-453, FR-454, FR-458, FR-459: a user pack's builder pages (artefact templates under `templates`, because
  // `artifacts` is Project artifacts).
  '/engine/$id/agents',
  '/engine/$id/agents/$key',
  '/engine/$id/templates',
  '/engine/$id/templates/$key',
  // FR-455: HTTP tools (and the pack's secrets).
  '/engine/$id/tools',
  '/engine/$id/tools/$key',
  // FR-513: rules (checks; computations and data sources later).
  '/engine/$id/rules',
  '/engine/$id/rules/$key',
  '/engine/$id/flows',
  '/engine/$id/flows/$key',
  '/engine/$id/pipelines',
  '/engine/$id/pipelines/$key',
  '/engine/$id/settings',
  // 1.0.0 FR-479–FR-482: a user pack's Publish page.
  '/engine/$id/publish',
  // 1.0.0 FR-485: the marketplace and a listing's page.
  '/marketplace',
  '/marketplace/$slug',
  // 1.0.0 FR-483, D-1.0.0-61: the email verification link (`#token=…`), signed in or not.
  '/verify-email',
  '/engine/$id/settings/$section',
  // 1.0.0 FR-476: developer apps, registering one, and an app's page.
  '/apps',
  '/apps/new',
  '/apps/$appId',
  // 1.0.0 FR-486, FR-487, FR-523: an app's workflow access and its secret values.
  '/apps/$appId/access',
  // 1.0.0 FR-497: an app's settings (its LLM binding).
  '/apps/$appId/settings',
  // 1.0.0 FR-500: an app's runs (with its workspaces) and one of its runs.
  '/apps/$appId/runs',
  '/apps/$appId/runs/$runId',
  // 1.0.0 FR-498: an app's webhooks and their deliveries.
  '/apps/$appId/webhooks',
  // 1.1.0 FR-586: the old account addresses redirect to /settings, keeping their query.
  '/account',
  '/account/connections',
  '/connections',
  // 1.1.0 FR-586: the Settings area (`/settings` goes to Profile).
  '/settings',
  '/settings/profile',
  '/settings/security',
  '/settings/appearance',
  '/settings/notifications',
  '/settings/connections',
  '/settings/tokens',
  '/notifications',
  // 0.7.0 FR-307: the Gate inbox.
  '/gates',
  '/approvals/$token',
  '/admin',
  '/admin/dead-letters',
  '/admin/events',
  '/admin/integrations',
  '/admin/runs',
  '/admin/users',
] as const

/** A route pattern the app serves, e.g. `/build/$projectId/review`. */
export type AppPath = (typeof appPaths)[number]

/** `/build/$projectId` → `/build/[projectId]` (the src/app folder form). */
export function toAppRouterPattern(path: string): string {
  return path.replace(/\$([A-Za-z0-9_]+)/g, '[$1]')
}
