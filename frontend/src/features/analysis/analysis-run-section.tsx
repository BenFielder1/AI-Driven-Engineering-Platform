import type { ReactNode } from 'react'
import { toast } from 'sonner'

import { isLlmRefusal, LlmRefusal } from '../../components/shared/llm-refusal'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { errorMessage, errorMessages, type ErrorCode } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { agentKindLabels } from '../projects/labels'
import { useProjectAccess } from '../projects/project-context'
import { RelativeTime } from '../projects/relative-time'
import { RunStatusBadge } from '../runs/run-badges'
import { describeRunError, runWarningText } from '../runs/run-format'
import { StageSection } from '../stages/stage-section'
import { isAnalysisRunPending, useRunStackAnalysis, type Analysis } from './analysis-api'

/** FR-642: the advisor's answer named options that aren't in the catalog or don't fit together, twice. */
const RECOMMENDATION_INVALID = "The Stack Advisor's answer didn't fit the stack catalog, even after a second try. Ask again, or choose the stack yourself."

/** The agent that writes the stack profile (FR-642): its name, and what its run section says. */
export type ProfileAgent = 'stack_analyst' | 'stack_advisor'

const agentCopy: Record<ProfileAgent, { waiting: string; doing: string; outcome: string; noProfile: string; phaseEntered: string }> = {
  stack_analyst: {
    waiting: "The Stack Analyst hasn't started yet. It starts when the Repository Analyst has summarised the code.",
    doing: 'reading the repository',
    outcome: "Its findings appear here when it's done.",
    noProfile: 'It ended without a stack profile.',
    phaseEntered: 'Started after the Repository Analyst',
  },
  stack_advisor: {
    waiting: "The Stack Advisor hasn't started yet. It starts as soon as the project is created.",
    doing: 'reading your idea',
    outcome: "Its recommendation appears here when it's done.",
    noProfile: 'It ended without a recommendation.',
    phaseEntered: 'Started when the project was created',
  },
}

const triggerLabels: Readonly<Record<string, string>> = {
  user_requested: 'Started from this page',
  artifact_rejected: 'Started after the profile was rejected',
  artifact_corrupted: 'Started after the profile failed its integrity check',
}

const runLink = (projectId: string, runId: string | null, label: string) =>
  runId ? (
    <Link to="/build/$projectId/runs" params={{ projectId }} search={{ run: runId }} className="text-sm text-primary underline">
      {label}
    </Link>
  ) : undefined

/**
 * FR-180, FR-182, FR-644: the profile agent's latest run, live (queued, running), its warnings, or why it failed with a retry
 * and the way to fill the profile in yourself. The Stack Advisor's is the Owner's to ask for again (FR-645).
 */
export function AnalysisRunSection({
  agent = 'stack_analyst',
  analysis,
  canRun,
  onFillIn,
}: {
  agent?: ProfileAgent
  analysis: Analysis
  canRun: boolean
  onFillIn: (() => void) | null
}) {
  const name = agentKindLabels[agent]
  const copy = agentCopy[agent]
  const advisor = agent === 'stack_advisor'
  const { project } = useProjectAccess()
  const run = analysis.run
  const retry = useRunStackAnalysis(project.id, advisor ? 'recommend' : undefined)
  let body: ReactNode
  if (!run) {
    body = <p className="text-sm text-muted-foreground">{copy.waiting}</p>
  } else {
    const failure = run.status === 'failed' ? (run.error ? describeRunError(run.error) : null) : null
    const known = run.errorCode && Object.hasOwn(errorMessages, run.errorCode) ? errorMessages[run.errorCode as ErrorCode] : null
    const code = advisor && run.errorCode === 'STACK_PROFILE_INVALID' ? RECOMMENDATION_INVALID : known
    body = (
      <>
        <dl className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
          <div className="flex items-center gap-2">
            <dt className="text-muted-foreground">Status</dt>
            <dd>
              <RunStatusBadge status={run.status} />
            </dd>
          </div>
          <div className="flex items-center gap-2">
            <dt className="text-muted-foreground">Started</dt>
            <dd>
              <RelativeTime iso={run.createdAt} />
            </dd>
          </div>
          <div className="flex items-center gap-2">
            <dt className="text-muted-foreground">Trigger</dt>
            <dd>{run.trigger === 'phase_entered' ? copy.phaseEntered : (triggerLabels[run.trigger] ?? run.trigger)}</dd>
          </div>
          {run.artifactVersion !== null && (
            <div className="flex items-center gap-2">
              <dt className="text-muted-foreground">Draft</dt>
              <dd>v{run.artifactVersion}</dd>
            </div>
          )}
        </dl>
        {isAnalysisRunPending(run) && (
          <p role="status" aria-busy="true" className="rounded-md border border-border/60 bg-muted/60 p-3 text-sm">
            <span aria-hidden="true" className="mr-2 inline-block size-3 motion-safe:animate-pulse rounded-full bg-primary align-middle" />
            The {name} is {run.status === 'queued' ? 'about to start' : copy.doing}. {copy.outcome}
          </p>
        )}
        {run.warnings.length > 0 && (
          <ul aria-label="Run warnings" className="list-disc pl-5 text-sm">
            {run.warnings.map((w) => (
              <li key={w}>{runWarningText(w)}</li>
            ))}
          </ul>
        )}
        {run.status === 'failed' && (
          <Alert tone="error" role="alert" title={`The ${name} failed`}>
            <p className="break-words">{code ?? failure?.title ?? failure?.message ?? copy.noProfile}</p>
            {failure?.message && code !== failure.message && <p className="mt-1 break-words text-muted-foreground">{failure.message}</p>}
            {canRun ? (
              <div className="mt-2 flex flex-wrap gap-2">
                <Button
                  pending={retry.isPending}
                  pendingLabel="Starting…"
                  onClick={() => {
                    retry.mutate(undefined, {
                      onSuccess: () => {
                        toast.success(`The ${name} is queued.`)
                      },
                    })
                  }}
                >
                  {advisor ? 'Ask again' : 'Retry'}
                </Button>
                {onFillIn && (
                  <Button variant="secondary" onClick={onFillIn}>
                    {advisor ? 'Choose the stack' : 'Fill in manually'}
                  </Button>
                )}
              </div>
            ) : (
              <p className="mt-1">
                {advisor ? 'Only build project Owners can ask again or choose the stack.' : 'Only Contributors and Owners can retry it or fill the profile in.'}
              </p>
            )}
          </Alert>
        )}
        {retry.isError && isLlmRefusal(retry.error) ? (
          <LlmRefusal error={retry.error} project={{ id: project.id, kind: 'build' }} title={`We couldn't start the ${name}`} />
        ) : retry.isError && (
          <Alert tone="error" role="alert" title={`We couldn't start the ${name}`}>
            <p>{errorMessage(retry.error, advisor ? 'runStackAdvisor' : 'runStackAnalysis')}</p>
          </Alert>
        )}
      </>
    )
  }
  return (
    <StageSection id={agent.replace('_', '-')} title={name} actions={runLink(project.id, run?.runId ?? null, `View the ${name} run`)}>
      <div aria-live="polite" className="flex flex-col gap-3">
        {body}
      </div>
    </StageSection>
  )
}
