import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'

import { isLlmRefusal, LlmRefusal } from '../../components/shared/llm-refusal'
import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { errorMessage } from '../../lib/errors'
import { useArtifactHistory } from '../artifacts/artifacts-api'
import { phaseLabels } from '../projects/labels'
import { useProjectAccess } from '../projects/project-context'
import { projectKeys } from '../projects/projects-api'
import { RelativeTime } from '../projects/relative-time'
import { useStackCatalog } from '../stack/stack-api'
import { StageArtifact } from '../stages/stage-artifact'
import { currentLockedVersion } from '../stages/stage-model'
import { StageRuns } from '../stages/stage-runs'
import { StageSection } from '../stages/stage-section'
import { isAnalysisRunPending, useRunStackAnalysis, type Analysis } from './analysis-api'
import { AnalysisContinueSection } from './analysis-continue-section'
import { AnalysisDecisionDialog, type ProfileDecision } from './analysis-decision-dialog'
import { AnalysisDeploymentSetup } from './analysis-deployment'
import { clearAnalysisReturn, parseAnalysisReturn, readAnalysisReturnText } from './analysis-return'
import { AnalysisRunSection } from './analysis-run-section'
import { ProfileEditor } from './profile-editor'
import { blankProfile, recommendedLayerId, recommendedOptions, rowsOfProfile } from './recommendation-rows'
import { RecommendationSection } from './recommendation-section'

/** FR-644: back from Connections, the connections are read again and focus returns to the layer that needed one. */
function useReturnFromConnections(projectId: string) {
  const queryClient = useQueryClient()
  useEffect(() => {
    const back = parseAnalysisReturn(readAnalysisReturnText())
    if (back?.projectId !== projectId) {
      return
    }
    clearAnalysisReturn()
    void queryClient.invalidateQueries({ queryKey: projectKeys.analysis(projectId) })
    document.getElementById(recommendedLayerId(back.layer))?.focus()
  }, [projectId, queryClient])
}

/**
 * /build/:id/analysis for a version that asked for a recommendation (FR-644, FR-645): the Stack Advisor's run (live), the
 * recommended stack per layer with its connections, and the Owner's decision: approve it, change any layer, ask again or
 * reject it with feedback. After approval: deployment setup and Continue to Refinement, as for an inferred stack.
 */
export function RecommendationView({ analysis: a }: { analysis: Analysis }) {
  const { project, can, readOnly, releaseVersionId } = useProjectAccess()
  const catalog = useStackCatalog()
  const history = useArtifactHistory(project.id, 'stack_profile', releaseVersionId)
  const askAgain = useRunStackAnalysis(project.id, 'recommend')
  const [editing, setEditing] = useState(false)
  const [decision, setDecision] = useState<ProfileDecision | null>(null)
  const actionsRef = useRef<HTMLHeadingElement>(null)
  useReturnFromConnections(project.id)
  useEffect(() => {
    if (editing) {
      actionsRef.current?.focus()
    }
  }, [editing])

  const profile = a.profile
  const doc = profile?.document ?? null
  const advice = a.recommendation ?? null
  const inAnalysis = a.phase === 'analysis' && !readOnly
  const owner = can('approveArtifacts')
  const draft = profile?.status === 'draft'
  const locked = profile?.status === 'locked'
  // FR-645: asking again keeps the approved version in force, so it can be older than the latest (a new draft or a rejected one).
  const approvedVersion = locked ? profile.version : currentLockedVersion(history.data ?? [])
  const pending = isAnalysisRunPending(a.run)
  const decided = doc !== null && a.unresolvedLayers.length === 0
  const canChange = owner && inAnalysis && !locked && !pending
  const choose =
    canChange && !editing && catalog.data
      ? () => {
          setEditing(true)
        }
      : null
  const blockedReason = pending
    ? 'The Stack Advisor is working on a new recommendation. Wait for it to finish.'
    : doc && !decided
      ? 'Choose the stack first.'
      : a.canApprove
        ? null
        : (a.approveBlockedReason ?? 'The stack can’t be approved yet.')

  return (
    <>
      {!readOnly && !inAnalysis && approvedVersion !== null && (
        <Alert tone="info" title="The stack is approved">
          <p>
            v{approvedVersion} was approved and the project moved on to {phaseLabels[a.phase]}. This page is read-only; the pinned
            stack is in Settings → Stack.
          </p>
        </Alert>
      )}
      <AnalysisRunSection agent="stack_advisor" analysis={a} canRun={owner && inAnalysis} onFillIn={choose} />

      {profile && !doc && (
        <Alert tone="error" role="alert" title="This recommendation can't be read">
          <p>Ask again, or choose the stack yourself.</p>
        </Alert>
      )}
      {doc && (
        <RecommendationSection
          advice={advice}
          rows={advice?.layers ?? rowsOfProfile(doc, catalog.data)}
          decided={decided}
          canConnect={owner && !readOnly && !editing}
          onChoose={choose}
        />
      )}

      {(profile !== null || editing) && (
        <StageSection id="profile-actions" title={<span ref={actionsRef} tabIndex={-1}>{editing ? 'Choose the stack' : 'Decide'}</span>}>
          {editing && catalog.data ? (
            <ProfileEditor
              catalog={catalog.data}
              initial={doc ?? blankProfile()}
              narrative={profile?.narrative ?? ''}
              baseVersion={profile?.version ?? null}
              title={doc && decided ? 'Change the stack' : 'Pick each layer'}
              intro="Change any layer, folder or host. Saving makes a new draft for you to approve."
              recommended={recommendedOptions(advice)}
              onCancel={() => {
                setEditing(false)
                actionsRef.current?.focus()
              }}
              onSaved={(created) => {
                setEditing(false)
                toast.success(`Saved as draft v${String(created.version)}. You can now approve it.`)
                actionsRef.current?.focus()
              }}
            />
          ) : (
            profile && (
              <div className="flex flex-col gap-3">
                <p className="flex flex-wrap items-center gap-2 text-sm">
                  <span className="font-mono font-medium">v{profile.version}</span>
                  <Badge tone={locked ? 'success' : draft ? 'warning' : 'neutral'}>
                    {locked ? 'Approved and locked' : draft ? 'Draft' : (profile.status ?? 'Unknown')}
                  </Badge>
                  <span className="text-muted-foreground">
                    {profile.authoredByAgent ? 'Written by the Stack Advisor' : 'Edited by a person'} · <RelativeTime iso={profile.createdAt} />
                  </span>
                </p>
                {inAnalysis && !locked && approvedVersion !== null && (
                  <p data-testid="approved-in-force" className="text-sm">
                    <span className="font-medium">v{approvedVersion} is the approved stack.</span> It stays in force until another version is
                    approved.
                  </p>
                )}
                {inAnalysis && !owner && (
                  <p className="text-sm text-muted-foreground">Only build project Owners can change or approve the stack, or ask again.</p>
                )}
                {inAnalysis && owner && (
                  <>
                    <div className="flex flex-wrap gap-2">
                      {!locked && (
                        <>
                          <Button
                            disabled={blockedReason !== null}
                            aria-describedby={blockedReason ? 'approve-reason' : undefined}
                            onClick={() => {
                              setDecision('approve')
                            }}
                          >
                            Approve
                          </Button>
                          <Button variant="secondary" disabled={!choose} onClick={() => choose?.()}>
                            Change the stack
                          </Button>
                        </>
                      )}
                      <Button
                        variant="secondary"
                        disabled={pending}
                        pending={askAgain.isPending}
                        pendingLabel="Asking…"
                        onClick={() => {
                          askAgain.mutate(undefined, {
                            onSuccess: () => {
                              toast.success('The Stack Advisor is queued.')
                            },
                          })
                        }}
                      >
                        Ask again
                      </Button>
                      {draft && !pending && (
                        <Button
                          variant="danger"
                          onClick={() => {
                            setDecision('reject')
                          }}
                        >
                          Reject
                        </Button>
                      )}
                    </div>
                    {!locked && blockedReason && (
                      <p id="approve-reason" data-testid="approve-reason" className="text-sm">
                        <span className="font-medium">Approve is unavailable: </span>
                        {blockedReason}
                      </p>
                    )}
                    <p className="text-sm text-muted-foreground">
                      {locked
                        ? 'Ask again makes a new version. The approved stack stays until you approve another.'
                        : approvedVersion !== null
                          ? 'Ask again makes a new version; Reject does too, following your feedback.'
                          : 'Refinement can start once the stack is approved. Ask again makes a new version; Reject does too, following your feedback.'}
                    </p>
                    {askAgain.isError &&
                      (isLlmRefusal(askAgain.error) ? (
                        <LlmRefusal error={askAgain.error} project={{ id: project.id, kind: 'build' }} title="We couldn't ask again" />
                      ) : (
                        <Alert tone="error" role="alert" title="We couldn't ask again">
                          <p>{errorMessage(askAgain.error, 'runStackAdvisor')}</p>
                        </Alert>
                      ))}
                  </>
                )}
              </div>
            )
          )}
        </StageSection>
      )}

      {inAnalysis && a.canContinue && (
        <AnalysisContinueSection canContinue approvedVersion={locked ? null : approvedVersion} />
      )}
      {inAnalysis && a.deployment.available && <AnalysisDeploymentSetup />}
      {inAnalysis && a.canContinue && !a.deployment.available && a.deployment.reason && (
        <StageSection id="analysis-deployment" title="Deployment setup">
          <p className="text-sm text-muted-foreground">{a.deployment.reason}</p>
        </StageSection>
      )}

      {profile && (
        <StageArtifact
          stage="analysis"
          type="stack_profile"
          actions={false}
          expectedLatest={profile.version}
          awaitingDraft={pending}
          notStarted="The Stack Advisor writes the stack profile when the project is created."
        />
      )}
      <StageRuns agent="stack_advisor" />

      {decision && profile && (
        <AnalysisDecisionDialog
          artifactId={profile.artifactId}
          version={profile.version}
          action={decision}
          agent="Stack Advisor"
          fallbackFocusRef={actionsRef}
          onClose={() => {
            setDecision(null)
          }}
          onDecided={(action, done) => {
            setDecision(null)
            toast.success(
              action === 'reject'
                ? `v${String(done.version)} rejected. The Stack Advisor runs again with your feedback.`
                : `v${String(done.version)} approved. You can continue to Refinement.`,
            )
          }}
        />
      )}
    </>
  )
}
