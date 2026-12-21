import { useId, type ReactNode } from 'react'

import { panelClass } from '../../../components/shared/panel-class'
import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { StaticGraphView } from '../../../engine/canvas/run-graph'
import type { AgentRole, RoleRef } from '../../../engine/components/agent-roles'
import { GateDescription } from '../../../engine/components/gate-description'
import { RoleCard, RoleCardGrid, RoleCardItem } from '../../../engine/components/role-card'
import { humanise } from '../../../engine/format'
import { providerLabel } from '../../../lib/errors'
import { cn } from '../../../lib/utils'
import { LockedBuiltInList } from './locked-built-in'
import type { PackPage, PackPageArtifact, PackPageSecret, PackRoleCard } from './pack-page-api'

type Level = 3 | 4

/**
 * A part of the Pack page: a region with its heading at `level`. With a `prefix` ("Listing preview: ") the region's name
 * is prefixed, so a page that shows the parts beside others of the same name keeps its landmarks unique.
 */
function Part({ title, level, children, testId, prefix }: { title: string; level: Level; children: ReactNode; testId?: string; prefix?: string }) {
  const id = useId()
  const Heading = level === 4 ? 'h4' : 'h3'
  const name = prefix ? { 'aria-label': `${prefix}${title}` } : { 'aria-labelledby': id }
  return (
    <section role="region" {...name} data-testid={testId} className={cn(panelClass, 'flex min-w-0 flex-col gap-3 p-4')}>
      <Heading id={id} className="text-base">
        {title}
      </Heading>
      {children}
    </section>
  )
}

const None = ({ children }: { children: ReactNode }) => <p className="text-sm text-muted-foreground">{children}</p>

const formatLabels: Record<PackPageArtifact['format'], string> = { json: 'JSON', markdown: 'Markdown', text: 'Text' }
const providedByLabels: Record<PackPageSecret['providedBy'], string> = {
  publisher: 'The publisher provides it',
  consumer: 'You provide it',
  either: 'The publisher, or you',
}

/** FR-626: an agent of the summary as a FR-569 role card (tools and artefacts by title where the pack has them). */
export function roleOf(card: PackRoleCard, page: Pick<PackPage, 'tools' | 'artifacts'>): AgentRole {
  const artifact = (key: string): RoleRef => ({ key, title: page.artifacts.find((a) => a.key === key)?.title ?? key })
  return {
    key: card.key,
    title: card.title,
    purpose: card.purpose || null,
    model: card.model,
    provider: card.provider ? providerLabel(card.provider) : null,
    promptVersion: null,
    tools: card.tools.map((key) => {
      const tool = page.tools.find((t) => t.key === key)
      return { key, title: tool?.title ?? key, tier: tool?.tier ?? null }
    }),
    stages: [],
    reads: card.reads.map(artifact),
    writes: card.writes.map(artifact),
    gates: [],
    gateStages: [],
    handoffs: [],
  }
}

function Pipelines({ page, level }: { page: PackPage; level: Level }) {
  if (page.pipelines.length === 0) {
    return <None>This pack has no pipelines yet.</None>
  }
  return (
    <ul aria-label="Pipelines" className="flex flex-col gap-6">
      {page.pipelines.map((p) => (
        <li key={p.key} className="flex min-w-0 flex-col gap-2">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{p.title}</span>
            <code className="font-mono text-xs text-muted-foreground">{p.key}</code>
            {p.errors > 0 && <Badge tone="warning">{p.errors === 1 ? '1 problem' : `${String(p.errors)} problems`}</Badge>}
          </div>
          <StaticGraphView graph={p.graph} title={p.title} headingLevel={level === 3 ? 4 : 5} />
        </li>
      ))}
    </ul>
  )
}

function Agents({ page, level }: { page: PackPage; level: Level }) {
  if (page.agents.length === 0) {
    return <None>This pack has no agents.</None>
  }
  return (
    <RoleCardGrid label="Agents">
      {page.agents.map((card) => (
        <RoleCardItem key={card.key}>
          <RoleCard role={roleOf(card, page)} headingLevel={level === 3 ? 4 : 5} />
        </RoleCardItem>
      ))}
    </RoleCardGrid>
  )
}

function Gates({ page }: { page: PackPage }) {
  const artifactTitle = (key: string) => page.artifacts.find((a) => a.key === key)?.title ?? key
  const pipelineTitle = (key: string) => page.pipelines.find((p) => p.key === key)?.title ?? key
  if (page.gates.length === 0) {
    return <None>No gates: nothing waits for a person.</None>
  }
  return (
    <ul aria-label="Gates" className="flex flex-col divide-y divide-border/60 text-sm">
      {page.gates.map((g) => (
        <li key={`${g.pipeline}:${g.stageId}`} className="flex flex-col gap-1 py-2 first:pt-0 last:pb-0">
          <span className="font-medium">{humanise(g.gate.type)}</span>
          <span className="text-muted-foreground">
            {pipelineTitle(g.pipeline)} · after {g.stageTitle}
            {g.gate.approves ? ` · approves ${artifactTitle(g.gate.approves)}` : ''}
          </span>
          {g.gate.description ? <GateDescription text={g.gate.description} /> : <span className="text-muted-foreground">No description.</span>}
        </li>
      ))}
    </ul>
  )
}

function Artifacts({ items, label, empty }: { items: readonly PackPageArtifact[]; label: string; empty: string }) {
  if (items.length === 0) {
    return <None>{empty}</None>
  }
  return (
    <ul aria-label={label} className="flex flex-col gap-2 text-sm">
      {items.map((a) => (
        <li key={a.key} className="flex flex-wrap items-center gap-2">
          <span className="font-medium">{a.title}</span>
          <code className="font-mono text-xs text-muted-foreground">{a.key}</code>
          <Badge>{formatLabels[a.format]}</Badge>
          {a.scope === 'project' && <Badge tone="info">Project artifact</Badge>}
          {a.approval === 'required' && <Badge tone="neutral">Needs approval</Badge>}
        </li>
      ))}
    </ul>
  )
}

function Rules({ page }: { page: PackPage }) {
  if (page.rules.length === 0) {
    return <None>This pack has no rules.</None>
  }
  return (
    <ul aria-label="Rules" className="flex flex-col divide-y divide-border/60 text-sm">
      {page.rules.map((r) => (
        <li key={r.key} className="flex flex-col gap-1 py-2 first:pt-0 last:pb-0">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{r.title}</span>
            <Badge>{humanise(r.type)}</Badge>
          </div>
          <ul aria-label={`${r.title} in words`} className="flex list-disc flex-col gap-0.5 pl-5">
            {r.words.map((line, i) => (
              <li key={i}>{line}</li>
            ))}
          </ul>
          {r.hosts.length > 0 && <span className="text-muted-foreground">Reaches {r.hosts.join(', ')}</span>}
        </li>
      ))}
    </ul>
  )
}

function Tools({ page }: { page: PackPage }) {
  return (
    <div className="flex flex-col gap-3 text-sm">
      {page.tools.length === 0 ? (
        <None>This pack has no tools.</None>
      ) : (
        <ul aria-label="Tools" className="flex flex-col divide-y divide-border/60">
          {page.tools.map((t) => (
            <li key={t.key} className="flex flex-col gap-1 py-2 first:pt-0 last:pb-0">
              <div className="flex flex-wrap items-center gap-2">
                <span className="font-medium">{t.title}</span>
                <Badge>{humanise(t.tier)}</Badge>
              </div>
              <span className="text-muted-foreground">{t.description}</span>
              <span>
                {t.method} {t.host ?? 'no fixed host'}
              </span>
            </li>
          ))}
        </ul>
      )}
      <p>
        <span className="font-medium">Hosts it reaches: </span>
        {page.hosts.length > 0 ? page.hosts.join(', ') : 'none. It sends no data outside Tevrin.'}
      </p>
    </div>
  )
}

function Secrets({ page }: { page: PackPage }) {
  if (page.secrets.length === 0) {
    return <None>This pack needs no secrets.</None>
  }
  return (
    <ul aria-label="Secrets" className="flex flex-col divide-y divide-border/60 text-sm">
      {page.secrets.map((s) => (
        <li key={s.name} className="flex flex-col gap-1 py-2 first:pt-0 last:pb-0">
          <code className="font-mono">{s.name}</code>
          {s.description && <span>{s.description}</span>}
          <span className="text-muted-foreground">
            {providedByLabels[s.providedBy]}
            {s.hosts.length > 0 ? ` · sent to ${s.hosts.join(', ')}` : ''}
          </span>
        </li>
      ))}
    </ul>
  )
}

/** FR-626: what a draft still needs before it can run, as the API words it. */
export function DraftMissing({ page }: { page: PackPage }) {
  if (!page.draft || page.draft.missing.length === 0) {
    return null
  }
  return (
    <div data-testid="draft-missing">
      <Alert tone="warning" role="status" title={page.draft.canRun ? 'This draft isn’t complete yet' : 'This draft can’t run yet'}>
        <ul aria-label="What is missing" className="mt-1 flex list-disc flex-col gap-0.5 pl-5">
          {page.draft.missing.map((line) => (
            <li key={line}>{line}</li>
          ))}
        </ul>
      </Alert>
    </div>
  )
}

/**
 * FR-626: the Pack page's parts, from its summary: purpose, pipelines with their graphs, agents as role cards, gates and
 * what each decides, inputs, artefacts, rules in words, tools with the hosts they reach, secrets and (FR-622) built-ins
 * as locked parts. The Pack page and the publisher's listing preview both use them; `level` is their heading level.
 */
export function PackSections({ page, level = 3, prefix }: { page: PackPage; level?: Level; prefix?: string }) {
  return (
    <div className="flex flex-col gap-4" data-testid="pack-sections">
      <Part title="Purpose" level={level} prefix={prefix}>
        <p className="text-sm whitespace-pre-wrap break-words">{page.purpose ?? 'No purpose written yet.'}</p>
      </Part>
      <Part title="Pipelines" level={level} prefix={prefix}>
        <Pipelines page={page} level={level} />
      </Part>
      <Part title="Agents" level={level} prefix={prefix}>
        <Agents page={page} level={level} />
      </Part>
      <div className="grid gap-4 lg:grid-cols-2">
        <Part title="Gates" level={level} prefix={prefix}>
          <Gates page={page} />
        </Part>
        <Part title="Inputs" level={level} prefix={prefix}>
          <Artifacts items={page.inputs} label="Inputs" empty="A run needs no input." />
        </Part>
      </div>
      <Part title="Artefacts" level={level} prefix={prefix}>
        <Artifacts items={page.artifacts} label="Artefacts" empty="This pack has no artefact templates." />
      </Part>
      <Part title="Rules" level={level} prefix={prefix}>
        <Rules page={page} />
      </Part>
      <div className="grid gap-4 lg:grid-cols-2">
        <Part title="Tools and hosts" level={level} prefix={prefix}>
          <Tools page={page} />
        </Part>
        <Part title="Secrets needed" level={level} prefix={prefix}>
          <Secrets page={page} />
        </Part>
      </div>
      {page.builtIns.length > 0 && (
        <Part title="Built into Tevrin" level={level} prefix={prefix} testId="built-ins">
          <p className="text-sm text-muted-foreground">These parts are written into Tevrin itself. A copy keeps them as they are.</p>
          <LockedBuiltInList builtIns={page.builtIns} label="Built-in parts" headingLevel={level === 3 ? 4 : 5} />
        </Part>
      )}
    </div>
  )
}
