import type { RunFollowUp, RunFollowUpCheck } from '../api/types'
import { humanise } from '../format'
import { formatDateTime } from '../../lib/format'
import { followUpLabel, readCheckLabel, type DefinitionLabels } from '../labels'

const head = 'px-3 py-2 font-medium'
const cell = 'px-3 py-2'

function Time({ iso }: { iso: string | null }) {
  return iso ? <time dateTime={iso}>{formatDateTime(iso)}</time> : <>—</>
}

/** FR-394: how a repeating follow-up stopped (`endState`), in words. */
export const followUpEndStateLabels: Record<string, string> = {
  completed: 'Completed',
  followup_expired: 'Expired: the follow-up period ended before it completed',
  followup_failed: 'Stopped after 3 failed checks in a row',
  cancelled: 'Cancelled with the run',
}

/** FR-394: one check's outcome, in words. */
const checkOutcomeLabels: Record<string, string> = {
  waiting: 'Not resolved yet',
  failed: 'Failed',
  completed: 'Completed',
  followup_expired: 'Not resolved; this was the last check',
  followup_failed: 'Failed; the third in a row',
  cancelled: 'Cancelled',
}

const endStateText = (endState: string) => followUpEndStateLabels[endState] ?? humanise(endState)

function checkState(c: RunFollowUpCheck): string {
  if (c.exitedAt) {
    return c.outcome ? (checkOutcomeLabels[c.outcome] ?? humanise(c.outcome)) : 'Ran'
  }
  return 'Running'
}

/** A repeating follow-up (FR-394) has `checks` (an array, possibly empty); a one-off one has none. */
const isRepeating = (f: RunFollowUp): f is RunFollowUp & { checks: RunFollowUpCheck[] } => Array.isArray(f.checks)

/** What a follow-up has done so far, in words. */
function followUpState(f: RunFollowUp): string {
  if (isRepeating(f)) {
    if (f.endState) {
      return endStateText(f.endState)
    }
    const last = f.checks.at(-1)
    if (last && !last.exitedAt) {
      return `Check ${String(last.check)} running`
    }
    if (f.nextDueAt) {
      return f.checks.length > 0 ? 'Next check scheduled' : 'Scheduled'
    }
    if (f.checks.length > 0) {
      // A check has run, none is running, nothing has ended and the next due time isn't set yet.
      return 'Waiting for the next check'
    }
    return f.dueAt ? 'Scheduled' : 'Not scheduled'
  }
  if (f.exitedAt) {
    return f.outcome ? humanise(f.outcome) : 'Ran'
  }
  if (f.enteredAt) {
    return 'Running'
  }
  return f.dueAt ? 'Scheduled' : 'Not scheduled'
}

/** The row's subtitle: "Follow-up after 7d", or for a repeating one "Every 1d". */
function rowSubtitle(f: RunFollowUp): string {
  const check = isRepeating(f) ? readCheckLabel(f.label) : null
  return check ? `Every ${check.every}` : followUpLabel(f.label)
}

/** The Due cell: a repeating follow-up shows its next check's due time while it goes on. */
function DueCell({ f }: { f: RunFollowUp }) {
  if (!f.dueAt) {
    return <>When the run completes</>
  }
  if (isRepeating(f) && f.checks.length > 0) {
    return f.nextDueAt ? <Time iso={f.nextDueAt} /> : <>—</>
  }
  return <Time iso={f.dueAt} />
}

/**
 * FR-394: a repeating follow-up's checks in order ("Check <n>"): each check's state and when it was due and ran, then
 * the next due time while it goes on, or how it ended.
 */
function FollowUpChecks({ followUp, title }: { followUp: RunFollowUp & { checks: RunFollowUpCheck[] }; title: string }) {
  const name = `${title}: checks`
  return (
    <div className="flex flex-col gap-1 text-sm" data-testid="follow-up-checks" data-stage={followUp.stage}>
      <p className="font-medium">{name}</p>
      {followUp.checks.length === 0 ? (
        <p className="text-muted-foreground">No checks have run yet.</p>
      ) : (
        <ol aria-label={name} className="flex flex-col gap-1">
          {followUp.checks.map((c) => (
            <li key={c.check} className="flex flex-wrap gap-x-2 border-l-2 border-border pl-3">
              <span className="font-medium">Check {c.check}:</span>{' '}
              <span>{checkState(c)}</span>{' '}
              <span className="text-muted-foreground">
                due <Time iso={c.dueAt} />
                {c.exitedAt && (
                  <>
                    {' '}
                    · ran <Time iso={c.exitedAt} />
                  </>
                )}
              </span>
            </li>
          ))}
        </ol>
      )}
      {followUp.nextDueAt && !followUp.endState && (
        <p>
          Next check due <Time iso={followUp.nextDueAt} />
        </p>
      )}
      {followUp.endState && <p>Ended: {endStateText(followUp.endState)}</p>}
    </div>
  )
}

/**
 * FR-354, FR-363 follow-ups: the run's follow-up stages in declared order with when each is due (set when the run
 * completes), and once one has run, its times and outcome. FR-394: a repeating follow-up shows its next due time and
 * state in the table, and its checks under it. Labels come from the definition.
 */
export function FollowUps({ followUps, labels, headingId }: { followUps: readonly RunFollowUp[]; labels: DefinitionLabels; headingId: string }) {
  const repeating = followUps.filter(isRepeating)
  return (
    <section aria-labelledby={headingId} className="flex flex-col gap-2" data-testid="run-follow-ups">
      <h5 id={headingId} className="text-sm font-semibold">
        Follow-ups
      </h5>
      {followUps.every((f) => f.dueAt === null) && (
        <p className="text-sm text-muted-foreground">Follow-ups are scheduled when the run completes.</p>
      )}
      <div className="overflow-x-auto" tabIndex={0} role="region" aria-label="Follow-ups (scrolls sideways)">
        <table className="w-full min-w-[36rem] border-collapse text-sm">
          <caption className="sr-only">Follow-ups of the run, with their due times</caption>
          <thead>
            <tr className="border-b border-border/60 text-left text-xs text-muted-foreground">
              <th scope="col" className={head}>
                Follow-up
              </th>
              <th scope="col" className={head}>
                Due
              </th>
              <th scope="col" className={head}>
                State
              </th>
              <th scope="col" className={head}>
                Started
              </th>
              <th scope="col" className={head}>
                Ended
              </th>
            </tr>
          </thead>
          <tbody>
            {followUps.map((f) => (
              <tr key={`${f.stage}-${f.label}`} className="border-b border-border last:border-b-0">
                <th scope="row" className={`${cell} text-left font-medium`}>
                  {labels.stage(f.stage)}
                  <span className="block text-xs font-normal text-muted-foreground">{rowSubtitle(f)}</span>
                </th>
                <td className={`${cell} whitespace-nowrap`}>
                  <DueCell f={f} />
                </td>
                <td className={cell}>{followUpState(f)}</td>
                <td className={`${cell} whitespace-nowrap`}>
                  <Time iso={isRepeating(f) ? (f.checks[0]?.enteredAt ?? null) : f.enteredAt} />
                </td>
                <td className={`${cell} whitespace-nowrap`}>
                  <Time iso={isRepeating(f) ? (f.endState ? (f.checks.at(-1)?.exitedAt ?? null) : null) : f.exitedAt} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {repeating
        .filter((f) => f.dueAt !== null)
        .map((f) => (
          <FollowUpChecks key={`${f.stage}-${f.label}`} followUp={f} title={labels.stage(f.stage)} />
        ))}
    </section>
  )
}
