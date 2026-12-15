import { Eye, PenLine, TriangleAlert, type LucideIcon } from 'lucide-react'
import { useId, type ReactNode } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { StatusWord } from '../../components/shared/status-badge'
import type { Status } from '../../lib/status'
import { cn } from '../../lib/utils'
import type { AgentRole, RoleRef, RoleTool, ToolTier } from './agent-roles'

/** FR-569: a tool tier as an icon and a label (colour is never the only signal). */
const tierLook: Record<ToolTier, { label: string; icon: LucideIcon; iconClass: string }> = {
  read: { label: 'Read', icon: Eye, iconClass: 'text-muted-foreground' },
  write: { label: 'Write', icon: PenLine, iconClass: 'text-primary' },
  destructive: { label: 'Destructive', icon: TriangleAlert, iconClass: 'text-destructive' },
}

/** A tool as a chip: its title, then its tier's icon and label ("Unknown tier" for a key the pack doesn't have). */
export function ToolChip({ tool }: { tool: RoleTool }) {
  const look = tool.tier ? tierLook[tool.tier] : null
  const Icon = look?.icon
  return (
    <span
      data-testid="tool-chip"
      data-tier={tool.tier ?? 'unknown'}
      className="inline-flex items-center gap-1.5 rounded-full border border-border bg-background px-2 py-0.5 text-xs"
    >
      <span className="font-medium">{tool.title}</span>
      <span aria-hidden className="text-muted-foreground">
        ·
      </span>
      {Icon && <Icon aria-hidden className={cn('size-3', look.iconClass)} />}
      <span className="text-muted-foreground">{look?.label ?? 'Unknown tier'}</span>
    </span>
  )
}

function Row({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid gap-1 sm:grid-cols-[9rem_minmax(0,1fr)] sm:gap-3">
      <dt className="label text-muted-foreground">{term}</dt>
      <dd className="min-w-0 text-sm">{children}</dd>
    </div>
  )
}

const names = (refs: readonly RoleRef[]) => refs.map((r) => r.title).join(', ')

/**
 * FR-569: an agent's role card: the role name and purpose, the model (and provider, when recorded) and prompt version,
 * its tools as chips with their tiers, the artefacts it reads and writes, the gates that check it and its handoffs. Rows
 * the API returned nothing for are left out; `status` marks the agent on a run page ("Working", "Waiting for you"…).
 */
export function RoleCard({
  role,
  status,
  title,
  headingLevel = 3,
  compact = false,
}: {
  role: AgentRole
  status?: Status | null
  /** The title as the host draws it (a link to the agent's editor); the role's title otherwise. */
  title?: ReactNode
  headingLevel?: 3 | 4 | 5
  /** Inside the canvas inspector: no surface of its own. */
  compact?: boolean
}) {
  const id = useId()
  const Heading = headingLevel === 5 ? 'h5' : headingLevel === 4 ? 'h4' : 'h3'
  const model = [role.model, role.provider].filter(Boolean).join(' · ')
  return (
    <article
      aria-labelledby={id}
      data-testid="role-card"
      data-agent={role.key}
      className={cn('flex min-w-0 flex-col gap-3', !compact && cn(panelClass, 'p-4'))}
    >
      <header className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <Heading id={id} className="text-base break-words">
            {title ?? role.title}
          </Heading>
          <code className="font-mono text-xs text-muted-foreground">{role.key}</code>
        </div>
        {status && <StatusWord status={status} />}
      </header>
      {role.purpose && <p className="text-sm text-muted-foreground">{role.purpose}</p>}
      <dl className="flex flex-col gap-2">
        {model && <Row term="Model">{model}</Row>}
        {role.promptVersion && <Row term="Prompt version">{role.promptVersion}</Row>}
        {role.stages.length > 0 && <Row term="Runs in">{names(role.stages)}</Row>}
        {role.reads.length > 0 && <Row term="Reads">{names(role.reads)}</Row>}
        {role.writes.length > 0 && <Row term="Writes">{names(role.writes)}</Row>}
        {role.tools && (
          <Row term="Tools">
            {role.tools.length === 0 ? (
              <span className="text-muted-foreground">No tools</span>
            ) : (
              <ul aria-label={`${role.title} tools`} className="flex flex-wrap gap-1.5">
                {role.tools.map((tool) => (
                  <li key={tool.key}>
                    <ToolChip tool={tool} />
                  </li>
                ))}
              </ul>
            )}
          </Row>
        )}
        {role.gates.length > 0 && <Row term="Checked by">{names(role.gates)}</Row>}
        {role.handoffs.length > 0 && (
          <Row term="Hands off to">
            {role.handoffs
              .map((h) => (h.via === 'conversation' ? `${h.title} (conversation${h.role ? `, ${h.role}` : ''})` : h.title))
              .join(', ')}
          </Row>
        )}
      </dl>
    </article>
  )
}

/** FR-569: role cards in a responsive grid (one column on phones). */
export function RoleCardGrid({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div role="list" aria-label={label} className="grid gap-3 md:grid-cols-2 2xl:grid-cols-3">
      {children}
    </div>
  )
}

/** One grid cell. */
export function RoleCardItem({ children }: { children: ReactNode }) {
  return (
    <div role="listitem" className="min-w-0">
      {children}
    </div>
  )
}
