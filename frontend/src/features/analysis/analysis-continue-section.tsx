import { toast } from 'sonner'

import { isLlmRefusal, LlmRefusal } from '../../components/shared/llm-refusal'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { errorMessage, errorReasons } from '../../lib/errors'
import { useNavigate } from '../../lib/navigation'
import { useAdvancePhase } from '../lifecycle/lifecycle-api'
import { useProjectAccess } from '../projects/project-context'
import { StageSection } from '../stages/stage-section'

/** FR-185, FR-644: once the stack profile is approved, moves the project on to Refinement. */
export function AnalysisContinueSection({
  canContinue,
  approvedVersion = null,
}: {
  canContinue: boolean
  /** The approved version, when a newer one isn't approved (FR-645): the project goes on with this one. */
  approvedVersion?: number | null
}) {
  const { project, can } = useProjectAccess()
  const advance = useAdvancePhase(project.id)
  const navigate = useNavigate()
  const allowed = can('advancePhase')
  return (
    <StageSection id="analysis-continue" title="Continue">
      <p className="text-sm text-muted-foreground">
        {approvedVersion === null ? 'The stack is pinned.' : `The project continues with the approved stack, v${String(approvedVersion)}.`} Deployment setup that is still running or skipped doesn&apos;t block this.
      </p>
      <LlmRefusal error={advance.error} project={{ id: project.id, kind: 'build' }} title="We couldn't continue to Refinement" />
      {advance.isError && !isLlmRefusal(advance.error) && (
        <Alert tone="error" role="alert" title="We couldn't continue to Refinement">
          <p>{[errorMessage(advance.error), ...errorReasons(advance.error)].join(' ')}</p>
        </Alert>
      )}
      <div>
        <Button
          disabled={!canContinue || !allowed}
          aria-describedby={!allowed ? 'continue-reason' : undefined}
          pending={advance.isPending}
          pendingLabel="Continuing…"
          onClick={() => {
            // The promise, not mutate's own callbacks: a live update can remove this section before the answer is handled, and
            // those callbacks are then dropped, which left people on Analysis.
            void advance.mutateAsync({}).then(
              (result) => {
                if (result.gate) {
                  toast.info('An approval gate must be decided first.')
                  return
                }
                toast.success('The project moved on to Refinement.')
                void navigate({ to: '/build/$projectId/refinement', params: { projectId: project.id } })
              },
              () => undefined, // Shown above, from advance.error.
            )
          }}
        >
          Continue to Refinement
        </Button>
      </div>
      {!allowed && (
        <p id="continue-reason" className="text-sm text-muted-foreground">
          Only Contributors and Owners can move the project on.
        </p>
      )}
    </StageSection>
  )
}
