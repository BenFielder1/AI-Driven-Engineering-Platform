import { zodResolver } from '@hookform/resolvers/zod'
import { Link } from '../../lib/navigation'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'

import type { Schemas } from '../../api/client'
import { Alert, ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { TextAreaField } from '../../components/ui/textarea-field'
import { applyFieldErrors, errorMessage } from '../../lib/errors'
import { useDocumentTitle } from '../../lib/use-document-title'
import { phaseLabels } from '../projects/labels'
import { useProjectAccess } from '../projects/project-context'
import { RelativeTime } from '../projects/relative-time'
import { RunStatusBadge } from '../runs/run-badges'
import { SourceItemsPanel } from '../trackers/source-items-panel'
import { StageArtifact } from '../stages/stage-artifact'
import { StageHeader } from '../stages/stage-header'
import { StageRuns } from '../stages/stage-runs'
import { StageSection } from '../stages/stage-section'
import { describeRunError } from '../runs/run-format'
import {
  isRoundPending,
  useRefinement,
  useStartRefinement,
  type RefinementAnswerRequest,
  type RefinementQuestion,
  type RefinementRound,
  type RefinementRoundHistory,
} from './refinement-api'
import { answersSchema, type AnswersValues } from './refinement-schemas'
import { panelClass } from '../../components/shared/panel-class'
import { isLlmRefusal, LlmRefusal } from '../../components/shared/llm-refusal'
import { cn } from '../../lib/utils'

type Trigger = NonNullable<RefinementRound['trigger']>

const triggerLabels: Record<Trigger, string> = {
  user_requested: 'Started from this page',
  phase_entered: 'Started when the phase began',
  gate_rejected: 'Started after a gate was rejected',
  artifact_rejected: 'Started after the draft was rejected',
  artifact_corrupted: 'Started after the draft failed its integrity check',
}

function Card({ id, title, children, actions }: { id: string; title: string; children: ReactNode; actions?: ReactNode }) {
  return (
    <section aria-labelledby={id} className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 id={id} className="text-lg">
          {title}
        </h3>
        {actions}
      </div>
      {children}
    </section>
  )
}

/** Question → answer pairs, read-only (answers sent with a round, FR-27). */
function AnswerList({ answers }: { answers: { question: string; answer: string }[] }) {
  return (
    <dl className="flex flex-col gap-2">
      {answers.map((a) => (
        <div key={`${a.question}:${a.answer}`} className="rounded-md border border-border/60 p-2">
          <dt className="text-sm font-medium break-words">{a.question}</dt>
          <dd className="mt-1 text-sm whitespace-pre-wrap break-words">{a.answer}</dd>
        </div>
      ))}
    </dl>
  )
}

/** FR-27, SPEC §7: the latest round's status, its run, and what the agent was given. */
function RoundStatus({ projectId, round }: { projectId: string; round: RefinementRound }) {
  const failure = round.status === 'failed' && round.error ? describeRunError(round.error) : null
  const cancelled =
    round.status === 'cancelled' ? (round.error ? describeRunError(round.error) : { title: null, message: '' }) : null
  return (
    <Card
      id="refinement-round"
      title="Latest round"
      actions={
        round.status !== 'queued' && (
          <Link to="/build/$projectId/runs" params={{ projectId }} search={{ run: round.runId }} className="text-sm text-primary underline">
            View the agent run
          </Link>
        )
      }
    >
      <dl className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
        <div className="flex items-center gap-2">
          <dt className="text-muted-foreground">Status</dt>
          <dd>
            <RunStatusBadge status={round.status} />
          </dd>
        </div>
        <div className="flex items-center gap-2">
          <dt className="text-muted-foreground">Started</dt>
          <dd>
            <RelativeTime iso={round.createdAt} />
          </dd>
        </div>
        {round.trigger && (
          <div className="flex items-center gap-2">
            <dt className="text-muted-foreground">Trigger</dt>
            <dd>{triggerLabels[round.trigger]}</dd>
          </div>
        )}
        {round.draftVersion !== null && (
          <div className="flex items-center gap-2">
            <dt className="text-muted-foreground">Draft</dt>
            <dd>v{round.draftVersion}</dd>
          </div>
        )}
      </dl>

      {isRoundPending(round) && (
        <p role="status" aria-busy="true" className="rounded-md border border-border/60 bg-muted/60 p-3 text-sm">
          <span aria-hidden="true" className="mr-2 inline-block size-3 motion-safe:animate-pulse rounded-full bg-primary align-middle" />
          The Idea Refinement agent is {round.status === 'queued' ? 'about to start' : 'working'} on this round. The new draft and
          any clarifying questions appear here when it&apos;s done.
        </p>
      )}
      {failure && (
        <Alert tone="error" role="alert" title={`The round failed. ${failure.title ?? ''}`.trim()}>
          {failure.message && <p className="break-words">{failure.message}</p>}
          <p className="mt-1">Your answers are kept below, so you can run the round again.</p>
        </Alert>
      )}
      {cancelled && (
        <Alert tone="warning" title={`The round was cancelled before it produced a draft. ${cancelled.title ?? ''}`.trim()}>
          {cancelled.message && <p className="break-words">{cancelled.message}</p>}
          <p className="mt-1">Your answers are kept below, so you can run the round again.</p>
        </Alert>
      )}

      {round.feedback && (
        <div className="flex flex-col gap-1">
          <h4 className="label text-muted-foreground">Feedback given to the agent</h4>
          <p className="text-sm whitespace-pre-wrap break-words">{round.feedback}</p>
        </div>
      )}
      {round.answers.length > 0 && (
        <div className="flex flex-col gap-1">
          <h4 className="label text-muted-foreground">Answers sent with this round</h4>
          <AnswerList answers={round.answers} />
        </div>
      )}
    </Card>
  )
}

/** Questions without answer fields (viewers, outside the refinement phase, or while a round is running). */
function QuestionList({ questions }: { questions: RefinementQuestion[] }) {
  return (
    <ol className="flex flex-col gap-3">
      {questions.map((q) => (
        <li key={q.id} className="rounded-md border border-border/60 p-3">
          <p className="font-medium break-words">{q.question}</p>
          {q.reason && <p className="mt-1 text-sm text-muted-foreground break-words">{q.reason}</p>}
          {q.answer !== null && (
            <p className="mt-2 text-sm whitespace-pre-wrap break-words">
              <span className="font-medium">Your answer: </span>
              {q.answer}
            </p>
          )}
        </li>
      ))}
    </ol>
  )
}

/**
 * FR-55, FR-27: every round of the release version, newest first, each collapsible (the latest open): its status, run,
 * trigger and draft, the clarifying questions it asked with the answers given to them, and what its agent was given.
 * Always read-only; the current questions are answered in the card above.
 */
function RoundHistory({ projectId, rounds }: { projectId: string; rounds: RefinementRoundHistory[] }) {
  return (
    <StageSection id="refinement-rounds" title="Rounds">
      <ol aria-label="Refinement rounds, newest first" className="flex flex-col gap-2">
        {rounds.map((r, i) => (
          <li key={r.jobId} data-testid="refinement-round">
            <details open={i === 0} className="group rounded-md border border-border/60 p-3">
              <summary className="flex cursor-pointer flex-wrap items-center gap-2 text-sm">
                <span className="font-medium">Round {r.round}</span>
                <RunStatusBadge status={r.status} />
                <span className="text-muted-foreground">
                  {r.questions.length === 1 ? '1 question' : `${String(r.questions.length)} questions`}
                  {r.draftArtifactVersion !== null && ` · draft v${String(r.draftArtifactVersion)}`}
                </span>
                <span className="text-muted-foreground">
                  · <RelativeTime iso={r.startedAt} />
                </span>
              </summary>
              <div className="mt-3 flex flex-col gap-3">
                <p className="flex flex-wrap gap-x-4 gap-y-1 text-sm text-muted-foreground">
                  {r.trigger && <span>{triggerLabels[r.trigger]}</span>}
                  {r.status !== 'queued' && (
                    <Link to="/build/$projectId/runs" params={{ projectId }} search={{ run: r.runId }} className="text-primary underline">
                      View the agent run<span className="sr-only"> for round {r.round}</span>
                    </Link>
                  )}
                </p>
                {r.status === 'failed' && r.error && (
                  <p className="text-sm break-words text-destructive">{describeRunError(r.error).message}</p>
                )}
                {r.feedback && (
                  <div className="flex flex-col gap-1">
                    <h4 className="label text-muted-foreground">Feedback given to the agent</h4>
                    <p className="text-sm whitespace-pre-wrap break-words">{r.feedback}</p>
                  </div>
                )}
                {r.answers.length > 0 && (
                  <div className="flex flex-col gap-1">
                    <h4 className="label text-muted-foreground">Answers sent with this round</h4>
                    <AnswerList answers={r.answers} />
                  </div>
                )}
                {r.questions.length > 0 ? (
                  <div className="flex flex-col gap-1">
                    <h4 className="label text-muted-foreground">Clarifying questions it asked</h4>
                    <QuestionList questions={r.questions} />
                  </div>
                ) : (
                  r.status === 'succeeded' && <p className="text-sm text-muted-foreground">This round asked no clarifying questions.</p>
                )}
              </div>
            </details>
          </li>
        ))}
      </ol>
    </StageSection>
  )
}

/**
 * FR-27: an answer field per clarifying question (answer some or all; blank = unanswered) and "Run another round".
 * With no questions it's just the button. Remounted (keyed) when a new round brings new questions.
 */
function RoundForm({
  questions,
  hasDraft,
  pending,
  onRun,
}: {
  questions: RefinementQuestion[]
  hasDraft: boolean
  pending: boolean
  onRun: (answers: RefinementAnswerRequest[]) => void
}) {
  const fieldId = (i: number) => `refinement-answer-${String(i)}`
  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitted },
  } = useForm<AnswersValues>({
    resolver: zodResolver(answersSchema),
    defaultValues: { answers: questions.map((q) => q.answer ?? '') },
  })

  const onSubmit = handleSubmit(({ answers }) => {
    onRun(
      questions.flatMap((q, i) => {
        const answer = answers[i]?.trim() ?? ''
        return answer ? [{ questionId: q.id, answer }] : []
      }),
    )
  })

  const summary: SummaryError[] = [
    ...(isSubmitted
      ? questions.flatMap((_, i) => {
          const message = errors.answers?.[i]?.message
          return message ? [{ fieldId: fieldId(i), message }] : []
        })
      : []),
  ]
  const label = hasDraft ? 'Run another round' : 'Start refinement'

  return (
    <form noValidate aria-label="Refinement round" onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
      <ErrorSummary title="We couldn't start the round" errors={summary} />
      {questions.length > 0 ? (
        <>
          <p className="text-sm text-muted-foreground">
            Answer as many as you like; questions left blank stay unanswered. Your answers go to the agent with the current
            draft, and the next round creates a new draft version.
          </p>
          <ol className="flex flex-col gap-4">
            {questions.map((q, i) => (
              <li key={q.id}>
                <TextAreaField
                  id={fieldId(i)}
                  label={q.question}
                  hint={q.reason ?? undefined}
                  rows={3}
                  error={errors.answers?.[i]?.message}
                  {...register(`answers.${String(i)}` as `answers.${number}`)}
                />
              </li>
            ))}
          </ol>
        </>
      ) : (
        <p className="text-sm text-muted-foreground">
          {hasDraft
            ? 'The agent asked no clarifying questions. You can still run another round to refine the draft.'
            : 'The Idea Refinement agent turns the idea into a first project request draft and may ask clarifying questions.'}
        </p>
      )}
      <div>
        <Button type="submit" pending={pending} pendingLabel="Starting…">
          {label}
        </Button>
      </div>
    </form>
  )
}

type CodebaseSummaryStatus = Schemas['CodebaseSummaryStatusDto']

const summaryStateText: Record<CodebaseSummaryStatus['status'], string> = {
  not_needed: '',
  queued: 'The Repository Analyst is about to summarise the existing code.',
  running: 'The Repository Analyst is summarising the existing code.',
  completed: 'The Repository Analyst summarised the existing code; the agents read it as context.',
  failed: 'The Repository Analyst failed, so the agents continued without a summary.',
  timed_out: 'The summary took too long, so the agents continued without it.',
}

/**
 * FR-182 (amends FR-70): the codebase summary lives on the Analysis page; Refinement keeps a link to it for a version
 * with existing code.
 */
function CodebaseSummaryLink({ state }: { state: CodebaseSummaryStatus | undefined }) {
  const { project } = useProjectAccess()
  if (state === undefined || state.status === 'not_needed') {
    return null
  }
  return (
    <StageSection id="codebase-summary" title="Codebase summary">
      <p className="text-sm text-muted-foreground">
        {summaryStateText[state.status]}{' '}
        <Link to="/build/$projectId/analysis" params={{ projectId: project.id }} className="text-primary underline">
          Open the codebase summary on the Analysis page
        </Link>
      </p>
    </StageSection>
  )
}

/**
 * /build/:id/refinement (FR-27, FR-55): the version's request text, the project request in full (approve or reject
 * a draft in place), the latest round and its clarifying questions with answer fields and "Run another round"
 * (writers, refinement phase only), a link to the Repository Analyst's summary on the Analysis page (FR-182) and the Idea Refinement runs. A past
 * release version (FR-62) shows its request and rounds read-only.
 */
export function RefinementPage() {
  const { project, can, readOnly, releaseVersionId, view } = useProjectAccess()
  useDocumentTitle(`Refinement · ${project.name}`)
  const refinement = useRefinement(project.id, releaseVersionId)
  const start = useStartRefinement(project.id)
  /** Shown outside the form: REFINEMENT_IN_PROGRESS and CONFLICT refetch the page, which replaces the form. */
  const [startErrors, setStartErrors] = useState<string[]>([])
  /** FR-610: a start refused for the agent's provider or model, shown as a list with links to fix it. */
  const [refusal, setRefusal] = useState<unknown>(null)
  const writer = can('startAgents')
  const inPhase = project.currentPhase === 'refinement' && !readOnly
  const request = view.version?.request ?? project.idea

  const onRun = (answers: RefinementAnswerRequest[]) => {
    setStartErrors([])
    setRefusal(null)
    start.mutate(answers, {
      onError: (error) => {
        if (isLlmRefusal(error)) {
          setRefusal(error)
          return
        }
        const unmatched = applyFieldErrors(error, () => undefined, [])
        setStartErrors(unmatched.length > 0 ? unmatched : [errorMessage(error, 'startRefinement')])
      },
    })
  }

  let rounds: ReactNode
  if (refinement.isPending) {
    rounds = <LoadingState label="Loading refinement…" />
  } else if (refinement.isError) {
    rounds = <ErrorState error={refinement.error} title="Refinement couldn't load" onRetry={() => void refinement.refetch()} />
  } else {
    const { latestDraft, latestRound, questions, questionsRunId, rounds: history } = refinement.data
    const pending = isRoundPending(latestRound)
    const canRun = writer && inPhase && !pending
    rounds = (
      <>
        <div aria-live="polite">{latestRound && <RoundStatus projectId={project.id} round={latestRound} />}</div>

        <StageArtifact
          stage="refinement"
          type="project_request"
          expectedLatest={latestDraft?.version ?? null}
          awaitingDraft={pending}
          notStarted="The Idea Refinement agent turns the project idea (the request above) into a project request. Start the first round below; the agent may ask clarifying questions."
        />

        <ErrorSummary title="We couldn't start the round" errors={startErrors.map((message) => ({ message }))} />
        <LlmRefusal error={refusal} project={{ id: project.id, kind: 'build' }} title="We couldn't start the round" />

        {(latestDraft !== null || questions.length > 0 || canRun) && (
          <Card
            id="refinement-questions"
            title={latestDraft !== null || questions.length > 0 ? 'Clarifying questions' : 'First round'}
          >
            {canRun ? (
              <RoundForm
                key={questionsRunId ?? 'none'}
                questions={questions}
                hasDraft={latestDraft !== null}
                pending={start.isPending}
                onRun={onRun}
              />
            ) : questions.length > 0 ? (
              <>
                {pending && <p className="text-sm text-muted-foreground">These answers were sent with the round in progress.</p>}
                <QuestionList questions={questions} />
              </>
            ) : (
              <p className="text-sm text-muted-foreground">{pending ? 'The round in progress may bring new questions.' : 'No questions to answer.'}</p>
            )}
          </Card>
        )}

        {history.length > 0 && <RoundHistory projectId={project.id} rounds={history} />}
      </>
    )
  }

  const awaiting = refinement.data?.latestDraft?.status === 'draft'
  return (
    <section aria-labelledby="refinement-title">
      <StageHeader stage="refinement" awaitingApproval={awaiting} />
      <div className="flex flex-col gap-5">
        {!inPhase && !readOnly && (
          <Alert tone="info">
            The project is in {phaseLabels[project.currentPhase]}. Refinement rounds run only in the Refinement phase, so this
            page is read-only.
          </Alert>
        )}
        {inPhase && !writer && (
          <Alert tone="info">You can follow refinement here. Only Contributors and Owners can answer questions and run rounds.</Alert>
        )}
        <StageSection id="refinement-request" title="Request">
          <blockquote className="whitespace-pre-wrap break-words">{request}</blockquote>
        </StageSection>
        <SourceItemsPanel />
        {rounds}
        <CodebaseSummaryLink state={refinement.data?.codebaseSummary} />
        <StageRuns agent="idea_refinement" />
      </div>
    </section>
  )
}
