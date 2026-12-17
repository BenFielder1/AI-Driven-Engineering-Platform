import { GateCard } from '../../components/shared/gate-card'
import { SkeletonTable } from '../../components/shared/skeletons'
import { StatusWord } from '../../components/shared/status-badge'
import { ErrorState } from '../../components/ui/states'
import { usePipelineDefinition, usePipelineRun } from '../../engine/api/hooks'
import { PipelineScopeContext } from '../../engine/api/scope-context'
import type { GateInboxItem } from '../../engine/api/types'
import { gateCardId } from '../../engine/components/gate-anchor'
import { gatedArtifactLabel } from '../../engine/components/run-gates'
import { RunStatusBadge } from '../../engine/components/run-summary'
import { useGateConsequences } from '../../engine/components/use-gate-consequences'
import { formatAge } from '../../engine/format'
import { definitionLabels } from '../../engine/labels'
import { formatDateTime, formatNumber } from '../../lib/format'
import { Link } from '../../lib/navigation'
import { gateStatus } from '../../lib/status'
import { gateInboxLinks, sdlcDecisionCopy } from '../gates/gate-inbox-page'
import { useLatestRuns } from './home-api'
import { HomePanel, viewAllClass } from './home-panel'
import { useWaitingForYou, WAITING_SHOWN } from './waiting-api'

/** FR-566: the copy when nothing waits for the viewer (FR-573 uses it on /gates too). */
export const NOTHING_WAITING_COPY = 'Nothing needs you right now'

const links = gateInboxLinks()

/**
 * FR-567: what a waiting row needs from the gate's pinned definition: the stage title, the gated artefact, and Approve's
 * consequence from the definition graph. The run and definition are the queries the row already made (FR-566); the
 * graph is fetched once per pinned definition (cached for good, and shared with the gate inbox and the run graph).
 */
function useGateContext(item: GateInboxItem) {
  const run = usePipelineRun(item.gate.runId)
  const hash = run.data?.definitionHash
  const definition = usePipelineDefinition(item.pipelineId, hash)
  // SDLC stage gates read by the lifecycle's rules, as on /gates.
  const consequences = useGateConsequences(item.gate, item.pipelineId, hash, sdlcDecisionCopy(item))
  return {
    stage: definitionLabels(definition.data).stage(item.gate.stageId),
    decides: gatedArtifactLabel(item.gate, definition.data),
    // Home's compact card states Approve's consequence only (a variant pick's "Pick" is its approve).
    approve: consequences?.filter((c) => c.action === 'Approve' || c.action === 'Pick') ?? null,
  }
}

/**
 * FR-567, D-1.0.0-102: the link from Home's compact card to the full card (Reject's consequence, the Why panel and the
 * actions): the gate's card on its run page for an engine project, else its card in the gate inbox.
 */
function FullCardLink({ item }: { item: GateInboxItem }) {
  const { gate } = item
  const className = 'text-sm font-medium text-primary underline underline-offset-2'
  const label = `Open the full gate card for ${gate.title}`
  return item.projectKind === 'engine' ? (
    <Link to="/engine/$id/runs/$runId" params={{ id: gate.projectId, runId: gate.runId }} hash={gateCardId(gate.id)} className={className} aria-label={label}>
      Open the full card
    </Link>
  ) : (
    <Link to="/gates" hash={gateCardId(gate.id)} className={className} aria-label={label}>
      Open the full card
    </Link>
  )
}

/** FR-566, FR-567: one row as Home's compact gate card: what is decided, Approve's consequence, where and how long. */
function WaitingRow({ item }: { item: GateInboxItem }) {
  const { stage, decides, approve } = useGateContext(item)
  const { gate } = item
  return (
    <GateCard
      compact
      titleId={`waiting-${gate.id}`}
      title={<span className="break-words">{gate.title}</span>}
      testId="waiting-item"
      className="p-3 first:pt-3 last:pb-3"
      badges={<StatusWord status={gateStatus(gate.status, true)} />}
      decides={decides ? <span className="font-medium">{decides}</span> : undefined}
      facts={
        <>
          <dt className="text-muted-foreground">Project</dt>
          <dd className="min-w-0 break-words">{item.projectName}</dd>
          <dt className="text-muted-foreground">Run</dt>
          <dd className="min-w-0 break-words">{links.run(item, item.pipelineTitle) ?? item.pipelineTitle}</dd>
          <dt className="text-muted-foreground">Stage</dt>
          <dd className="min-w-0 break-words">{stage}</dd>
        </>
      }
      consequences={approve}
      actions={
        <div className="flex flex-col items-start gap-1 sm:items-end">
          <p className="text-sm text-muted-foreground">
            Waiting{' '}
            <time dateTime={gate.createdAt} title={formatDateTime(gate.createdAt)}>
              {formatAge(gate.createdAt)}
            </time>
          </p>
          <FullCardLink item={item} />
        </div>
      }
    />
  )
}

/** FR-566: with nothing waiting, the latest runs of the recent engine projects. */
function LatestRuns() {
  const latest = useLatestRuns()
  if (latest.isPending) {
    return <SkeletonTable rows={3} columns={3} />
  }
  if (latest.isError) {
    return <ErrorState error={latest.error} onRetry={latest.refetch} title="The latest runs couldn't load" />
  }
  const runs = latest.data ?? []
  if (runs.length === 0) {
    return null
  }
  return (
    <div className="flex flex-col gap-2">
      <h3 className="label text-muted-foreground">Latest runs</h3>
      <ul aria-label="Latest runs" className="divide-y divide-border overflow-hidden rounded-xl border border-border">
        {runs.map(({ run, projectName }) => (
          <li key={run.id} className="flex flex-wrap items-center justify-between gap-2 p-3 text-sm">
            <span className="min-w-0">
              <Link
                to="/engine/$id/runs/$runId"
                params={{ id: run.projectId, runId: run.id }}
                className="font-medium break-words text-primary underline-offset-4 hover:underline"
              >
                {run.pipelineTitle}
                <span className="sr-only"> in {projectName}</span>
              </Link>
              <span className="block text-muted-foreground">
                {projectName} · started{' '}
                <time dateTime={run.startedAt} title={formatDateTime(run.startedAt)}>
                  {formatAge(run.startedAt)}
                </time>
              </span>
            </span>
            <RunStatusBadge status={run.status} />
          </li>
        ))}
      </ul>
    </div>
  )
}

/**
 * FR-566: Home's first section. The gates the viewer can act on across their projects (`inboxCanAct`), oldest first,
 * at most five, each with its project, run, stage and waiting time, and a link to /gates. With none: "Nothing needs you
 * right now" and the latest runs. Pending inputs aren't in the gate inbox data, so only gates show (logged for 1.1.0).
 */
export function WaitingForYou() {
  const waiting = useWaitingForYou()
  const count = waiting.data?.count ?? 0
  const more = Math.max(0, count - WAITING_SHOWN)
  return (
    <HomePanel
      title="Waiting for you"
      viewAll={
        <Link to="/gates" className={viewAllClass} aria-label="Open the gate inbox">
          Gate inbox
        </Link>
      }
    >
      {waiting.isPending && <SkeletonTable rows={2} columns={3} />}
      {waiting.isError && <ErrorState error={waiting.error} onRetry={() => void waiting.refetch()} title="What's waiting for you couldn't load" />}
      {waiting.isSuccess && waiting.data.items.length === 0 && (
        <>
          <p className="text-sm text-muted-foreground" data-testid="nothing-waiting">
            {NOTHING_WAITING_COPY}.
          </p>
          <LatestRuns />
        </>
      )}
      {waiting.isSuccess && waiting.data.items.length > 0 && (
        <>
          <ul aria-label="Waiting for you" className="divide-y divide-border overflow-hidden rounded-xl border border-border">
            {waiting.data.items.map((item) => (
              <PipelineScopeContext.Provider
                key={item.gate.id}
                value={{ scope: null, projectId: item.projectKind === 'engine' ? item.gate.projectId : null }}
              >
                <WaitingRow item={item} />
              </PipelineScopeContext.Provider>
            ))}
          </ul>
          {more > 0 && (
            <p className="text-sm text-muted-foreground">
              And {formatNumber(more)} more in the <Link to="/gates" className="font-medium text-primary underline">gate inbox</Link>.
            </p>
          )}
        </>
      )}
    </HomePanel>
  )
}
