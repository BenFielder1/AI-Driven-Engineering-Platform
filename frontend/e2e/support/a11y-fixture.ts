import type { BrowserContextOptions } from '@playwright/test'

/** Where a11y.setup.ts leaves the signed-in state and project ids for a11y.spec.ts (inside the git-ignored output dir). */
export const A11Y_FIXTURE = 'test-results/a11y-fixture.json'

export interface A11yFixture {
  storageState: Exclude<BrowserContextOptions['storageState'], string | undefined>
  projectId: string
  diffProjectId: string
  /** SPEC §8 0.4.0: a composed project with Netlify and Render targets and two Render Postgres databases, for Settings → Stack and Deployment. */
  stackProjectId: string
  /** SPEC 0.5.0 §7: an inferring import in Analysis whose draft profile has a blank (Needs your input). */
  analysisInputProjectId: string
  /** SPEC 0.5.0 §7: an inferring import whose profile is approved (Express, Prisma, backend and database on Railway): Deployment setup's group window. */
  analysisApprovedProjectId: string
  /** FR-644: a new project with the Stack Advisor's recommendation as a draft (Vercel connected, Supabase not). */
  recommendProjectId: string
  /** FR-564, FR-574 (1.0.0 M116): an engine project on the official coach pack, for axe on the engine pages. */
  engineProjectId: string
  /** Its first run (started with a session log), for axe on an engine run page. */
  engineRunId: string
}
