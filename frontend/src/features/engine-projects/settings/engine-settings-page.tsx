import type { ReactNode } from 'react'

import { EmptyState } from '../../../components/shared/empty-state'
import { panelClass } from '../../../components/shared/panel-class'
import { SkeletonPage } from '../../../components/shared/skeletons'
import { buttonClasses } from '../../../components/ui/button-classes'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { isApiError } from '../../../lib/errors'
import { Link, Navigate } from '../../../lib/navigation'
import { canInProject } from '../../../lib/permissions'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { cn } from '../../../lib/utils'
import { ProjectContext, useProjectAccess } from '../../projects/project-context'
import { useProject, useProjectSettings, type ProjectSettings } from '../../projects/projects-api'
import { DeleteProjectSection } from '../../projects/settings/delete-project-section'
import { LlmTab } from '../../projects/settings/llm-tab'
import { MembersTab } from '../../projects/settings/members-tab'
import { NotificationsTab } from '../../projects/settings/notifications-tab'
import { EngineGeneralForm, EngineGeneralReadOnly } from './engine-general-tab'
import {
  engineSettingsLabels,
  engineSettingsSections,
  memberSettingsSections,
  type EngineSettingsSection,
} from './engine-settings-sections'

/** The settings secondary nav (as an SDLC project's): a left nav from `lg`, a scrolling row of tabs below it. */
function EngineSettingsNav({
  projectId,
  sections,
  selected,
}: {
  projectId: string
  sections: readonly EngineSettingsSection[]
  selected: EngineSettingsSection
}) {
  return (
    <nav aria-label="Settings sections" className="min-w-0 lg:w-52 lg:shrink-0">
      <ul className="flex gap-1 overflow-x-auto border-b border-border/60 lg:flex-col lg:border-b-0">
        {sections.map((id) => {
          const active = id === selected
          return (
            <li key={id} className="shrink-0">
              <Link
                to="/engine/$id/settings/$section"
                params={{ id: projectId, section: id }}
                // FR-584: the sidebar item is the page's one aria-current="page"; this tab is the current one of its set.
                aria-current={active ? 'true' : undefined}
                className={cn(
                  'relative flex min-h-11 items-center rounded-t-lg px-3 text-sm font-medium whitespace-nowrap transition-colors lg:rounded-lg',
                  'outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50',
                  active
                    ? 'border-b-2 border-primary text-foreground lg:border-b-0 lg:bg-sidebar-accent'
                    : 'border-b-2 border-transparent text-muted-foreground hover:text-foreground lg:border-b-0 lg:hover:bg-accent/60',
                )}
              >
                <span className="lg:pl-2">{engineSettingsLabels[id]}</span>
              </Link>
            </li>
          )
        })}
      </ul>
    </nav>
  )
}

/** The sections inside the loaded project (ProjectContext), so the shared SDLC settings components work unchanged. */
function EngineSettingsSections({ section }: { section: EngineSettingsSection }) {
  const { project, user, role } = useProjectAccess()
  useDocumentTitle(`Settings · ${project.name}`)
  const isOwner = canInProject(user, role, 'changeSettings')
  const settings = useProjectSettings(project.id, isOwner)

  const visible = isOwner ? engineSettingsSections : memberSettingsSections
  if (!visible.includes(section)) {
    return <Navigate to="/engine/$id/settings/$section" params={{ id: project.id, section: 'general' }} replace />
  }

  const withSettings = (render: (s: ProjectSettings) => ReactNode) => {
    if (settings.isPending) {
      return <LoadingState label="Loading settings…" />
    }
    if (settings.isError) {
      return <ErrorState error={settings.error} onRetry={() => void settings.refetch()} title="The settings couldn't load" />
    }
    return render(settings.data)
  }

  let panel: ReactNode
  switch (section) {
    case 'general':
      panel = isOwner ? <EngineGeneralForm project={project} /> : <EngineGeneralReadOnly project={project} />
      break
    case 'members':
      panel = <MembersTab />
      break
    case 'llm':
      // FR-608: the default and the connections its pack agents use; no Build agents.
      panel = <LlmTab projectId={project.id} canEdit={isOwner} variant="engine" />
      break
    case 'notifications':
      panel = withSettings((s) => <NotificationsTab projectId={project.id} notifications={s.notifications} />)
      break
    case 'danger':
      panel = (
        <div className="flex max-w-2xl flex-col gap-6">
          <h2 className="text-xl">Danger zone</h2>
          <DeleteProjectSection project={project} afterDelete="/engine" />
        </div>
      )
      break
  }

  return (
    <div className="flex flex-col gap-5 lg:flex-row lg:items-start lg:gap-8">
      <EngineSettingsNav projectId={project.id} sections={visible} selected={section} />
      <div className={cn(panelClass, 'min-w-0 flex-1 p-4')}>{panel}</div>
    </div>
  )
}

/**
 * /engine/:id/settings/{section} (FR-442): General, Members, LLM, Notifications and Danger, reusing the SDLC project's
 * endpoints and components. Owners (and Admins) see every section; other members see General read-only, Members and LLM.
 * The engine project's layout (FR-446) loads the project too; this page reads the same cache, so it also stands alone.
 */
export function EngineSettingsPage({ projectId, section }: { projectId: string; section: EngineSettingsSection }) {
  const project = useProject(projectId)
  if (project.isPending) {
    return <SkeletonPage />
  }
  if (project.isError || project.data.kind !== 'engine') {
    if (!project.isError || isApiError(project.error, 'NOT_FOUND') || isApiError(project.error, 'FORBIDDEN')) {
      return (
        <EmptyState
          variant="no_data"
          headingLevel={1}
          title="Engine project not found"
          description="It may have been deleted, or you may not be a member. Ask a project Owner to add you."
          action={
            <Link to="/engine" className={buttonClasses('secondary')}>
              Back to engine projects
            </Link>
          }
          className="my-6"
        />
      )
    }
    return <ErrorState error={project.error} onRetry={() => void project.refetch()} title="The engine project couldn't load" />
  }
  return (
    <ProjectContext value={project.data}>
      <EngineSettingsSections section={section} />
    </ProjectContext>
  )
}
