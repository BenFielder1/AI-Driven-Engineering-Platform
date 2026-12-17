/**
 * FR-53 / FR-54 (SPEC §7.1): the single source of truth for the sidebar, the mobile drawer, the ⌘K command palette and
 * the header breadcrumbs. Pure data and functions (no React), so the rules are unit-tested in nav-config.test.ts.
 */
import {
  Activity,
  Bell,
  Bot,
  Boxes,
  ClipboardCheck,
  CloudUpload,
  Compass,
  DatabaseZap,
  FileStack,
  FileText,
  Package,
  FolderGit2,
  FolderKanban,
  Gauge,
  History,
  House,
  Inbox,
  KeyRound,
  LayoutDashboard,
  ListChecks,
  ListTree,
  Monitor,
  Moon,
  Plug,
  Plus,
  Rocket,
  ScanSearch,
  ScrollText,
  Settings,
  ShieldAlert,
  SquareArrowOutUpRight,
  Store,
  Sun,
  User,
  Users,
  ShieldCheck,
  Workflow,
  Wrench,
  type LucideIcon,
} from 'lucide-react'

import type { Schemas } from '../../api/client'
import type { AppPath } from '../../lib/app-paths'
import { DOCS_URL } from '../../lib/site'
import type { ThemePreference } from '../../lib/theme'
import { artifactTypeLabels, phaseLabels, phases, type StagePhase } from '../projects/labels'
import { parseSettingsTab, settingsTabLabels } from '../projects/settings/settings-tabs'

/** Every navigable route path, e.g. `/build/$projectId/review` (src/lib/app-paths.ts). */
export type { AppPath }
export type Phase = Schemas['Phase']

/** Who is looking: decides which items show. */
export interface NavViewer {
  isAdmin: boolean
}

export interface NavItem {
  key: string
  label: string
  /** Route path; `$projectId` is filled from the current project. */
  to: AppPath
  icon: LucideIcon
  /** Active only on this exact path (Overview, Admin overview), not on sub-pages. */
  exact?: boolean
  /** Extra search terms for the command palette. */
  keywords?: readonly string[]
  /** A live count next to the label: unread notifications, or the gates waiting for the viewer (FR-566). */
  badge?: 'unread' | 'gates'
  /** Lifecycle items: the stage they show (FR-54). */
  stage?: Phase
}

export interface NavSection {
  key: 'workspace' | 'settings' | 'admin' | 'lifecycle' | 'project' | 'engine-project' | 'pack-builder'
  /** Section label (the FR-555 `.label` style); the palette uses it as the group name. */
  label: string
  items: readonly NavItem[]
}

// ---- Workspace mode --------------------------------------------------------------------------------------------

const WORKSPACE: NavSection = {
  key: 'workspace',
  label: 'Workspace',
  items: [
    // FR-206, FR-207: Home is the signed-in landing page (the onboarding checklist, recent projects, unread notifications).
    { key: 'home', label: 'Home', to: '/home', icon: House, exact: true, keywords: ['dashboard', 'start', 'setup', 'checklist'] },
    // 1.0.0 FR-445: engine projects run a pack. FR-529 (D-1.0.0-78): Engine projects come first, then Build projects.
    { key: 'engine-projects', label: 'Engine projects', to: '/engine', icon: Boxes, keywords: ['engine', 'pack', 'pipelines', 'runs', 'coach'] },
    // FR-527, FR-528: SDLC projects are Build projects, at /build.
    { key: 'projects', label: 'Build projects', to: '/build', icon: FolderKanban, keywords: ['list', 'sdlc', 'software', 'projects'] },
    // 1.0.0 FR-485: the marketplace of published workflows.
    { key: 'marketplace', label: 'Marketplace', to: '/marketplace', icon: Store, keywords: ['workflows', 'packs', 'browse', 'publish', 'listing'] },
    // 1.0.0 FR-476: developer apps (OAuth clients for the consumer API).
    { key: 'apps', label: 'Apps', to: '/apps', icon: KeyRound, keywords: ['developer', 'oauth', 'client', 'credentials', 'api', 'secret'] },
    { key: 'notifications', label: 'Notifications', to: '/notifications', icon: Bell, badge: 'unread', keywords: ['inbox', 'unread'] },
    // 0.7.0 FR-307: the Gate inbox, pending gates across the projects the user can see.
    { key: 'gates', label: 'Gates', to: '/gates', icon: ShieldCheck, badge: 'gates', keywords: ['approvals', 'approve', 'reject', 'pending', 'inbox', 'review'] },
  ],
}

/** FR-584: the account pages (API tokens are a section of Account), at their 1.0.0 addresses until /settings (FR-586). */
const SETTINGS: NavSection = {
  key: 'settings',
  label: 'Settings',
  items: [
    { key: 'account', label: 'Account', to: '/account', icon: User, keywords: ['profile', 'api tokens', 'github', 'settings'] },
    { key: 'connections', label: 'Connections', to: '/connections', icon: Plug, keywords: ['llm', 'github', 'vercel', 'keys', 'providers', 'integrations'] },
  ],
}

const ADMIN: NavSection = {
  key: 'admin',
  label: 'Admin',
  items: [
    { key: 'admin-overview', label: 'Overview', to: '/admin', icon: Gauge, exact: true, keywords: ['admin'] },
    { key: 'admin-users', label: 'Users', to: '/admin/users', icon: Users, keywords: ['admin', 'roles'] },
    { key: 'admin-events', label: 'Events', to: '/admin/events', icon: ScrollText, keywords: ['admin', 'audit', 'log'] },
    { key: 'admin-runs', label: 'Agent runs', to: '/admin/runs', icon: Bot, keywords: ['admin', 'tokens', 'cost'] },
    { key: 'admin-dead-letters', label: 'Dead letters', to: '/admin/dead-letters', icon: Inbox, keywords: ['admin', 'jobs', 'retry'] },
    { key: 'admin-integrations', label: 'Integrations', to: '/admin/integrations', icon: Workflow, keywords: ['admin', 'github app', 'stack catalog'] },
  ],
}

/** The admin pages in nav order (the admin layout's section nav and the admin overview use these too). */
export const adminNavItems: readonly NavItem[] = ADMIN.items

/** Sidebar / drawer sections outside a project: Workspace, Settings (FR-584), and Admin only for admins (FR-3). */
export function workspaceSections(viewer: NavViewer): NavSection[] {
  return viewer.isAdmin ? [WORKSPACE, SETTINGS, ADMIN] : [WORKSPACE, SETTINGS]
}

// ---- Project mode (FR-54) ----------------------------------------------------------------------------------------

/** Each lifecycle stage's page (FR-54, FR-55); Analysis (FR-182) has one too. */
export const stageRoute: Record<Phase, AppPath> = {
  analysis: '/build/$projectId/analysis',
  refinement: '/build/$projectId/refinement',
  specification: '/build/$projectId/specification',
  planning: '/build/$projectId/planning',
  execution: '/build/$projectId/execution',
  review: '/build/$projectId/review',
  release: '/build/$projectId/release',
}

const stageIcon: Record<StagePhase, LucideIcon> = {
  refinement: Compass,
  specification: FileText,
  planning: ListTree,
  execution: ListChecks,
  review: ClipboardCheck,
  release: Rocket,
}

const LIFECYCLE: NavSection = {
  key: 'lifecycle',
  label: 'Lifecycle',
  items: phases.map((stage) => ({
    key: `stage-${stage}`,
    label: phaseLabels[stage],
    to: stageRoute[stage],
    icon: stageIcon[stage],
    stage,
    keywords: ['stage', 'phase'],
  })),
}

/**
 * FR-182: the Analysis page, first in Lifecycle, for a version with existing code (its codebase summary and, when the
 * version infers its stack, the stack profile).
 */
const ANALYSIS_ITEM: NavItem = {
  key: 'stage-analysis',
  label: phaseLabels.analysis,
  to: stageRoute.analysis,
  icon: ScanSearch,
  stage: 'analysis',
  keywords: ['stack', 'codebase', 'summary', 'infer', 'profile'],
}

/** FR-91: the Deployments page, shown between Activity and Settings only when the project has a deployment target. */
const DEPLOYMENTS_ITEM: NavItem = {
  key: 'deployments',
  label: 'Deployments',
  to: '/build/$projectId/deployments',
  icon: CloudUpload,
  keywords: ['vercel', 'preview', 'production', 'promote', 'redeploy'],
}

/**
 * FR-153, SPEC §7: the Migrations page (Supabase BaaS migration runs), shown after Deployments only when the project has
 * a Supabase BaaS database (see `hasSupabaseBaasDatabase`).
 */
const MIGRATIONS_ITEM: NavItem = {
  key: 'migrations',
  label: 'Migrations',
  to: '/build/$projectId/migrations',
  icon: DatabaseZap,
  keywords: ['database', 'supabase', 'schema', 'sql'],
}

const PROJECT: NavSection = {
  key: 'project',
  label: 'Build project',
  items: [
    { key: 'overview', label: 'Overview', to: '/build/$projectId', icon: LayoutDashboard, exact: true },
    { key: 'artifacts', label: 'Artifacts', to: '/build/$projectId/artifacts', icon: FileStack, keywords: ['spec', 'plan', 'versions'] },
    { key: 'runs', label: 'Agent runs', to: '/build/$projectId/runs', icon: Bot, keywords: ['tokens', 'llm'] },
    { key: 'activity', label: 'Activity', to: '/build/$projectId/activity', icon: Activity, keywords: ['events', 'history', 'audit'] },
    { key: 'settings', label: 'Settings', to: '/build/$projectId/settings', icon: Settings, keywords: ['members', 'git', 'llm'] },
  ],
}

/** What decides the optional project items (FR-54): `deploymentsEnabled` is `ProjectDto.deploymentsEnabled` (FR-88). */
export interface ProjectNavOptions {
  deploymentsEnabled?: boolean
  /** FR-153: the project has a Supabase BaaS database (`hasSupabaseBaasDatabase`), so Migrations shows. */
  migrationsEnabled?: boolean
  /** FR-182: the current version has existing code, so Analysis shows first in Lifecycle. */
  analysisEnabled?: boolean
}

/**
 * FR-153 nav rule: the stack's data pack is `data-supabase` (BaaS; `ProjectDto.stackPacks`) and Settings → Deployment
 * has a Supabase database card that is set up (any status but `not_configured`) in some environment.
 */
export function hasSupabaseBaasDatabase(
  stackPacks: readonly string[] | undefined,
  databases: readonly { provider: string; status: string }[] | undefined,
): boolean {
  return (
    (stackPacks?.includes('data-supabase') ?? false) &&
    (databases?.some((d) => d.provider === 'supabase' && d.status !== 'not_configured') ?? false)
  )
}

/**
 * Sidebar / drawer sections inside a project (FR-54): Lifecycle (one item per stage), then Project. Deployments
 * (FR-91) shows only when the project has a deployment target.
 */
export function projectSections(options: ProjectNavOptions = {}): NavSection[] {
  const lifecycle = options.analysisEnabled ? { ...LIFECYCLE, items: [ANALYSIS_ITEM, ...LIFECYCLE.items] } : LIFECYCLE
  const optional = [...(options.deploymentsEnabled ? [DEPLOYMENTS_ITEM] : []), ...(options.migrationsEnabled ? [MIGRATIONS_ITEM] : [])]
  if (optional.length === 0) {
    return [lifecycle, PROJECT]
  }
  const items = [...PROJECT.items]
  items.splice(items.length - 1, 0, ...optional)
  return [lifecycle, { ...PROJECT, items }]
}

// ---- Engine project mode (1.0.0 FR-445, FR-446) -------------------------------------------------------------------

/**
 * Inside `/engine/:id`: the engine project's pages. An official-pack project has no builder pages (FR-451: no Agents,
 * Tools, Flows or Pipelines items); Runs holds the run graph, stages, timeline, artifacts and Project artifacts (FR-446).
 */
const ENGINE_PROJECT: NavSection = {
  key: 'engine-project',
  label: 'Engine project',
  items: [
    { key: 'engine-overview', label: 'Overview', to: '/engine/$id', icon: LayoutDashboard, exact: true, keywords: ['pack', 'gates'] },
    { key: 'engine-runs', label: 'Runs', to: '/engine/$id/runs', icon: History, keywords: ['run', 'stages', 'timeline', 'replay', 'prompts', 'graph'] },
    { key: 'engine-artifacts', label: 'Project artifacts', to: '/engine/$id/artifacts', icon: FileStack, keywords: ['artifacts', 'source of truth', 'versions'] },
    { key: 'engine-triggers', label: 'Triggers', to: '/engine/$id/triggers', icon: Workflow, keywords: ['schedules', 'webhooks', 'cron'] },
    { key: 'engine-settings', label: 'Settings', to: '/engine/$id/settings', icon: Settings, keywords: ['members', 'llm', 'notifications', 'delete'] },
  ],
}

/** FR-451: an official pack's read-only page (its graph, schemas and gates), before Settings. */
const ENGINE_PACK_ITEM: NavItem = { key: 'engine-pack', label: 'Pack', to: '/engine/$id/pack', icon: Package, keywords: ['official', 'graph', 'schemas', 'gates'] }

/** FR-453, FR-454, FR-455, FR-458, FR-459, FR-513: a user pack's builder pages, in their own section after the engine project's. */
const PACK_BUILDER: NavSection = {
  key: 'pack-builder',
  label: 'Pack builder',
  items: [
    { key: 'pack-agents', label: 'Agents', to: '/engine/$id/agents', icon: Bot, keywords: ['prompt', 'model', 'builder'] },
    { key: 'pack-templates', label: 'Artefact templates', to: '/engine/$id/templates', icon: FileText, keywords: ['artifacts', 'schema', 'json', 'markdown'] },
    { key: 'pack-tools', label: 'Tools', to: '/engine/$id/tools', icon: Wrench, keywords: ['http', 'api', 'secrets', 'tier', 'test call'] },
    { key: 'pack-rules', label: 'Rules', to: '/engine/$id/rules', icon: ListChecks, keywords: ['checks', 'formulas', 'validation', 'examples', 'tester'] },
    { key: 'pack-flows', label: 'Flows', to: '/engine/$id/flows', icon: Users, keywords: ['conversation', 'debate', 'ensemble', 'map', 'variants'] },
    { key: 'pack-pipelines', label: 'Pipelines', to: '/engine/$id/pipelines', icon: ListTree, keywords: ['yaml', 'definition', 'stages'] },
    // FR-479–FR-482: versions, the listing and the invite list.
    { key: 'pack-publish', label: 'Publish', to: '/engine/$id/publish', icon: Rocket, keywords: ['version', 'listing', 'marketplace', 'invite', 'withdraw'] },
  ],
}

/** What decides the optional engine project items. */
export interface EngineProjectNavOptions {
  /** FR-451: the project runs an official pack, so its Pack page shows (before Settings). */
  officialPack?: boolean
  /** FR-452: the project owns a user pack, so the Pack builder section shows. */
  userPack?: boolean
  /** SPEC §2: Triggers is for Owners (and Admins); `false` hides it. Shown when omitted (breadcrumbs, route lookup). */
  triggers?: boolean
}

/**
 * Sidebar / drawer sections inside an engine project (FR-445, FR-446): Overview, Runs, Project artifacts, Triggers
 * (Owner), Pack (official pack) and Settings, then for a user pack the Pack builder (FR-453–FR-459). This is the engine
 * project's only page nav, as Project is an SDLC project's.
 */
export function engineProjectSections(options: EngineProjectNavOptions = {}): NavSection[] {
  const items = ENGINE_PROJECT.items.filter((item) => item.key !== 'engine-triggers' || options.triggers !== false)
  if (options.officialPack) {
    items.splice(items.length - 1, 0, ENGINE_PACK_ITEM)
  }
  return options.userPack ? [{ ...ENGINE_PROJECT, items }, PACK_BUILDER] : [{ ...ENGINE_PROJECT, items }]
}

/** Routes that aren't sidebar items but are in the palette and breadcrumbs. */
const EXTRA_ITEMS: readonly NavItem[] = [
  { key: 'new-engine-project', label: 'New engine project', to: '/engine/new', icon: Plus, keywords: ['create', 'engine', 'pack'] },
  { key: 'new-project', label: 'New build project', to: '/build/new', icon: Plus, keywords: ['create', 'start', 'sdlc'] },
  { key: 'new-app', label: 'New app', to: '/apps/new', icon: Plus, keywords: ['create', 'register', 'oauth', 'developer'] },
]

const APPROVAL_ITEM: NavItem = { key: 'approval', label: 'Approval', to: '/approvals/$token', icon: ShieldAlert }

// ---- Paths ---------------------------------------------------------------------------------------------------

export interface PathParams {
  projectId?: string
  /** The engine project id for `/engine/$id/...` items. */
  engineProjectId?: string
}

/** The concrete href of an item, e.g. `/build/42/review` or `/engine/7/runs`. */
export function hrefFor(item: Pick<NavItem, 'to'>, params: PathParams = {}): string {
  return item.to.replace('$projectId', params.projectId ?? '$projectId').replace('$id', params.engineProjectId ?? '$id')
}

/** True when `pathname` is `href` or below it (or exactly `href` for exact items). Trailing slashes are ignored. */
export function matchesHref(pathname: string, href: string, exact = false): boolean {
  const path = pathname.length > 1 ? pathname.replace(/\/+$/, '') : pathname
  if (exact) {
    return path === href
  }
  return path === href || path.startsWith(`${href}/`)
}

/** The project id in a `/build/:id/...` pathname (not `/build/new`). */
export function projectIdFromPath(pathname: string): string | undefined {
  const match = /^\/build\/([^/]+)/.exec(pathname)
  const id = match?.[1]
  return id && id !== 'new' ? decodeURIComponent(id) : undefined
}

/** FR-445: the engine project id in a `/engine/:id/...` pathname (not `/engine/new`). */
export function engineProjectIdFromPath(pathname: string): string | undefined {
  const match = /^\/engine\/([^/]+)/.exec(pathname)
  const id = match?.[1]
  return id && id !== 'new' ? decodeURIComponent(id) : undefined
}

export interface FoundItem {
  item: NavItem
  section: NavSection | null
}

/** The most specific nav item for a pathname (longest matching href), or undefined. */
export function findNavItem(pathname: string, viewer: NavViewer): FoundItem | undefined {
  const projectId = projectIdFromPath(pathname)
  const engineProjectId = engineProjectIdFromPath(pathname)
  const candidates: FoundItem[] = projectId
    ? projectSections({ deploymentsEnabled: true, migrationsEnabled: true, analysisEnabled: true }).flatMap((section) => section.items.map((item) => ({ item, section })))
    : engineProjectId
      ? engineProjectSections({ officialPack: true, userPack: true }).flatMap((section) => section.items.map((item) => ({ item, section })))
      : [
        ...workspaceSections(viewer).flatMap((section) => section.items.map((item) => ({ item, section }))),
        ...EXTRA_ITEMS.map((item) => ({ item, section: null })),
      ]
  let best: (FoundItem & { length: number }) | undefined
  for (const candidate of candidates) {
    const href = hrefFor(candidate.item, { projectId, engineProjectId })
    if (matchesHref(pathname, href, candidate.item.exact) && (!best || href.length > best.length)) {
      best = { ...candidate, length: href.length }
    }
  }
  if (!best && matchesHref(pathname, '/approvals')) {
    return { item: APPROVAL_ITEM, section: null }
  }
  return best ? { item: best.item, section: best.section } : undefined
}

// ---- Breadcrumbs -----------------------------------------------------------------------------------------------

export interface Crumb {
  label: string
  /** Absent on the last crumb (the current page). */
  href?: string
}

/** Breadcrumbs for a pathname (FR-53: "the header shows breadcrumbs matching the route"). */
export function crumbsFor(pathname: string, viewer: NavViewer, context: { projectName?: string } = {}): Crumb[] {
  const crumbs: Crumb[] = []
  const projectId = projectIdFromPath(pathname)
  const engineProjectId = engineProjectIdFromPath(pathname)
  const found = findNavItem(pathname, viewer)

  if (projectId) {
    const projectHref = `/build/${encodeURIComponent(projectId)}`
    crumbs.push({ label: 'Build projects', href: '/build' }, { label: context.projectName ?? 'Build project', href: projectHref })
    if (found && found.item.key !== 'overview') {
      const href = hrefFor(found.item, { projectId })
      crumbs.push({ label: found.item.label, href })
      const rest = pathname.slice(href.length).split('/').filter(Boolean)
      if (rest.length > 0) {
        const type = rest[0] as keyof typeof artifactTypeLabels
        const section = found.item.key === 'settings' ? parseSettingsTab(rest[0]) : undefined
        crumbs.push({
          label: section
            ? settingsTabLabels[section]
            : found.item.key === 'artifacts' && type in artifactTypeLabels
              ? artifactTypeLabels[type]
              : 'Details',
        })
      }
    }
  } else if (engineProjectId) {
    // FR-445: Engine projects › project › section (› settings section, run, replay).
    const projectHref = `/engine/${encodeURIComponent(engineProjectId)}`
    crumbs.push({ label: 'Engine projects', href: '/engine' }, { label: context.projectName ?? 'Engine project', href: projectHref })
    if (found && found.item.key !== 'engine-overview') {
      const href = hrefFor(found.item, { engineProjectId })
      crumbs.push({ label: found.item.label, href })
      const rest = pathname.slice(href.length).split('/').filter(Boolean)
      if (rest.length > 0) {
        const section = found.item.key === 'engine-settings' ? parseSettingsTab(rest[0]) : undefined
        if (found.section?.key === 'pack-builder') {
          // A builder component's editor: its key.
          crumbs.push({ label: decodeURIComponent(rest[0] ?? '') })
        } else {
          crumbs.push(section ? { label: settingsTabLabels[section] } : { label: 'Run', href: `${href}/${rest[0] ?? ''}` })
        }
        if (found.item.key === 'engine-runs' && rest[1] === 'replay') {
          crumbs.push({ label: 'Replay' })
        }
      }
    }
  } else if (found?.section?.key === 'admin') {
    crumbs.push({ label: 'Admin', href: '/admin' })
    if (found.item.key !== 'admin-overview') {
      crumbs.push({ label: found.item.label })
    }
  } else if (found?.item.key === 'new-project') {
    crumbs.push({ label: 'Build projects', href: '/build' }, { label: found.item.label })
  } else if (found?.item.key === 'new-engine-project') {
    crumbs.push({ label: 'Engine projects', href: '/engine' }, { label: found.item.label })
  } else if (found?.item.key === 'new-app') {
    crumbs.push({ label: 'Apps', href: '/apps' }, { label: found.item.label })
  } else if (found?.item.key === 'marketplace' && /^\/marketplace\/[^/]+/.test(pathname)) {
    // FR-485: Marketplace › Workflow.
    crumbs.push({ label: 'Marketplace', href: '/marketplace' }, { label: 'Workflow' })
  } else if (found?.item.key === 'apps' && /^\/apps\/[^/]+\/runs\/[^/]+$/.test(pathname)) {
    // FR-500: Apps › App › Runs › Run.
    const runs = pathname.replace(/\/[^/]+$/, '')
    crumbs.push({ label: 'Apps', href: '/apps' }, { label: 'App', href: runs.replace(/\/runs$/, '') }, { label: 'Runs', href: runs }, { label: 'Run' })
  } else if (found?.item.key === 'apps' && /^\/apps\/[^/]+\/runs$/.test(pathname)) {
    // FR-500: Apps › App › Runs.
    crumbs.push({ label: 'Apps', href: '/apps' }, { label: 'App', href: pathname.replace(/\/runs$/, '') }, { label: 'Runs' })
  } else if (found?.item.key === 'apps' && /^\/apps\/[^/]+\/(access|settings|webhooks)$/.test(pathname)) {
    // FR-486, FR-523: Apps › App › Access; FR-497: Apps › App › Settings; FR-498: Apps › App › Webhooks.
    const page = pathname.endsWith('/settings') ? 'Settings' : pathname.endsWith('/webhooks') ? 'Webhooks' : 'Access'
    crumbs.push({ label: 'Apps', href: '/apps' }, { label: 'App', href: pathname.replace(/\/(access|settings|webhooks)$/, '') }, { label: page })
  } else if (found?.item.key === 'apps' && /^\/apps\/[^/]+/.test(pathname)) {
    // FR-476: Apps › App.
    crumbs.push({ label: 'Apps', href: '/apps' }, { label: 'App' })
  } else if (found) {
    crumbs.push({ label: found.item.label })
  }

  // The last crumb is the current page: no link.
  const last = crumbs.at(-1)
  if (last) {
    crumbs[crumbs.length - 1] = { label: last.label }
  }
  return crumbs
}

// ---- Command palette -------------------------------------------------------------------------------------------

export interface PaletteEntry {
  key: string
  label: string
  group: string
  href: string
  icon: LucideIcon
  keywords: readonly string[]
}

/** Pages the palette reaches through an action instead (FR-209: Go to Home; FR-529: New engine project, New build project). */
const PAGES_WITH_ACTIONS = new Set(['home', 'new-engine-project', 'new-project'])

/**
 * Every page the viewer can go to from ⌘K: the current project's pages first (in project mode), then the workspace.
 * Home, New engine project and New build project are actions (`paletteActions`, FR-209, FR-529), so they aren't listed twice.
 */
export function paletteEntries(
  viewer: NavViewer,
  project?: { id: string; name: string; deploymentsEnabled?: boolean; migrationsEnabled?: boolean; analysisEnabled?: boolean },
  engineProject?: { id: string; name: string } & EngineProjectNavOptions,
): PaletteEntry[] {
  const entries: PaletteEntry[] = []
  const add = (item: NavItem, group: string, params: PathParams = {}) => {
    entries.push({
      key: `${group}:${item.key}`,
      label: item.label,
      group,
      href: hrefFor(item, params),
      icon: item.icon,
      keywords: item.keywords ?? [],
    })
  }
  if (project) {
    for (const section of projectSections({
      deploymentsEnabled: project.deploymentsEnabled,
      migrationsEnabled: project.migrationsEnabled,
      analysisEnabled: project.analysisEnabled,
    })) {
      for (const item of section.items) {
        add(item, `${project.name} · ${section.label}`, { projectId: project.id })
      }
    }
  }
  if (engineProject) {
    for (const section of engineProjectSections({ officialPack: engineProject.officialPack, userPack: engineProject.userPack, triggers: engineProject.triggers })) {
      for (const item of section.items) {
        add(item, `${engineProject.name} · ${section.label}`, { engineProjectId: engineProject.id })
      }
    }
  }
  for (const section of workspaceSections(viewer)) {
    for (const item of section.items.filter((i) => !PAGES_WITH_ACTIONS.has(i.key))) {
      add(item, section.label)
    }
  }
  for (const item of EXTRA_ITEMS.filter((i) => !PAGES_WITH_ACTIONS.has(i.key))) {
    add(item, 'More')
  }
  return entries
}

/** What a palette action does: go to an app path, switch the theme (FR-204), or open an external page in a new tab. */
export type PaletteActionKind =
  | { type: 'navigate'; href: string }
  | { type: 'theme'; theme: ThemePreference }
  | { type: 'external'; href: string }

export interface PaletteAction {
  key: string
  label: string
  icon: LucideIcon
  keywords: readonly string[]
  run: PaletteActionKind
}

/** FR-207, FR-209: the new-project wizard with "Import an existing repository" chosen. */
export const IMPORT_REPOSITORY_HREF = '/build/new?source=import'

/** FR-209: the palette's actions, in order (FR-529: New engine project before New build project). */
export function paletteActions(): PaletteAction[] {
  return [
    { key: 'go-home', label: 'Go to Home', icon: House, keywords: ['dashboard', 'start', 'setup'], run: { type: 'navigate', href: '/home' } },
    { key: 'new-engine-project', label: 'New engine project', icon: Plus, keywords: ['create', 'engine', 'pack'], run: { type: 'navigate', href: '/engine/new' } },
    { key: 'new-project', label: 'New build project', icon: Plus, keywords: ['create', 'start', 'sdlc'], run: { type: 'navigate', href: '/build/new' } },
    {
      key: 'import-repository',
      label: 'Import repository',
      icon: FolderGit2,
      keywords: ['import', 'existing', 'github', 'gitlab', 'bitbucket', 'project'],
      run: { type: 'navigate', href: IMPORT_REPOSITORY_HREF },
    },
    { key: 'theme-light', label: 'Switch theme: Light', icon: Sun, keywords: ['theme', 'appearance'], run: { type: 'theme', theme: 'light' } },
    { key: 'theme-dark', label: 'Switch theme: Dark', icon: Moon, keywords: ['theme', 'appearance'], run: { type: 'theme', theme: 'dark' } },
    {
      key: 'theme-system',
      label: 'Switch theme: System',
      icon: Monitor,
      keywords: ['theme', 'appearance', 'os'],
      run: { type: 'theme', theme: 'system' },
    },
    {
      key: 'open-docs',
      label: 'Open docs',
      icon: SquareArrowOutUpRight,
      keywords: ['documentation', 'help', 'guide'],
      run: { type: 'external', href: DOCS_URL },
    },
  ]
}
