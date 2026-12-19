import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type RefObject } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { isLlmRefusal, LlmRefusal, type LlmRefusalProject } from '../../components/shared/llm-refusal'
import { ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { ModalDialog } from '../../components/ui/modal-dialog'
import { TextAreaField } from '../../components/ui/textarea-field'
import { FailureCallout } from '../../components/shared/failure-callout'
import { applyFieldErrors, errorMessage, nextStepFor } from '../../lib/errors'
import { useDecidePipelineGate } from '../api/gate-hooks'
import type { PipelineDefinition, RunGate } from '../api/types'
import { GatePayloadView } from '../constructs/gate-payload'
import { GateDescription } from './gate-description'

/** DecidePipelineGateRequest.comment maxLength (the API's limit, as the project gate endpoints). */
export const GATE_DECISION_COMMENT_MAX = 4000

/** FR-307: approve and reject both take an optional comment (as the project gates, 0.1.0 FR-13). */
export const gateDecisionSchema = z.object({
  comment: z
    .string()
    .max(GATE_DECISION_COMMENT_MAX, { error: `Comments are at most ${String(GATE_DECISION_COMMENT_MAX)} characters.` }),
})

type Values = z.infer<typeof gateDecisionSchema>

/** What approving or rejecting a gate does, when the host knows (it owns the pipeline's rules). */
export interface GateDecisionCopy {
  /** The gate's name in the dialog title and toast; the definition's title when absent. */
  label?: string
  approveEffect?: string
  rejectEffect?: string
}

/** The engine's own descriptions, for gates the host has no copy for. */
export const defaultGateEffects = {
  approve: 'The run continues past this gate.',
  reject: 'The run doesn’t pass this gate. Your feedback is recorded with the decision and given to the next attempt.',
} as const

export interface GateDecisionProps {
  gate: RunGate
  action: 'approve' | 'reject'
  /** The gate's title from its definition and run (FR-305). */
  gateLabel: string
  copy?: GateDecisionCopy
  onClose: () => void
  /** Called after the API accepted the decision, with a sentence for a toast. */
  onDecided: (message: string) => void
  fallbackFocusRef?: RefObject<HTMLElement | null>
  /** FR-364: the variant picked on a variant_select gate's card (approve only). */
  choice?: string | undefined
  /** The run's definition, for the payload's labels (FR-305). */
  definition?: PipelineDefinition | undefined
  /**
   * FR-610: the kind of the gate's project, for the links of a refusal for its agents' LLM (default `engine`; an app
   * workspace is `other`).
   */
  projectKind?: LlmRefusalProject['kind']
}

/**
 * FR-307 GateDecision: approve or reject one pipeline gate through the engine endpoints, with the project gate dialogs'
 * copy. Reject is a destructive confirmation (alertdialog, SPEC §7). Errors use the shared copy (`pipelineGateDecision`).
 *
 * FR-364: a gate with a payload shows it in the dialog too (the tool call or the exact external payload), so the
 * decider confirms what they saw; a variant pick says which variant is chosen. §7, FR-405: the gate's `description`
 * from its definition shows as plain text above it.
 */
export function GateDecision({ gate, action, gateLabel, copy, onClose, onDecided, fallbackFocusRef, choice, definition, projectKind = 'engine' }: GateDecisionProps) {
  const decide = useDecidePipelineGate()
  const [serverError, setServerError] = useState<{ message: string; step: string } | null>(null)
  /** FR-610: the decision would start agents whose provider has no usable connection, or whose model is retired. */
  const [refusal, setRefusal] = useState<unknown>(null)
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitted },
  } = useForm<Values>({ resolver: zodResolver(gateDecisionSchema), defaultValues: { comment: '' } })
  const approve = action === 'approve'
  const label = copy?.label ?? gateLabel
  const pick = approve && choice ? choice : null

  const onSubmit = handleSubmit(({ comment }) => {
    setServerError(null)
    setRefusal(null)
    const trimmed = comment.trim()
    decide.mutate(
      { runId: gate.runId, gateId: gate.id, action, comment: trimmed ? trimmed : null, ...(pick ? { choice: pick } : {}) },
      {
        onSuccess: () => {
          onDecided(pick ? `${pick} picked for ${label.toLowerCase()}.` : `${label} ${approve ? 'approved' : 'rejected'}.`)
        },
        onError: (error) => {
          if (isLlmRefusal(error)) {
            setRefusal(error)
            return
          }
          const unmatched = applyFieldErrors(error, setError, ['comment'])
          setServerError({
            message: unmatched.length > 0 ? unmatched.join(' ') : errorMessage(error, 'pipelineGateDecision'),
            step: nextStepFor(error),
          })
        },
      },
    )
  })

  const commentId = `pipeline-gate-${gate.id}-comment`
  return (
    <ModalDialog
      open
      role={approve ? 'dialog' : 'alertdialog'}
      title={pick ? `Pick ${pick} for ${label.toLowerCase()}?` : `${approve ? 'Approve' : 'Reject'} ${label.toLowerCase()}?`}
      description={
        pick
          ? `${pick} becomes the stage's output and the run continues.`
          : approve
            ? (copy?.approveEffect ?? defaultGateEffects.approve)
            : (copy?.rejectEffect ?? defaultGateEffects.reject)
      }
      busy={decide.isPending}
      fallbackFocusRef={fallbackFocusRef}
      onClose={onClose}
    >
      <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
        {/* FR-571: the refused decision in three parts; field errors stay in the summary that links to them. */}
        {serverError && (
          <FailureCallout
            role="alert"
            title={`We couldn't ${action} the gate`}
            happened={serverError.message}
            did="Your decision wasn’t recorded."
            canDo={serverError.step}
          />
        )}
        <LlmRefusal
          error={refusal}
          project={{ id: gate.projectId, kind: projectKind }}
          title={`We couldn't ${action} the gate`}
          did="Your decision wasn’t recorded."
        />
        <ErrorSummary
          title={`We couldn't ${action} the gate`}
          errors={isSubmitted ? fieldErrorSummary(errors, { comment: commentId }) : []}
        />
        {gate.description && <GateDescription text={gate.description} />}
        <GatePayloadView gate={gate} definition={definition} variants={false} />
        <TextAreaField
          id={commentId}
          label={approve ? 'Comment (optional)' : 'Feedback (optional)'}
          hint={approve ? undefined : 'Tell the agent what to change.'}
          rows={4}
          error={errors.comment?.message}
          {...register('comment')}
        />
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={decide.isPending}>
            Cancel
          </Button>
          <Button
            type="submit"
            variant={approve ? 'primary' : 'danger'}
            pending={decide.isPending}
            pendingLabel={approve ? 'Approving…' : 'Rejecting…'}
          >
            {pick ? `Pick ${pick}` : approve ? 'Approve' : 'Reject'}
          </Button>
        </div>
      </form>
    </ModalDialog>
  )
}
