import { zodResolver } from '@hookform/resolvers/zod'
import { useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Button } from '../../components/ui/button'
import { RadioGroup } from '../../components/ui/radio-group'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { TextAreaField } from '../../components/ui/textarea-field'
import { TextField } from '../../components/ui/text-field'
import { errorMessage } from '../../lib/errors'
import { OUTCOME_NOTE_MAX, useRecordOutcome, useRunOutcomes } from '../api/outcome-hooks'
import type { OutcomeDefinition, OutcomeScore, PipelineDefinition, PipelineRun } from '../api/types'
import { formatDateTime } from '../../lib/format'
import { branchLabel } from '../labels'
import { Section } from '../pages/run-states'
import { canRecordOutcomes, type PipelineAccess } from '../run-control/access'

/** A score or probability for display: at most four decimals, no trailing zeros (0.09, 0.49, 0.7). */
export const formatOutcomeNumber = (n: number) => String(Number(n.toFixed(4)))

/** A declared metric's value in words: Yes or No for a `probability_brier` outcome, the number otherwise. */
export function outcomeValueText(outcome: OutcomeDefinition, recorded: OutcomeScore | undefined): string {
  if (!recorded) {
    return 'Not recorded'
  }
  if (outcome.kind === 'probability_brier') {
    return recorded.value === 1 ? 'Yes' : 'No'
  }
  return formatOutcomeNumber(recorded.value)
}

/** §4.83: the metric's current score, the newest declared one not superseded (oldest first). */
export function currentScore(all: readonly OutcomeScore[], metric: string): OutcomeScore | undefined {
  return all.filter((s) => s.declared === true && s.metric === metric && !s.supersededAt).at(-1)
}

/**
 * FR-396, §4.86: a fan-out metric's current scores, one per branch (the newest current one of each, in the order the
 * branches first appear); empty for a metric whose scores carry no branch.
 */
export function currentBranchScores(all: readonly OutcomeScore[], metric: string): OutcomeScore[] {
  const byBranch = new Map<string, OutcomeScore>()
  for (const s of all) {
    if (s.declared === true && s.metric === metric && !s.supersededAt && s.branch != null) {
      byBranch.set(s.branch, s)
    }
  }
  return [...byBranch.values()]
}

const DATE = /^\d{4}-\d{2}-\d{2}$/

function formSchema(kind: OutcomeDefinition['kind']) {
  return z.object({
    value:
      kind === 'probability_brier'
        ? z.enum(['1', '0'], { error: 'Choose Yes or No.' })
        : z
            .string()
            .trim()
            .min(1, { error: 'Enter a number.' })
            .refine((v) => Number.isFinite(Number(v)), { error: 'Enter a number, such as 3 or 2.5.' }),
    observedOn: z
      .string()
      .refine((v) => v === '' || (DATE.test(v) && !Number.isNaN(Date.parse(`${v}T00:00:00Z`))), { error: 'Enter a date as YYYY-MM-DD.' }),
    note: z.string().max(OUTCOME_NOTE_MAX, { error: `A note is at most ${String(OUTCOME_NOTE_MAX)} characters.` }),
  })
}

type FormValues = z.input<ReturnType<typeof formSchema>>

function OutcomeForm({
  runId,
  outcome,
  current,
  onDone,
}: {
  runId: string
  outcome: OutcomeDefinition
  current: OutcomeScore | undefined
  onDone: () => void
}) {
  const record = useRecordOutcome(runId)
  const [serverError, setServerError] = useState<string | null>(null)
  const schema = formSchema(outcome.kind)
  const form = useForm<FormValues, unknown, z.output<typeof schema>>({
    resolver: zodResolver(schema),
    defaultValues: { value: current ? String(current.value) : '', observedOn: '', note: '' },
  })
  const id = `outcome-${outcome.metric}`
  const onSubmit = form.handleSubmit(({ value, observedOn, note }) => {
    setServerError(null)
    record.mutate(
      {
        metric: outcome.metric,
        value: Number(value),
        observedAt: observedOn ? `${observedOn}T00:00:00Z` : null,
        note: note.trim() === '' ? null : note.trim(),
      },
      {
        onSuccess: () => {
          toast.success(`${outcome.title} recorded.`)
          onDone()
        },
        onError: (error) => {
          setServerError(errorMessage(error, 'recordOutcome'))
        },
      },
    )
  })
  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-3" aria-label={`Record ${outcome.title}`}>
      {outcome.kind === 'probability_brier' ? (
        <RadioGroup
          id={`${id}-value`}
          legend={outcome.title}
          options={[
            { value: '1', label: 'Yes' },
            { value: '0', label: 'No' },
          ]}
          inputProps={form.register('value')}
          error={form.formState.errors.value?.message}
        />
      ) : (
        <TextField id={`${id}-value`} label={outcome.title} inputMode="decimal" error={form.formState.errors.value?.message} {...form.register('value')} />
      )}
      <TextField
        id={`${id}-observed`}
        type="date"
        label="Observed on (optional)"
        hint="Leave it blank for today."
        error={form.formState.errors.observedOn?.message}
        {...form.register('observedOn')}
      />
      <TextAreaField id={`${id}-note`} label="Note (optional)" rows={2} error={form.formState.errors.note?.message} {...form.register('note')} />
      {serverError && (
        <p role="alert" className="text-sm text-destructive">
          {serverError}
        </p>
      )}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={record.isPending} pendingLabel="Saving…">
          Save
        </Button>
        <Button variant="secondary" onClick={onDone} disabled={record.isPending}>
          Cancel
        </Button>
      </div>
    </form>
  )
}

/** One score's value, prediction, Brier score, observed time and note. */
function ScoreDetails({ outcome, recorded }: { outcome: OutcomeDefinition; recorded: OutcomeScore | undefined }) {
  const brier = outcome.kind === 'probability_brier'
  return (
    <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-sm">
      <dt className="text-muted-foreground">{brier ? 'Outcome' : 'Value'}</dt>
      <dd>{outcomeValueText(outcome, recorded)}</dd>
      {typeof recorded?.prediction === 'number' && (
        <>
          <dt className="text-muted-foreground">Prediction</dt>
          <dd>{formatOutcomeNumber(recorded.prediction)}</dd>
        </>
      )}
      {recorded && brier && (
        <>
          <dt className="text-muted-foreground">Brier score</dt>
          <dd>{formatOutcomeNumber(recorded.score)}</dd>
        </>
      )}
      {recorded && (
        <>
          <dt className="text-muted-foreground">Observed</dt>
          <dd>
            <time dateTime={recorded.observedAt}>{formatDateTime(recorded.observedAt)}</time>
          </dd>
        </>
      )}
      {recorded?.note && (
        <>
          <dt className="text-muted-foreground">Note</dt>
          <dd className="whitespace-pre-wrap break-words">{recorded.note}</dd>
        </>
      )}
    </dl>
  )
}

/**
 * One declared metric. FR-396: a fan-out metric (scores with a `branch`) shows one row per branch, labelled
 * "<metric> · <branchLabel>", under a single change control that records the metric once for every branch
 * (D-0.9.0-25: the list refetches afterwards, since the POST answers with the first branch only).
 */
function OutcomeItem({
  runId,
  outcome,
  recorded,
  branches,
  canRecord,
}: {
  runId: string
  outcome: OutcomeDefinition
  recorded: OutcomeScore | undefined
  branches: readonly OutcomeScore[]
  canRecord: boolean
}) {
  const [editing, setEditing] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  const headingId = `outcome-${outcome.metric}-title`
  return (
    <li aria-labelledby={headingId} data-metric={outcome.metric} className="flex flex-col gap-2 border-b border-border py-3 last:border-b-0">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h4 id={headingId} className="text-sm font-semibold">
          {outcome.title}
        </h4>
        {canRecord && !editing && (
          <Button
            ref={opener}
            variant="secondary"
            aria-label={`${recorded ? 'Change' : 'Record'} ${outcome.title}`}
            onClick={() => {
              setEditing(true)
            }}
          >
            {recorded ? 'Change' : 'Record'}
          </Button>
        )}
      </div>
      {branches.length > 0 ? (
        <ul aria-label={`${outcome.title} by branch`} className="flex flex-col gap-2">
          {branches.map((b) => {
            const rowId = `${headingId}-${b.branch ?? ''}`
            return (
              <li key={b.branch} aria-labelledby={rowId} data-branch={b.branch} className="flex flex-col gap-1 border-l-2 border-border pl-3">
                <p id={rowId} className="text-sm font-medium">
                  {outcome.title} · {branchLabel(b.branch ?? '')}
                </p>
                <ScoreDetails outcome={outcome} recorded={b} />
              </li>
            )
          })}
        </ul>
      ) : (
        <ScoreDetails outcome={outcome} recorded={recorded} />
      )}
      {editing && (
        <OutcomeForm
          runId={runId}
          outcome={outcome}
          current={recorded}
          onDone={() => {
            setEditing(false)
            // The opener comes back once the form closes; return focus to it on the next frame.
            requestAnimationFrame(() => opener.current?.focus())
          }}
        />
      )}
    </li>
  )
}

/**
 * FR-375 Outcomes: on a run whose definition declares `outcomes`, each metric's title, current value (Yes, No or Not
 * recorded; a number metric shows the number), and, when recorded, the prediction and the Brier score. Contributors and
 * up record or change a value, on active and completed runs alike; Viewers see the values only. FR-396: a fan-out
 * metric shows a row per branch; handler and variants targets show like agent targets (one row). Errors use the shared
 * copy (`recordOutcome`, OUTCOME_TARGET_MISSING). No declared outcomes: no panel.
 */
export function OutcomesPanel({ run, definition, access }: { run: PipelineRun; definition: PipelineDefinition | undefined; access: PipelineAccess }) {
  const outcomes = definition?.outcomes ?? []
  if (outcomes.length === 0) {
    return null
  }
  return (
    <Section id="pipeline-outcomes" title="Outcomes">
      <OutcomeList runId={run.id} outcomes={outcomes} canRecord={canRecordOutcomes(access)} />
    </Section>
  )
}

function OutcomeList({ runId, outcomes, canRecord }: { runId: string; outcomes: readonly OutcomeDefinition[]; canRecord: boolean }) {
  const scores = useRunOutcomes(runId)
  if (scores.isPending) {
    return <LoadingState label="Loading outcomes…" />
  }
  if (scores.isError) {
    return <ErrorState error={scores.error} onRetry={() => void scores.refetch()} title="The outcomes couldn't load" />
  }
  return (
    <ul aria-label="Outcomes">
      {outcomes.map((outcome) => (
        <OutcomeItem
          key={outcome.metric}
          runId={runId}
          outcome={outcome}
          recorded={currentScore(scores.data, outcome.metric)}
          branches={currentBranchScores(scores.data, outcome.metric)}
          canRecord={canRecord}
        />
      ))}
    </ul>
  )
}
