/** 0.6.0 FR-210, FR-211: the marketing routes (route group `(marketing)`); `/` is the marketing Home for visitors. */
export const marketingPaths = [
  '/',
  '/product',
  '/how-it-works',
  '/integrations',
  '/self-host',
  '/security',
  '/faq',
  '/changelog',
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
  '/projects',
  '/projects/new',
  '/projects/$projectId',
  '/projects/$projectId/activity',
  // 0.5.0 FR-182: the Analysis page.
  '/projects/$projectId/analysis',
  '/projects/$projectId/artifacts',
  '/projects/$projectId/artifacts/$type',
  '/projects/$projectId/deployments',
  '/projects/$projectId/execution',
  '/projects/$projectId/migrations',
  '/projects/$projectId/planning',
  '/projects/$projectId/refinement',
  '/projects/$projectId/release',
  '/projects/$projectId/review',
  '/projects/$projectId/runs',
  '/projects/$projectId/settings',
  '/projects/$projectId/settings/$section',
  '/projects/$projectId/specification',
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
  '/account',
  '/account/connections',
  '/connections',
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

/** A route pattern the app serves, e.g. `/projects/$projectId/review`. */
export type AppPath = (typeof appPaths)[number]

/** `/projects/$projectId` → `/projects/[projectId]` (the src/app folder form). */
export function toAppRouterPattern(path: string): string {
  return path.replace(/\$([A-Za-z0-9_]+)/g, '[$1]')
}
