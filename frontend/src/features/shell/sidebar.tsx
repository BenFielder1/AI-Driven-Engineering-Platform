import { ArrowLeft, PanelLeftClose, PanelLeftOpen, Search } from 'lucide-react'

import { BrandLockup } from '../../components/brand'
import { ProjectVersionBadges } from '../../components/shared/version-badge'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import type { User } from '../auth/auth-api'
import { whenCollapsed } from './collapse-classes'
import { engineProjectSections, projectSections, workspaceSections } from './nav-config'
import { NavList } from './nav-list'
import { ProjectSwitcher } from './project-switcher'
import type { ShellNav } from './use-shell-nav'
import type { SidebarMode } from './use-sidebar-preference'
import { UserMenu } from './user-menu'

const widthClass: Record<SidebarMode, string> = {
  auto: 'w-14 xl:w-60',
  collapsed: 'w-14',
  expanded: 'w-60',
}

/**
 * The search trigger (⌘K). Shared by the sidebar and the drawer. The ⌘K hint sits over the button, not inside it: the
 * shortcut is exposed by aria-keyshortcuts, and visible text inside the button must be part of its name "Search pages"
 * (WCAG 2.5.3, axe label-content-name-mismatch).
 */
export function SearchButton({ mode, onClick }: { mode: SidebarMode; onClick: () => void }) {
  return (
    <div className="relative">
      <button
        type="button"
        onClick={onClick}
        aria-label="Search pages"
        aria-keyshortcuts="Meta+K Control+K"
        className={cn(
          'peer flex min-h-11 w-full items-center gap-2 rounded-lg border border-border bg-background px-3 text-sm text-muted-foreground transition-colors hover:text-foreground',
          whenCollapsed.center[mode],
        )}
      >
        <Search className="size-4 shrink-0" aria-hidden />
        <span className={cn('flex-1 text-left', whenCollapsed.srOnly[mode])}>Search…</span>
      </button>
      <kbd
        aria-hidden
        className={cn(
          'pointer-events-none absolute top-1/2 right-3 -translate-y-1/2 rounded-sm border border-border/60 px-1.5 text-xs text-muted-foreground transition-colors peer-hover:text-foreground',
          whenCollapsed.hidden[mode],
        )}
      >
        ⌘K
      </kbd>
    </div>
  )
}

/** Navigation for the current mode: workspace, or project (switcher, Lifecycle, Project) inside /build/:id. */
export function ShellNavigation({
  nav,
  mode,
  rail = false,
  onNavigate,
}: {
  nav: ShellNav
  mode: SidebarMode
  /** The sidebar is the icon rail (FR-584: groups show dividers, not headings). */
  rail?: boolean
  onNavigate?: () => void
}) {
  if (nav.projectId) {
    return (
      <div className="flex flex-col gap-4">
        <ProjectSwitcher
          projectId={nav.projectId}
          projectName={nav.projectName}
          badges={
            nav.projectName !== undefined ? (
              <ProjectVersionBadges released={nav.releasedVersion} development={nav.developmentVersion} />
            ) : undefined
          }
          mode={mode}
          onNavigate={onNavigate}
        />
        <nav aria-label="Project sections">
          <NavList
            sections={projectSections({
              deploymentsEnabled: nav.deploymentsEnabled,
              migrationsEnabled: nav.migrationsEnabled,
              analysisEnabled: nav.analysisEnabled,
            })}
            pathname={nav.pathname}
            projectId={nav.projectId}
            stages={nav.stages}
            mode={mode}
            rail={rail}
            onNavigate={onNavigate}
          />
        </nav>
      </div>
    )
  }
  if (nav.engineProjectId) {
    // FR-445: inside an engine project, its own pages; "Engine projects" leads back to the list.
    return (
      <div className="flex flex-col gap-4">
        <Link
          to="/engine"
          // FR-584: the list only, so the engine project's own nav item is the page's one aria-current="page".
          activeOptions={{ exact: true }}
          onClick={onNavigate}
          className={cn(
            'flex min-h-11 items-center gap-2 rounded-md px-2 text-sm text-muted-foreground hover:bg-sidebar-accent/60 hover:text-foreground',
            whenCollapsed.center[mode],
          )}
        >
          <ArrowLeft className="size-4 shrink-0" aria-hidden />
          <span className={cn('min-w-0 truncate', whenCollapsed.srOnly[mode])}>
            Engine projects
            {nav.engineProjectName !== undefined && <span className="block truncate font-medium text-foreground">{nav.engineProjectName}</span>}
          </span>
        </Link>
        {/* FR-446: the engine project's only page nav, once it has loaded (a project that isn't there has no pages). */}
        {nav.engineProjectName !== undefined && (
          <nav aria-label="Engine project sections">
            <NavList
              sections={engineProjectSections({ officialPack: nav.engineOfficialPack, userPack: nav.engineUserPack, triggers: nav.engineTriggers })}
              pathname={nav.pathname}
              engineProjectId={nav.engineProjectId}
              mode={mode}
              rail={rail}
              onNavigate={onNavigate}
            />
          </nav>
        )}
      </div>
    )
  }
  return (
    <nav aria-label="Main">
      <NavList sections={workspaceSections(nav.viewer)} pathname={nav.pathname} mode={mode} rail={rail} onNavigate={onNavigate} />
    </nav>
  )
}

/**
 * FR-53, FR-206 desktop sidebar: fixed and opaque; hidden below lg (the drawer replaces it), a 56 px icon rail (items
 * keep their label as a tooltip) from lg to xl and 240 px from xl, unless the user pins it collapsed or expanded
 * (`tevrin.sidebar`; the pre-0.8.0 key is no longer read: FR-368). The logo goes Home (FR-207); the user menu holds the theme (FR-204).
 */
export function Sidebar({
  user,
  nav,
  mode,
  expanded,
  onToggle,
  onOpenPalette,
}: {
  user: User
  nav: ShellNav
  mode: SidebarMode
  expanded: boolean
  onToggle: () => void
  onOpenPalette: () => void
}) {
  return (
    <aside
      aria-label="Sidebar"
      data-sidebar-mode={mode}
      className={cn(
        'fixed inset-y-0 left-0 z-40 hidden flex-col border-r border-sidebar-border bg-sidebar text-sidebar-foreground lg:flex',
        widthClass[mode],
      )}
    >
      <div className="flex flex-col gap-3 px-2 pt-4 pb-3">
        <Link
          to="/home"
          aria-label="Tevrin home"
          // FR-584: only the nav item marks the current page (exactly one aria-current="page").
          aria-current={undefined}
          className={cn('flex min-h-11 items-center rounded-md px-2', whenCollapsed.center[mode])}
        >
          <BrandLockup size={24} wordmarkClassName={whenCollapsed.srOnly[mode]} />
        </Link>
        <SearchButton mode={mode} onClick={onOpenPalette} />
      </div>
      <div className="min-h-0 flex-1 overflow-y-auto px-2 pb-4">
        <ShellNavigation nav={nav} mode={mode} rail={!expanded} />
      </div>
      <div className={cn('flex items-center gap-1 border-t border-sidebar-border p-2', whenCollapsed.stack[mode])}>
        <UserMenu user={user} mode={mode} />
        <button
          type="button"
          onClick={onToggle}
          aria-label={expanded ? 'Collapse sidebar' : 'Expand sidebar'}
          className="flex size-10 shrink-0 items-center justify-center rounded-lg text-muted-foreground hover:bg-sidebar-accent/60 hover:text-foreground"
        >
          {expanded ? <PanelLeftClose className="size-5" aria-hidden /> : <PanelLeftOpen className="size-5" aria-hidden />}
        </button>
      </div>
    </aside>
  )
}
