import { EmptyState } from '../../../components/shared/empty-state'
import { Badge } from '../../../components/ui/badge'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import { usePipelineDefinitions } from '../../../engine/api/run-control-hooks'
import type { PipelineDefinition } from '../../../engine/api/types'
import { DefinitionGraphView } from '../../../engine/canvas/run-graph'
import { rolesFromDefinitions } from '../../../engine/components/agent-roles'
import { GateDescription } from '../../../engine/components/gate-description'
import { RoleCard, RoleCardGrid, RoleCardItem } from '../../../engine/components/role-card'
import { JsonBlock } from '../../../engine/constructs/json-block'
import { humanise } from '../../../engine/format'
import { definitionLabels } from '../../../engine/labels'
import { Section } from '../../../engine/pages/run-states'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { useOfficialPacks } from '../engine-projects-api'
import { isOfficialPack, useEngineProject } from './engine-project-access'
import { pipelinesState } from './engine-section-pages'

const formatLabels: Record<PipelineDefinition['artifacts'][number]['format'], string> = { json: 'JSON', markdown: 'Markdown' }

function Stages({ definition }: { definition: PipelineDefinition }) {
  return (
    <ol className="flex list-decimal flex-col gap-1 pl-5 text-sm">
      {definition.stages.map((stage) => (
        <li key={stage.id}>
          <span className="font-medium">{stage.title}</span>
          <span className="text-muted-foreground"> · {humanise(stage.kind)}</span>
        </li>
      ))}
    </ol>
  )
}

function Gates({ definition }: { definition: PipelineDefinition }) {
  const labels = definitionLabels(definition)
  const gated = definition.stages.filter((s) => s.gate)
  if (gated.length === 0) {
    return <p className="text-sm text-muted-foreground">This pipeline has no gates.</p>
  }
  return (
    <ul className="flex flex-col gap-3 text-sm">
      {gated.map((stage) => (
        <li key={stage.id} className="flex flex-col gap-1">
          <span className="font-medium">{humanise(stage.gate?.type ?? '')}</span>
          <span className="text-muted-foreground">
            After {stage.title}
            {stage.gate?.approves ? ` · approves ${labels.artifact(stage.gate.approves)}` : ''}
          </span>
          {stage.gate?.description ? <GateDescription text={stage.gate.description} /> : <p className="text-muted-foreground">No description.</p>}
        </li>
      ))}
    </ul>
  )
}

function ArtifactSchemas({ definition }: { definition: PipelineDefinition }) {
  return (
    <ul className="flex flex-col gap-3 text-sm">
      {definition.artifacts.map((artifact) => (
        <li key={artifact.key} className="flex min-w-0 flex-col gap-1">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{artifact.title}</span>
            <code className="font-mono text-xs text-muted-foreground">{artifact.key}</code>
            <Badge>{formatLabels[artifact.format]}</Badge>
            {artifact.scope === 'project' && <Badge tone="info">Project artifact</Badge>}
            {artifact.input && <Badge tone="info">Input</Badge>}
          </div>
          {artifact.schema != null && (
            <details>
              <summary className="cursor-pointer text-muted-foreground">Schema</summary>
              <div className="mt-2">
                <JsonBlock label={`${artifact.title} schema`} text={JSON.stringify(artifact.schema)} />
              </div>
            </details>
          )}
        </li>
      ))}
    </ul>
  )
}

/**
 * FR-569: a role card per agent the pipeline runs, from its definition: stages, reads, writes, the gates that check it
 * and its handoffs. The API returns no purpose, model or tools for an official pack's agents, so the cards leave those
 * rows out (logged for 1.1.0).
 */
function Agents({ definition }: { definition: PipelineDefinition }) {
  const roles = rolesFromDefinitions([definition])
  if (roles.length === 0) {
    return <p className="text-sm text-muted-foreground">This pipeline runs no agents.</p>
  }
  return (
    <RoleCardGrid label={`${definition.title} agents`}>
      {roles.map((role) => (
        <RoleCardItem key={role.key}>
          <RoleCard role={role} headingLevel={5} />
        </RoleCardItem>
      ))}
    </RoleCardGrid>
  )
}

function PipelineCard({ definition }: { definition: PipelineDefinition }) {
  const id = `pack-pipeline-${definition.pipelineId}`
  return (
    <Section id={id} title={definition.title}>
      <p className="mb-4 text-sm text-muted-foreground">
        Version {definition.version} · <span className="font-mono">{definition.hash.slice(0, 12)}</span>
      </p>
      {/* FR-451: the pipeline's read-only graph (its current hash, no run), above its stage list. */}
      <div className="mb-6">
        <DefinitionGraphView pipelineId={definition.pipelineId} hash={definition.hash} title={definition.title} />
      </div>
      <section aria-labelledby={`${id}-agents`} className="mb-6 min-w-0">
        <h4 id={`${id}-agents`} className="label mb-2 text-muted-foreground">
          Agents
        </h4>
        <Agents definition={definition} />
      </section>
      <div className="grid gap-6 lg:grid-cols-3">
        <section aria-labelledby={`${id}-stages`} className="min-w-0">
          <h4 id={`${id}-stages`} className="label mb-2 text-muted-foreground">
            Stages
          </h4>
          <Stages definition={definition} />
        </section>
        <section aria-labelledby={`${id}-gates`} className="min-w-0">
          <h4 id={`${id}-gates`} className="label mb-2 text-muted-foreground">
            Gates
          </h4>
          <Gates definition={definition} />
        </section>
        <section aria-labelledby={`${id}-artifacts`} className="min-w-0">
          <h4 id={`${id}-artifacts`} className="label mb-2 text-muted-foreground">
            Artifact schemas
          </h4>
          <ArtifactSchemas definition={definition} />
        </section>
      </div>
    </Section>
  )
}

/**
 * /engine/:id/pack (FR-451): an official pack, read-only: its title and pipelines from the catalogue (`GET /api/packs`),
 * each pipeline with its stages, gate descriptions and artifact schemas from its registered definition. A project
 * without an official pack has no pack page.
 */
export function EnginePackPage() {
  const { project } = useEngineProject()
  useDocumentTitle(`Pack · ${project.name}`)
  const official = isOfficialPack(project)
  const packs = useOfficialPacks()
  const pipelines = useScopedPipelines()
  const entry = packs.data?.find((p) => p.slug === project.pack?.slug)
  // The catalogue's pipelines, in its order, with the registered summary that pins each definition's hash.
  const summaries = (entry?.pipelines ?? []).flatMap((p) => pipelines.data?.filter((s) => s.id === p.id) ?? [])
  const definitions = usePipelineDefinitions(summaries)

  if (!official) {
    return (
      <EmptyState
        variant="no_data"
        headingLevel={2}
        title="No pack page"
        description="Only projects created from an official pack have a pack page."
      />
    )
  }

  let body = pipelinesState(pipelines)
  if (body === null) {
    if (packs.isPending) {
      body = <LoadingState label="Loading the pack…" />
    } else if (packs.isError) {
      body = <ErrorState error={packs.error} onRetry={() => void packs.refetch()} title="The pack couldn't load" />
    } else if (summaries.length === 0) {
      body = <EmptyState variant="no_data" headingLevel={3} title="No pipelines" description="This pack registers no pipelines." />
    } else if (definitions.isPending) {
      body = <LoadingState label="Loading the pipelines…" />
    } else {
      body = (
        <>
          {definitions.isError && (
            <ErrorState error={definitions.error} onRetry={definitions.refetch} title="Some pipeline definitions couldn't load" />
          )}
          {definitions.definitions.map((d) => (
            <PipelineCard key={d.pipelineId} definition={d} />
          ))}
        </>
      )
    }
  }

  return (
    <section aria-labelledby="engine-pack-title" className="flex flex-col gap-4">
      <div>
        <h2 id="engine-pack-title" className="text-xl">
          {entry?.title ?? project.pack?.title ?? 'Pack'}
        </h2>
        <p className="mt-1 text-sm text-muted-foreground">An official pack. Its pipelines, gates and artifact schemas are read-only.</p>
      </div>
      {body}
    </section>
  )
}
