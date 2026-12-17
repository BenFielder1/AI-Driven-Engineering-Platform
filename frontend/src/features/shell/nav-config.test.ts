import { describe, expect, it } from 'vitest'

import { toAppRouterPattern } from '../../lib/app-paths'
import { matchAppRoute } from '../../test/app-routes'
import {
  crumbsFor,
  engineProjectIdFromPath,
  engineProjectSections,
  findNavItem,
  hrefFor,
  IMPORT_REPOSITORY_HREF,
  matchesHref,
  paletteActions,
  paletteEntries,
  projectIdFromPath,
  projectSections,
  workspaceSections,
} from './nav-config'
import { DOCS_URL } from '../../lib/site'

const admin = { isAdmin: true }
const user = { isAdmin: false }

const labels = (sections: ReturnType<typeof workspaceSections>) =>
  sections.map((s) => ({ label: s.label, items: s.items.map((i) => i.label) }))

/** True when a src/app page serves the pattern (so nav-config can't point at a route that doesn't exist). */
function hasPage(to: string): boolean {
  const pattern = toAppRouterPattern(to)
  return matchAppRoute(pattern)?.route.pattern === pattern
}

describe('FR-53: workspace navigation', () => {
  it('FR53_nav_config / FR-206 / FR-307 / FR445_nav / FR476_nav / FR485_nav / FR529_nav_order / FR584_groups: Home, Engine projects, Build projects, Marketplace, Apps, Notifications and Gates, then Settings (FR-586: Profile, Security, Appearance, Notification settings, Connections, API tokens) for everyone; Admin with its six pages for admins only', () => {
    const workspace = ['Home', 'Engine projects', 'Build projects', 'Marketplace', 'Apps', 'Notifications', 'Gates']
    const settings = { label: 'Settings', items: ['Profile', 'Security', 'Appearance', 'Notification settings', 'Connections', 'API tokens'] }
    expect(labels(workspaceSections(user))).toEqual([{ label: 'Workspace', items: workspace }, settings])
    expect(labels(workspaceSections(admin))).toEqual([
      { label: 'Workspace', items: workspace },
      settings,
      { label: 'Admin', items: ['Overview', 'Users', 'Events', 'Agent runs', 'Dead letters', 'Integrations'] },
    ])
  })

  it('FR53_nav_config: every item points at a route that exists', () => {
    const items = [...workspaceSections(admin), ...projectSections()].flatMap((s) => s.items)
    for (const item of items) {
      expect(hasPage(item.to), item.to).toBe(true)
    }
  })

  it('FR53_nav_config: matches the current page (exact items only on their own path)', () => {
    expect(matchesHref('/build/abc/review', '/build')).toBe(true)
    expect(matchesHref('/admin/users', '/admin', true)).toBe(false)
    expect(matchesHref('/admin/', '/admin', true)).toBe(true)
    expect(findNavItem('/admin/users', admin)?.item.label).toBe('Users')
    expect(findNavItem('/admin', admin)?.item.label).toBe('Overview')
    expect(findNavItem('/notifications', user)?.item.label).toBe('Notifications')
  })
})

describe('FR-54: project navigation', () => {
  it('FR54_nav_config / FR447_no_pipeline_tab: Lifecycle has the six stages in order, Project has Overview, Artifacts, Agent runs, Activity and Settings (no Pipeline)', () => {
    expect(labels(projectSections())).toEqual([
      { label: 'Lifecycle', items: ['Refinement', 'Specification', 'Planning', 'Execution', 'Review', 'Release'] },
      { label: 'Build project', items: ['Overview', 'Artifacts', 'Agent runs', 'Activity', 'Settings'] },
    ])
  })

  it('FR91_nav_deployments: Deployments shows between Activity and Settings only when the project has a deployment target', () => {
    expect(projectSections({ deploymentsEnabled: false })[1]?.items.map((i) => i.label)).not.toContain('Deployments')
    const project = projectSections({ deploymentsEnabled: true })[1]
    expect(project?.items.map((i) => i.label)).toEqual(['Overview', 'Artifacts', 'Agent runs', 'Activity', 'Deployments', 'Settings'])
    expect(hrefFor(project?.items[4] ?? { to: '/build' }, { projectId: 'p1' })).toBe('/build/p1/deployments')
    expect(paletteEntries(user, { id: 'p1', name: 'P' }).map((e) => e.label)).not.toContain('Deployments')
    expect(paletteEntries(user, { id: 'p1', name: 'P', deploymentsEnabled: true }).map((e) => e.label)).toContain('Deployments')
  })

  it('FR54_nav_config: stage items link to /build/:id/<stage>', () => {
    const lifecycle = projectSections()[0]
    expect(lifecycle?.items.map((i) => hrefFor(i, { projectId: 'p1' }))).toEqual([
      '/build/p1/refinement',
      '/build/p1/specification',
      '/build/p1/planning',
      '/build/p1/execution',
      '/build/p1/review',
      '/build/p1/release',
    ])
  })

  it('FR54_nav_config: project mode is any /build/:id path, not /build or /build/new', () => {
    expect(projectIdFromPath('/build/p1/artifacts/technical_specification')).toBe('p1')
    expect(projectIdFromPath('/build')).toBeUndefined()
    expect(projectIdFromPath('/build/new')).toBeUndefined()
  })
})

describe('FR-53: breadcrumbs come from nav-config', () => {
  it('FR53_breadcrumbs: workspace and admin pages', () => {
    expect(crumbsFor('/build', user)).toEqual([{ label: 'Build projects' }])
    expect(crumbsFor('/home', user)).toEqual([{ label: 'Home' }])
    expect(crumbsFor('/build/new', user)).toEqual([{ label: 'Build projects', href: '/build' }, { label: 'New build project' }])
    // FR-586: Settings › page.
    expect(crumbsFor('/settings/connections', user)).toEqual([{ label: 'Settings', href: '/settings/profile' }, { label: 'Connections' }])
    expect(crumbsFor('/settings/appearance', user)).toEqual([{ label: 'Settings', href: '/settings/profile' }, { label: 'Appearance' }])
    expect(crumbsFor('/admin', admin)).toEqual([{ label: 'Admin' }])
    expect(crumbsFor('/admin/dead-letters', admin)).toEqual([{ label: 'Admin', href: '/admin' }, { label: 'Dead letters' }])
  })

  it('FR53_breadcrumbs / FR527_breadcrumbs: build project pages show Build projects › project › section (› artifact type)', () => {
    const ctx = { projectName: 'Inventory tracker' }
    expect(crumbsFor('/build/p1', user, ctx)).toEqual([{ label: 'Build projects', href: '/build' }, { label: 'Inventory tracker' }])
    expect(crumbsFor('/build/p1/planning', user, ctx)).toEqual([
      { label: 'Build projects', href: '/build' },
      { label: 'Inventory tracker', href: '/build/p1' },
      { label: 'Planning' },
    ])
    expect(crumbsFor('/build/p1/artifacts/technical_specification', user, ctx)).toEqual([
      { label: 'Build projects', href: '/build' },
      { label: 'Inventory tracker', href: '/build/p1' },
      { label: 'Artifacts', href: '/build/p1/artifacts' },
      { label: 'Technical specification' },
    ])
    expect(crumbsFor('/build/p1/settings/git', user, ctx)).toEqual([
      { label: 'Build projects', href: '/build' },
      { label: 'Inventory tracker', href: '/build/p1' },
      { label: 'Settings', href: '/build/p1/settings' },
      { label: 'Git' },
    ])
  })
})

describe('FR-53: the command palette lists the same pages', () => {
  it('FR53_palette / FR-209 / FR-307 / FR529_palette: workspace pages (with Gates) plus the Settings pages (Home, New engine project and New build project are actions); admin pages for admins only', () => {
    const forUser = paletteEntries(user).map((e) => e.label)
    expect(forUser).toEqual([
      'Engine projects',
      'Build projects',
      'Marketplace',
      'Apps',
      'Notifications',
      'Gates',
      'Profile',
      'Security',
      'Appearance',
      'Notification settings',
      'Connections',
      'API tokens',
      'New app',
    ])
    // FR-586: the palette reaches every Settings page at its /settings address.
    expect(paletteEntries(user).filter((e) => e.group === 'Settings').map((e) => e.href)).toEqual([
      '/settings/profile',
      '/settings/security',
      '/settings/appearance',
      '/settings/notifications',
      '/settings/connections',
      '/settings/tokens',
    ])
    expect(paletteEntries(admin).map((e) => e.href)).toContain('/admin/integrations')
  })

  it('FR53_palette: in a project, its pages come first with concrete hrefs', () => {
    const entries = paletteEntries(user, { id: 'p1', name: 'Inventory tracker' })
    expect(entries[0]).toMatchObject({ label: 'Refinement', group: 'Inventory tracker · Lifecycle', href: '/build/p1/refinement' })
    expect(entries.find((e) => e.label === 'Settings')?.href).toBe('/build/p1/settings')
  })
})

describe('FR-209: command palette actions', () => {
  it('FR209_palette_actions / FR529_palette: Go to Home, New engine project, New build project, Import repository, Switch theme (Light/Dark/System), Open docs', () => {
    const actions = paletteActions()
    expect(actions.map((a) => a.label)).toEqual([
      'Go to Home',
      'New engine project',
      'New build project',
      'Import repository',
      'Switch theme: Light',
      'Switch theme: Dark',
      'Switch theme: System',
      'Open docs',
    ])
    expect(actions.map((a) => a.run)).toEqual([
      { type: 'navigate', href: '/home' },
      { type: 'navigate', href: '/engine/new' },
      { type: 'navigate', href: '/build/new' },
      { type: 'navigate', href: IMPORT_REPOSITORY_HREF },
      { type: 'theme', theme: 'light' },
      { type: 'theme', theme: 'dark' },
      { type: 'theme', theme: 'system' },
      { type: 'external', href: DOCS_URL },
    ])
    expect(IMPORT_REPOSITORY_HREF).toBe('/build/new?source=import')
  })
})

describe('FR-527, FR-528: Build projects', () => {
  it('FR527_names / FR528_routes: Build projects at /build, New build project at /build/new, project mode under /build/:id', () => {
    expect(findNavItem('/build', user)?.item).toMatchObject({ label: 'Build projects', to: '/build' })
    expect(findNavItem('/build/new', user)?.item).toMatchObject({ label: 'New build project', to: '/build/new' })
    expect(projectIdFromPath('/build/p1/review')).toBe('p1')
    expect(projectIdFromPath('/projects/p1/review')).toBeUndefined()
    expect(hasPage('/build/$projectId/review')).toBe(true)
    expect(hasPage('/projects/$projectId/review')).toBe(false)
    const labels = [...workspaceSections(admin), ...projectSections()].flatMap((s) => [s.label, ...s.items.map((i) => i.label)])
    expect(labels.filter((l) => /sdlc project/i.test(l))).toEqual([])
  })
})

describe('FR-445: engine project navigation', () => {
  it('FR445_engine_mode: any /engine/:id path, not /engine or /engine/new; Overview, Runs, Triggers and Settings with concrete hrefs', () => {
    expect(engineProjectIdFromPath('/engine/e1/runs/r1')).toBe('e1')
    expect(engineProjectIdFromPath('/engine')).toBeUndefined()
    expect(engineProjectIdFromPath('/engine/new')).toBeUndefined()
    expect(projectIdFromPath('/engine/e1')).toBeUndefined()
    expect(engineProjectSections()[0]?.items.map((i) => i.label)).toEqual(['Overview', 'Runs', 'Project artifacts', 'Triggers', 'Settings'])
    const [section] = engineProjectSections({ officialPack: true })
    expect(section?.items.map((i) => i.label)).toEqual(['Overview', 'Runs', 'Project artifacts', 'Triggers', 'Pack', 'Settings'])
    expect(section?.items.map((i) => hrefFor(i, { engineProjectId: 'e1' }))).toEqual([
      '/engine/e1',
      '/engine/e1/runs',
      '/engine/e1/artifacts',
      '/engine/e1/triggers',
      '/engine/e1/pack',
      '/engine/e1/settings',
    ])
    // FR-451: an official-pack engine project has no builder items.
    expect(section?.items.map((i) => i.label)).not.toEqual(expect.arrayContaining(['Agents', 'Tools', 'Flows', 'Pipelines']))
    expect(findNavItem('/engine/e1/runs/r1', user)?.item.label).toBe('Runs')
    expect(findNavItem('/engine/new', user)?.item.label).toBe('New engine project')
    expect(findNavItem('/engine', user)?.item.label).toBe('Engine projects')
  })

  it('FR446_engine_triggers_owner_only: Triggers shows unless the viewer may not manage triggers (SPEC §2)', () => {
    const labels = (options: Parameters<typeof engineProjectSections>[0]) => engineProjectSections(options)[0]?.items.map((i) => i.label)
    expect(labels({ officialPack: true, triggers: false })).toEqual(['Overview', 'Runs', 'Project artifacts', 'Pack', 'Settings'])
    expect(labels({ triggers: true })).toEqual(['Overview', 'Runs', 'Project artifacts', 'Triggers', 'Settings'])
    // The palette follows the same rule.
    const entries = paletteEntries(user, undefined, { id: 'e1', name: 'Coach', officialPack: true, triggers: false })
    expect(entries.filter((e) => e.group === 'Coach · Engine project').map((e) => e.label)).toEqual([
      'Overview',
      'Runs',
      'Project artifacts',
      'Pack',
      'Settings',
    ])
  })

  it('FR445_breadcrumbs: Engine projects › project › section (› settings section, run, replay)', () => {
    const ctx = { projectName: 'Coach' }
    expect(crumbsFor('/engine', user)).toEqual([{ label: 'Engine projects' }])
    expect(crumbsFor('/engine/new', user)).toEqual([{ label: 'Engine projects', href: '/engine' }, { label: 'New engine project' }])
    expect(crumbsFor('/engine/e1', user, ctx)).toEqual([{ label: 'Engine projects', href: '/engine' }, { label: 'Coach' }])
    expect(crumbsFor('/engine/e1/settings/llm', user, ctx)).toEqual([
      { label: 'Engine projects', href: '/engine' },
      { label: 'Coach', href: '/engine/e1' },
      { label: 'Settings', href: '/engine/e1/settings' },
      { label: 'LLM' },
    ])
    expect(crumbsFor('/engine/e1/runs/r1/replay', user, ctx)).toEqual([
      { label: 'Engine projects', href: '/engine' },
      { label: 'Coach', href: '/engine/e1' },
      { label: 'Runs', href: '/engine/e1/runs' },
      { label: 'Run', href: '/engine/e1/runs/r1' },
      { label: 'Replay' },
    ])
  })

  it('FR476_breadcrumbs: Apps › New app, and Apps › App', () => {
    expect(findNavItem('/apps', user)?.item.label).toBe('Apps')
    expect(crumbsFor('/apps', user)).toEqual([{ label: 'Apps' }])
    expect(crumbsFor('/apps/new', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'New app' }])
    expect(crumbsFor('/apps/a1', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'App' }])
    expect(hasPage('/apps/$appId')).toBe(true)
  })

  it('FR486_breadcrumbs: Apps › App › Access', () => {
    expect(crumbsFor('/apps/a1/access', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'App', href: '/apps/a1' }, { label: 'Access' }])
    expect(hasPage('/apps/$appId/access')).toBe(true)
  })

  it('FR497_breadcrumbs: Apps › App › Settings', () => {
    expect(crumbsFor('/apps/a1/settings', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'App', href: '/apps/a1' }, { label: 'Settings' }])
    expect(hasPage('/apps/$appId/settings')).toBe(true)
  })

  it('FR500_breadcrumbs: Apps › App › Runs, and Apps › App › Runs › Run', () => {
    expect(crumbsFor('/apps/a1/runs', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'App', href: '/apps/a1' }, { label: 'Runs' }])
    expect(crumbsFor('/apps/a1/runs/r1', user)).toEqual([
      { label: 'Apps', href: '/apps' },
      { label: 'App', href: '/apps/a1' },
      { label: 'Runs', href: '/apps/a1/runs' },
      { label: 'Run' },
    ])
    expect(hasPage('/apps/$appId/runs')).toBe(true)
    expect(hasPage('/apps/$appId/runs/$runId')).toBe(true)
  })

  it('FR498_breadcrumbs: Apps › App › Webhooks', () => {
    expect(crumbsFor('/apps/a1/webhooks', user)).toEqual([{ label: 'Apps', href: '/apps' }, { label: 'App', href: '/apps/a1' }, { label: 'Webhooks' }])
    expect(hasPage('/apps/$appId/webhooks')).toBe(true)
  })

  it('FR485_breadcrumbs: Marketplace › Workflow', () => {
    expect(crumbsFor('/marketplace', user)).toEqual([{ label: 'Marketplace' }])
    expect(crumbsFor('/marketplace/acme-triage', user)).toEqual([{ label: 'Marketplace', href: '/marketplace' }, { label: 'Workflow' }])
    expect(hasPage('/marketplace/$slug')).toBe(true)
    expect(crumbsFor('/engine/e1/publish', user, { projectName: 'Triage desk' })).toEqual([
      { label: 'Engine projects', href: '/engine' },
      { label: 'Triage desk', href: '/engine/e1' },
      { label: 'Publish' },
    ])
  })

  it('FR445_palette: inside an engine project its pages come first, then the workspace', () => {
    const entries = paletteEntries(user, undefined, { id: 'e1', name: 'Coach' })
    expect(entries[0]).toMatchObject({ label: 'Overview', group: 'Coach · Engine project', href: '/engine/e1' })
    expect(entries.find((e) => e.label === 'Settings')?.href).toBe('/engine/e1/settings')
    expect(entries.find((e) => e.label === 'Engine projects')?.href).toBe('/engine')
  })

  it('FR453_pack_builder_nav: a user pack project gets a Pack builder section (no Pack item; FR-455 Tools)', () => {
    const sections = engineProjectSections({ userPack: true })
    expect(sections.map((s) => s.label)).toEqual(['Engine project', 'Pack builder'])
    expect(sections[0]?.items.map((i) => i.label)).toEqual(['Overview', 'Runs', 'Project artifacts', 'Triggers', 'Settings'])
    expect(sections[1]?.items.map((i) => [i.label, hrefFor(i, { engineProjectId: 'e1' })])).toEqual([
      ['Agents', '/engine/e1/agents'],
      ['Artefact templates', '/engine/e1/templates'],
      ['Tools', '/engine/e1/tools'],
      ['Rules', '/engine/e1/rules'],
      ['Flows', '/engine/e1/flows'],
      ['Pipelines', '/engine/e1/pipelines'],
      ['Publish', '/engine/e1/publish'],
    ])
    expect(findNavItem('/engine/e1/agents/writer', user)?.item.label).toBe('Agents')
    expect(findNavItem('/engine/e1/tools/crm-lookup', user)?.item.label).toBe('Tools')
    expect(crumbsFor('/engine/e1/templates/post_draft', user, { projectName: 'Triage desk' })).toEqual([
      { label: 'Engine projects', href: '/engine' },
      { label: 'Triage desk', href: '/engine/e1' },
      { label: 'Artefact templates', href: '/engine/e1/templates' },
      { label: 'post_draft' },
    ])
    const entries = paletteEntries(user, undefined, { id: 'e1', name: 'Triage desk', userPack: true })
    expect(entries.filter((e) => e.group.startsWith('Triage desk')).map((e) => e.label)).toEqual(
      expect.arrayContaining(['Agents', 'Artefact templates', 'Flows', 'Pipelines']),
    )
  })

  it('FR445_nav_config: the engine project items point at routes that exist', () => {
    for (const item of [...engineProjectSections({ officialPack: true }), ...engineProjectSections({ userPack: true })].flatMap((s) => s.items)) {
      expect(hasPage(item.to), item.to).toBe(true)
    }
  })
})
