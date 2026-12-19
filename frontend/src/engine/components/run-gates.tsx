import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { GateCard } from '../../components/shared/gate-card'
import { StatusWord } from '../../components/shared/status-badge'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { gateStatus } from '../../lib/status'
import { useRunGates } from '../api/hooks'
import type { PipelineDefinition, RunGate } from '../api/types'
import { GatePayloadView, knownPayload, PAYLOAD_KINDS, payloadKindLabel } from '../constructs/gate-payload'
import { definitionLabels } from '../labels'
import { Section } from '../pages/run-states'
import { canDecideGates, canStartRuns, type PipelineAccess } from '../run-control/access'
import { useArtifactFocus } from './artifact-focus'
import { GateDecision } from './gate-decision'
import { GateDescription } from './gate-description'
import { gateCardId, useGateCardFromHash } from './gate-anchor'
import { EngineGateWhy } from './run-why-panel'
import { useGateConsequences } from './use-gate-consequences'
import { DateTime } from '../../components/shared/date-time'

/** Shown instead of the decide controls to members who may not decide (SPEC §2: Owners decide gates). */
export const CANNOT_DECIDE_ON_RUN = 'Only project Owners decide gates.'

/** A gate this page can approve or reject: a stage gate of the definition, or an engine payload gate (FR-364). */
export function decidableOnRun(gate: RunGate, definition: PipelineDefinition | undefined): boolean {
  return (definition?.stages.some((s) => s.gate?.type === gate.type) ?? false) || knownPayload(gate) !== null
}

/**
 * FR-565, §4.127 "can act" on a run page: the viewer may decide one of its pending gates here (waiting on a gate), or
 * submit the input it waits for (`inputCanAct`, from the Submit input rule).
 */
export function runCanAct(
  run: { status: string },
  gates: readonly RunGate[] | undefined,
  definition: PipelineDefinition | undefined,
  access: PipelineAccess,
  inputCanAct: boolean,
): boolean {
  if (run.status === 'waiting_on_input') {
    return inputCanAct
  }
  if (run.status !== 'waiting_on_gate' || !canDecideGates(access)) {
    return false
  }
  return (gates ?? []).some((g) => g.status === 'pending' && decidableOnRun(g, definition))
}

/**
 * FR-565, §4.127 "can act" in a run list, which has no per-run gates or definition: the project-level rule behind
 * `runCanAct`. Waiting on a gate: the viewer may decide gates (Owner); waiting on input: the viewer may start runs and
 * so submit input (Contributor and up, the Submit input rule).
 */
export function listRunCanAct(status: string, access: PipelineAccess): boolean {
  return status === 'waiting_on_gate' ? canDecideGates(access) : status === 'waiting_on_input' ? canStartRuns(access) : false
}

type Open = { gate: RunGate; action: 'approve' | 'reject'; choice?: string } | null

/** "Report v2", from the definition's artefact title. */
export function gatedArtifactLabel(gate: RunGate, definition: PipelineDefinition | undefined): string | null {
  if (!gate.artifactKey) {
    return null
  }
  return `${definitionLabels(definition).artifact(gate.artifactKey)}${gate.artifactVersion === null ? '' : ` v${String(gate.artifactVersion)}`}`
}

/** FR-567: the gated artefact, opening it in the run's Artifacts section when the page has one. */
function DecidesOn({ gate, definition }: { gate: RunGate; definition: PipelineDefinition | undefined }) {
  const focus = useArtifactFocus()
  const label = gatedArtifactLabel(gate, definition)
  if (!label) {
    return null
  }
  const open = focus.openArtifact
  const { artifactKey, artifactVersion } = gate
  return open && artifactKey && artifactVersion !== null ? (
    <button
      type="button"
      className="font-medium text-primary underline"
      onClick={() => {
        open(artifactKey, artifactVersion)
      }}
    >
      {label}
    </button>
  ) : (
    <span className="font-medium">{label}</span>
  )
}

function PendingRunGate({
  gate,
  definition,
  labels,
  access,
  onOpen,
}: {
  gate: RunGate
  definition: PipelineDefinition | undefined
  labels: ReturnType<typeof definitionLabels>
  access: PipelineAccess
  onOpen: (open: NonNullable<Open>) => void
}) {
  const titleId = `run-gate-${gate.id}`
  const payload = knownPayload(gate)
  const picks = payload?.kind === PAYLOAD_KINDS.variantSelect
  const decider = canDecideGates(access)
  const decidable = decider && decidableOnRun(gate, definition)
  const kind = payloadKindLabel(gate)
  const title = labels.gate(gate.id, gate.type)
  const consequences = useGateConsequences(gate, definition?.pipelineId, definition?.hash)
  return (
    <GateCard
      titleId={titleId}
      title={title}
      headingLevel={4}
      testId="run-gate"
      anchorId={gateCardId(gate.id)}
      className="py-3"
      badges={
        <>
          {/* FR-565: "Waiting for you" only when this viewer can decide it here. */}
          <StatusWord status={gateStatus(gate.status, decidable)} />
          {kind && <Badge tone="info">{kind}</Badge>}
          {gate.overdue && <Badge tone="warning">Overdue</Badge>}
        </>
      }
      decides={gate.artifactKey ? <DecidesOn gate={gate} definition={definition} /> : undefined}
      description={gate.description ? <GateDescription text={gate.description} /> : undefined}
      facts={
        <>
          <dt className="text-muted-foreground">Waiting since</dt>
          <dd>
            <DateTime iso={gate.createdAt} />
          </dd>
        </>
      }
      consequences={consequences}
      payload={
        payload && (
          <GatePayloadView
            gate={gate}
            definition={definition}
            onPick={
              decidable && picks
                ? (choice) => {
                    onOpen({ gate, action: 'approve', choice })
                  }
                : undefined
            }
          />
        )
      }
      why={<EngineGateWhy gate={gate} definition={definition} label={title} />}
      actions={
        !decider ? (
          <p className="max-w-56 text-sm text-muted-foreground">{CANNOT_DECIDE_ON_RUN}</p>
        ) : !decidable ? (
          <p className="max-w-56 text-sm text-muted-foreground">This gate is decided from the gate inbox.</p>
        ) : (
          <>
            {!picks && (
              <Button
                aria-describedby={titleId}
                onClick={() => {
                  onOpen({ gate, action: 'approve' })
                }}
              >
                Approve
              </Button>
            )}
            <Button
              variant="danger"
              aria-describedby={titleId}
              onClick={() => {
                onOpen({ gate, action: 'reject' })
              }}
            >
              Reject
            </Button>
          </>
        )
      }
    />
  )
}

/**
 * FR-446, FR-567: the run's pending gates on its own page as gate cards: what is decided (the artefact and version),
 * what each choice does (from the definition graph), the Why panel, and the decide controls for an Owner (approve,
 * reject, or a variant pick, each through the inbox's confirming dialog). Viewers and Contributors see the card without
 * a decide control. Renders nothing while no gate is pending.
 */
export function RunGates({
  runId,
  definition,
  access,
  projectKind = 'engine',
}: {
  runId: string
  definition: PipelineDefinition | undefined
  access: PipelineAccess
  /** FR-610: the run's project kind, for a refused decision's links (an app workspace is `other`). */
  projectKind?: 'build' | 'engine' | 'other'
}) {
  const gates = useRunGates(runId)
  const [open, setOpen] = useState<Open>(null)
  const listRef = useRef<HTMLUListElement>(null)
  // FR-567: Home's "Open the full gate card" links here with `#gate-card-<id>`.
  useGateCardFromHash(gates.isSuccess)
  const pending = (gates.data ?? []).filter((g) => g.status === 'pending')
  if (pending.length === 0) {
    return null
  }
  const labels = definitionLabels(definition, gates.data)

  return (
    <Section id="pipeline-gates" title="Pending gates">
      <ul ref={listRef} tabIndex={-1} aria-label="Pending gates" className="flex flex-col divide-y divide-border/60 focus:outline-none">
        {pending.map((gate) => (
          <PendingRunGate key={gate.id} gate={gate} definition={definition} labels={labels} access={access} onOpen={setOpen} />
        ))}
      </ul>
      {open && (
        <GateDecision
          gate={open.gate}
          action={open.action}
          choice={open.choice}
          definition={definition}
          gateLabel={labels.gate(open.gate.id, open.gate.type)}
          projectKind={projectKind}
          fallbackFocusRef={listRef}
          onClose={() => {
            setOpen(null)
          }}
          onDecided={(message) => {
            setOpen(null)
            toast.success(message)
          }}
        />
      )}
    </Section>
  )
}

/**
 * FR-567: who decided a run's gate. An app's decision names its actor and label; a member's, "you" when it was the
 * viewer (the gate DTO carries only the user id, logged for 1.1.0), else "a project member".
 */
export function decidedByText(gate: RunGate, userId: string | null): string {
  if (gate.decidedByActor) {
    return gate.decidedByLabel ? `${gate.decidedByActor} for ${gate.decidedByLabel}` : gate.decidedByActor
  }
  if (gate.decidedByUserId && gate.decidedByUserId === userId) {
    return 'you'
  }
  return gate.decidedByUserId ? 'a project member' : 'Tevrin'
}

/**
 * FR-567: the run's decided gates (approved or rejected) as cards with who decided, when and the comment, newest first.
 * A cancelled gate wasn't decided (it ended with its run), so it isn't listed. Renders nothing until one is decided.
 */
export function RunDecidedGates({ runId, definition, access }: { runId: string; definition: PipelineDefinition | undefined; access: PipelineAccess }) {
  const gates = useRunGates(runId)
  const decided = (gates.data ?? [])
    .filter((g) => g.status === 'approved' || g.status === 'rejected')
    .sort((a, b) => (b.decidedAt ?? '').localeCompare(a.decidedAt ?? ''))
  if (decided.length === 0) {
    return null
  }
  const labels = definitionLabels(definition, gates.data)
  return (
    <Section id="pipeline-decided-gates" title="Decided gates">
      <ul aria-label="Decided gates" className="flex flex-col divide-y divide-border/60">
        {decided.map((gate) => {
          const title = labels.gate(gate.id, gate.type)
          return (
            <GateCard
              key={gate.id}
              titleId={`run-decided-gate-${gate.id}`}
              title={title}
              headingLevel={4}
              testId="run-decided-gate"
              anchorId={gateCardId(gate.id)}
              className="py-3"
              badges={<StatusWord status={gateStatus(gate.status)} />}
              decides={gate.artifactKey ? <DecidesOn gate={gate} definition={definition} /> : undefined}
              decision={{ by: decidedByText(gate, access.userId), at: gate.decidedAt, comment: gate.comment }}
              why={<EngineGateWhy gate={gate} definition={definition} label={title} />}
            />
          )
        })}
      </ul>
    </Section>
  )
}
