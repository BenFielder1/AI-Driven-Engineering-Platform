import { useRef, useState, type ReactNode } from 'react'
import { toast } from 'sonner'

import type { Schemas } from '../../api/client'
import { GateCard } from '../../components/shared/gate-card'
import { StatusWord } from '../../components/shared/status-badge'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { gateCardId, useGateCardFromHash } from '../../engine/components/gate-anchor'
import { EscalationDialog, GateCommentDialog } from '../gates/gate-dialogs'
import { useGates, type Gate } from '../gates/gates-api'
import { BuildGateWhy } from '../artifacts/build-artifact-why'
import { buildGateConsequences } from '../gates/gate-effects'
import { GateStepRef } from '../gates/pending-gates-panel'
import { artifactTypeLabels, escalationReasonLabels, gateTypeLabels } from '../projects/labels'
import { Link } from '../../lib/navigation'
import { useProjectAccess } from '../projects/project-context'
import { gateStatus } from '../../lib/status'
import { RelativeTime } from '../projects/relative-time'
import { StageSection } from './stage-section'

type GateType = Schemas['GateType']
type OpenDialog = { kind: 'approve' | 'reject' | 'escalation'; gate: Gate } | null

/** FR-567: the gated artefact version, linking to that version's page. */
function gatedArtifact(projectId: string, gate: Gate): ReactNode {
  if (!gate.artifactType) {
    return undefined
  }
  const label = `${artifactTypeLabels[gate.artifactType]}${gate.artifactVersion === null ? '' : ` v${String(gate.artifactVersion)}`}`
  return (
    <Link
      to="/build/$projectId/artifacts/$type"
      params={{ projectId, type: gate.artifactType }}
      search={gate.artifactVersion === null ? {} : { version: gate.artifactVersion }}
      className="font-medium text-primary underline"
    >
      {label}
    </Link>
  )
}

/** Decided gates shown per stage (the overview keeps the full history). */
const RECENT_DECIDED = 5

/**
 * FR-55, FR-567: the stage's gates of the release version on screen as gate cards (what is decided, what each choice
 * does by the lifecycle's rules, the Why panel; decided ones say who decided, when and the comment), decided in place: pending ones first with Approve/Reject
 * (escalations: Decide) for Owners, then the most recent decided ones, each with its release version. A gate belongs to
 * the release version it was created in (`GateDto.releaseVersionId`); a past version (FR-62) lists its gates read-only.
 */
export function StageGates({
  types,
  filter,
  pendingDetails,
}: {
  types: readonly GateType[]
  filter?: (gate: Gate) => boolean
  /** Extra context on a pending gate's card (e.g. merge readiness on the pre-release gate, FR-84). */
  pendingDetails?: (gate: Gate) => ReactNode
}) {
  const { project, can, readOnly, view } = useProjectAccess()
  // The API scopes the list to the release version on screen (FR-62).
  const gates = useGates(project.id, view.version?.id)
  const [dialog, setDialog] = useState<OpenDialog>(null)
  const headingRef = useRef<HTMLParagraphElement>(null)
  // FR-572: a Build activity receipt links here with `#gate-card-<id>`; once the gates load, open that card.
  useGateCardFromHash(gates.isSuccess)
  if (types.length === 0) {
    return null
  }
  const canDecide = can('decideGates')
  const versionOf = (gate: Gate) => view.versions.find((v) => v.id === gate.releaseVersionId)
  const mine = (gates.data ?? []).filter((g) => types.includes(g.type) && (filter?.(g) ?? true))
  const pending = mine.filter((g) => g.status === 'pending')
  const decided = mine.filter((g) => g.status !== 'pending').slice(0, RECENT_DECIDED)

  const onDecided = (message: string) => {
    setDialog(null)
    toast.success(message)
    headingRef.current?.focus()
  }

  let body
  if (gates.isPending) {
    body = <LoadingState label="Loading gates…" />
  } else if (gates.isError) {
    body = <ErrorState error={gates.error} title="The gates couldn't load" onRetry={() => void gates.refetch()} />
  } else if (mine.length === 0) {
    body = <p className="text-sm text-muted-foreground">No gates for this stage yet.</p>
  } else {
    body = (
      <>
        {pending.length > 0 && (
          <ul aria-label="Pending stage gates" className="divide-y divide-border/60">
            {pending.map((gate) => {
              const title = gateTypeLabels[gate.type]
              const titleId = `stage-gate-${gate.id}`
              return (
                <GateCard
                  key={gate.id}
                  titleId={titleId}
                  anchorId={gateCardId(gate.id)}
                  title={title}
                  className="py-3"
                  badges={
                    <>
                      {/* FR-565: "Waiting for you" when this viewer decides gates here (Owners). */}
                      <StatusWord status={gateStatus(gate.status, canDecide)} />
                      {gate.overdue && <Badge tone="warning">Overdue</Badge>}
                    </>
                  }
                  decides={gatedArtifact(project.id, gate)}
                  facts={
                    <>
                      <dt className="text-muted-foreground">Created</dt>
                      <dd>
                        <RelativeTime iso={gate.createdAt} />
                      </dd>
                    </>
                  }
                  description={
                    <div className="flex flex-col gap-1">
                      <GateStepRef projectId={project.id} gate={gate} />
                      {gate.escalationReason && <span>Reason: {escalationReasonLabels[gate.escalationReason]}</span>}
                      {gate.reason && <span className="text-muted-foreground">{gate.reason}</span>}
                      {pendingDetails?.(gate)}
                    </div>
                  }
                  consequences={buildGateConsequences(gate)}
                  why={<BuildGateWhy projectId={project.id} gate={gate} label={title} />}
                  actions={
                    canDecide ? (
                      gate.type === 'escalation' ? (
                        <Button
                          aria-describedby={titleId}
                          onClick={() => {
                            setDialog({ kind: 'escalation', gate })
                          }}
                        >
                          Decide
                        </Button>
                      ) : (
                        <>
                          <Button
                            aria-describedby={titleId}
                            onClick={() => {
                              setDialog({ kind: 'approve', gate })
                            }}
                          >
                            Approve
                          </Button>
                          <Button
                            variant="danger"
                            aria-describedby={titleId}
                            onClick={() => {
                              setDialog({ kind: 'reject', gate })
                            }}
                          >
                            Reject
                          </Button>
                        </>
                      )
                    ) : (
                      <p className="text-sm text-muted-foreground">
                        {readOnly ? 'This release version is read-only.' : 'Only project Owners can decide gates.'}
                      </p>
                    )
                  }
                />
              )
            })}
          </ul>
        )}
        {decided.length > 0 && (
          <ul aria-label="Decided stage gates" className="flex flex-col divide-y divide-border/60">
            {decided.map((gate) => {
              const title = gateTypeLabels[gate.type]
              return (
                <GateCard
                  key={gate.id}
                  titleId={`stage-gate-${gate.id}`}
                  anchorId={gateCardId(gate.id)}
                  title={title}
                  headingLevel={4}
                  className="py-2"
                  badges={
                    <>
                      <StatusWord status={gateStatus(gate.status)} />
                      {versionOf(gate) && (
                        <span className="font-mono text-xs text-muted-foreground" data-testid="gate-release-version">
                          {versionOf(gate)?.version}
                        </span>
                      )}
                    </>
                  }
                  decides={gatedArtifact(project.id, gate)}
                  decision={{
                    by: gate.decidedBy ? gate.decidedBy.name : 'Tevrin',
                    at: gate.decidedAt ?? gate.createdAt,
                    comment: gate.comment,
                  }}
                  why={<BuildGateWhy projectId={project.id} gate={gate} label={title} />}
                />
              )
            })}
          </ul>
        )}
      </>
    )
  }

  return (
    <StageSection id="stage-gates" title="Gates">
      <p ref={headingRef} tabIndex={-1} className="sr-only">
        Gates of this stage
      </p>
      {body}
      {dialog?.kind === 'escalation' && (
        <EscalationDialog
          projectId={project.id}
          gate={dialog.gate}
          currentCheckpoint={project.checkpoint}
          onClose={() => {
            setDialog(null)
          }}
          onDecided={onDecided}
          fallbackFocusRef={headingRef}
        />
      )}
      {(dialog?.kind === 'approve' || dialog?.kind === 'reject') && dialog.gate.type !== 'escalation' && (
        <GateCommentDialog
          projectId={project.id}
          gate={{ ...dialog.gate, type: dialog.gate.type }}
          action={dialog.kind}
          onClose={() => {
            setDialog(null)
          }}
          onDecided={onDecided}
          fallbackFocusRef={headingRef}
        />
      )}
    </StageSection>
  )
}
