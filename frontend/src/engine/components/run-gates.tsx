import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { StatusWord } from '../../components/shared/status-badge'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { formatDateTime } from '../../lib/format'
import { gateStatus } from '../../lib/status'
import { useRunGates } from '../api/hooks'
import type { PipelineDefinition, RunGate } from '../api/types'
import { GatePayloadView, knownPayload, PAYLOAD_KINDS, payloadKindLabel } from '../constructs/gate-payload'
import { definitionLabels } from '../labels'
import { Section } from '../pages/run-states'
import { canDecideGates, canStartRuns, type PipelineAccess } from '../run-control/access'
import { GateDecision } from './gate-decision'
import { GateDescription } from './gate-description'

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

/**
 * FR-446: the run's pending gates on its own page, each with its description and payload, decided here by an Owner
 * (approve, reject, or a variant pick) with the inbox's dialog. Viewers and Contributors see the gate without a decide
 * control. Renders nothing while no gate is pending; decided gates are on the timeline.
 */
export function RunGates({ runId, definition, access }: { runId: string; definition: PipelineDefinition | undefined; access: PipelineAccess }) {
  const gates = useRunGates(runId)
  const [open, setOpen] = useState<Open>(null)
  const listRef = useRef<HTMLUListElement>(null)
  const pending = (gates.data ?? []).filter((g) => g.status === 'pending')
  if (pending.length === 0) {
    return null
  }
  const labels = definitionLabels(definition, gates.data)
  const decider = canDecideGates(access)

  return (
    <Section id="pipeline-gates" title="Pending gates">
      <ul ref={listRef} tabIndex={-1} aria-label="Pending gates" className="flex flex-col divide-y divide-border/60 focus:outline-none">
        {pending.map((gate) => {
          const titleId = `run-gate-${gate.id}`
          const payload = knownPayload(gate)
          const picks = payload?.kind === PAYLOAD_KINDS.variantSelect
          const decidable = decider && decidableOnRun(gate, definition)
          const kind = payloadKindLabel(gate)
          return (
            <li
              key={gate.id}
              aria-labelledby={titleId}
              data-testid="run-gate"
              className="flex flex-col gap-3 py-3 first:pt-0 last:pb-0 sm:flex-row sm:items-start sm:justify-between"
            >
              <div className="flex min-w-0 flex-col gap-1 text-sm">
                <div className="flex flex-wrap items-center gap-2">
                  <h4 id={titleId} className="text-sm font-semibold">
                    {labels.gate(gate.id, gate.type)}
                  </h4>
                  {/* FR-565: "Waiting for you" only when this viewer can decide it here. */}
                  <StatusWord status={gateStatus(gate.status, decidable)} />
                  {kind && <Badge tone="info">{kind}</Badge>}
                  {gate.overdue && <Badge tone="warning">Overdue</Badge>}
                </div>
                {gate.description && <GateDescription text={gate.description} />}
                {gate.artifactKey && (
                  <p className="text-muted-foreground">
                    Approves {labels.artifact(gate.artifactKey)}
                    {gate.artifactVersion === null ? '' : ` v${String(gate.artifactVersion)}`}
                  </p>
                )}
                <p className="text-muted-foreground">
                  Waiting since <time dateTime={gate.createdAt}>{formatDateTime(gate.createdAt)}</time>
                </p>
                {payload && (
                  <div className="mt-2">
                    <GatePayloadView
                      gate={gate}
                      definition={definition}
                      onPick={
                        decidable && picks
                          ? (choice) => {
                              setOpen({ gate, action: 'approve', choice })
                            }
                          : undefined
                      }
                    />
                  </div>
                )}
              </div>
              <div className="flex shrink-0 flex-wrap items-start gap-2 sm:justify-end">
                {!decider ? (
                  <p className="max-w-56 text-sm text-muted-foreground">{CANNOT_DECIDE_ON_RUN}</p>
                ) : !decidable ? (
                  <p className="max-w-56 text-sm text-muted-foreground">This gate is decided from the gate inbox.</p>
                ) : (
                  <>
                    {!picks && (
                      <Button
                        aria-describedby={titleId}
                        onClick={() => {
                          setOpen({ gate, action: 'approve' })
                        }}
                      >
                        Approve
                      </Button>
                    )}
                    <Button
                      variant="danger"
                      aria-describedby={titleId}
                      onClick={() => {
                        setOpen({ gate, action: 'reject' })
                      }}
                    >
                      Reject
                    </Button>
                  </>
                )}
              </div>
            </li>
          )
        })}
      </ul>
      {open && (
        <GateDecision
          gate={open.gate}
          action={open.action}
          choice={open.choice}
          definition={definition}
          gateLabel={labels.gate(open.gate.id, open.gate.type)}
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
