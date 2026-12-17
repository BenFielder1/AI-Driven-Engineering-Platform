import { panelClass } from '../../components/shared/panel-class'
import { EmptyState, ErrorState, LoadingState, PageHeader } from '../../components/ui/states'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import type { Schemas } from '../../api/client'
import { NotificationRulesSection } from './notification-rules-section'
import { useMemberProjects, useNotificationRules } from './notification-settings-api'
import { PersonalChannelsSection } from './personal-channels-section'

type ProjectSummary = Schemas['ProjectSummaryDto']

const settingsPath = (p: ProjectSummary) =>
  p.kind === 'engine' ? `/engine/${p.id}/settings/notifications` : `/build/${p.id}/settings/notifications`

/**
 * Settings → Notifications → Project channels (FR-591): each project's own channels stay in its settings, set by its
 * Owners. Lists the projects the user is a member of (an admin's other projects aren't theirs to hear about).
 */
function ProjectChannelsSection() {
  const { build, engine } = useMemberProjects()
  const pending = build.isPending || engine.isPending
  const failed = build.isError ? build : engine.isError ? engine : null
  const projects = [...(build.data?.items ?? []), ...(engine.data?.items ?? [])]
    .filter((p) => p.myRole !== null)
    .sort((a, b) => a.name.localeCompare(b.name))
  // Each list loads its first 100 projects by name; the rest are counted, with a link to the full list.
  const more = [
    { label: 'Build projects', to: '/build', count: (build.data?.total ?? 0) - (build.data?.items.length ?? 0) },
    { label: 'Engine projects', to: '/engine', count: (engine.data?.total ?? 0) - (engine.data?.items.length ?? 0) },
  ].filter((m) => m.count > 0)

  return (
    <section aria-labelledby="project-channels-title" className="flex flex-col gap-3">
      <div>
        <h2 id="project-channels-title" className="text-lg">
          Project channels
        </h2>
        <p className="mt-1 max-w-2xl text-sm text-muted-foreground">
          Each project can also post its events to its own email, Slack, Teams or webhook channels. A project&apos;s Owners
          set them in its settings.
        </p>
      </div>
      {pending && <LoadingState label="Loading your projects…" />}
      {failed && <ErrorState error={failed.error} onRetry={() => void failed.refetch()} />}
      {!pending && !failed && projects.length === 0 && (
        <EmptyState title="No projects yet">When you join a project, a link to its channels appears here.</EmptyState>
      )}
      {!pending && !failed && projects.length > 0 && (
        <ul aria-label="Your projects" className={cn(panelClass, 'divide-y divide-border')}>
          {projects.map((p) => (
            <li key={p.id} className="flex min-h-12 flex-wrap items-center justify-between gap-2 px-4 py-2 text-sm">
              <span className="font-medium">{p.name}</span>
              {p.myRole === 'owner' ? (
                <Link to={settingsPath(p)} className="text-primary underline underline-offset-4" aria-label={`${p.name} notification settings`}>
                  Notification settings
                </Link>
              ) : (
                <span className="text-muted-foreground">Set by its Owners</span>
              )}
            </li>
          ))}
        </ul>
      )}
      {!pending && !failed && more.length > 0 && (
        <ul aria-label="More projects" className="flex flex-col gap-1 text-sm text-muted-foreground">
          {more.map((m) => (
            <li key={m.to}>
              And {m.count} more not shown here.{' '}
              <Link to={m.to} className="text-primary underline underline-offset-4">
                See all {m.label}
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}

/**
 * /settings/notifications (FR-586, FR-591, FR-592, SPEC §4.142, §7.1): the user's rules by event and channel, their
 * personal channels, and links to each project's own channels. It replaces the 1.0.0 mute list on Profile, whose
 * choices the server kept as "off" rules.
 */
export function NotificationsPage() {
  const rules = useNotificationRules()
  return (
    <div className="flex flex-col gap-8">
      <PageHeader title="Notifications" description="What you hear about, and where: in the app, by email and on your own channels." />
      {rules.isPending && <LoadingState label="Loading your notification rules…" />}
      {rules.isError && <ErrorState error={rules.error} onRetry={() => void rules.refetch()} />}
      {rules.isSuccess && (
        <>
          <NotificationRulesSection rules={rules.data} />
          <PersonalChannelsSection rules={rules.data} />
        </>
      )}
      <ProjectChannelsSection />
    </div>
  )
}
