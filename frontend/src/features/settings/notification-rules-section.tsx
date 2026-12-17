import { useState } from 'react'
import { Lock } from 'lucide-react'
import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { Alert, ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { NativeSelect } from '../../components/ui/select-field'
import { ApiError, errorMessage } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import {
  digestNeedsInAppMessage,
  digestTime,
  emailDeliveries,
  emailDeliveryLabels,
  emailStatusCopy,
  lockedReason,
  requiredRoleLabel,
  ruleEventCopy,
  ruleGroupLabels,
  type EmailDelivery,
  type NotificationRuleEvent,
} from './notification-labels'
import { useSaveNotificationRules, type NotificationRule, type NotificationRuleInput, type NotificationRules } from './notification-settings-api'

type Choice = Pick<NotificationRuleInput, 'inApp' | 'email'>
type Choices = Partial<Record<NotificationRuleEvent, Choice>>

const allRules = (rules: NotificationRules) => rules.groups.flatMap((g) => g.events)

const toChoices = (rules: NotificationRules): Choices =>
  Object.fromEntries(allRules(rules).map((r) => [r.event, { inApp: r.inApp, email: r.email }]))

/** D-1.1.0-27: "An event set to email digest must also be on in the app" (the server checks it too). */
export const digestWithoutInApp = (c: Choice) => !c.inApp && c.email === 'digest'

const emailSelectId = (event: NotificationRuleEvent) => `rule-${event}-email`

/** The rows to send: the whole table, locked rows as they are (an event left out would go back to its default). */
function toInputs(rules: NotificationRules, choices: Choices): NotificationRuleInput[] {
  return allRules(rules).map((r) => {
    const c = r.locked ? r : (choices[r.event] ?? r)
    return { event: r.event, inApp: c.inApp, email: c.email }
  })
}

/** Maps `rules[i].email` (and `rules[i].event`, `rules[i]`) back to the event that was sent at index i. */
interface RuleErrors {
  byEvent: Partial<Record<NotificationRuleEvent, string>>
  other: string[]
}

function serverRuleErrors(error: unknown, sent: NotificationRuleInput[]): RuleErrors {
  const byEvent: RuleErrors['byEvent'] = {}
  const other: string[] = []
  if (!(error instanceof ApiError)) {
    return { byEvent, other }
  }
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    const m = /^rules\[(\d+)\]/i.exec(key)
    const event = m ? sent[Number(m[1])]?.event : undefined
    if (event) {
      byEvent[event] = messages.join(' ')
    } else {
      other.push(messages.join(' '))
    }
  }
  return { byEvent, other }
}

function InAppSwitch({
  label,
  checked,
  describedBy,
  onChange,
}: {
  label: string
  checked: boolean
  describedBy: string | undefined
  onChange: (next: boolean) => void
}) {
  return (
    <span className="inline-flex min-h-10 items-center gap-2 text-sm">
      {/* The real checkbox covers the drawn track, so the whole 40 × 24 px track is the target. */}
      <span className="relative inline-flex">
        <input
          type="checkbox"
          role="switch"
          aria-label={`In app: ${label}`}
          aria-describedby={describedBy}
          checked={checked}
          onChange={(e) => {
            onChange(e.target.checked)
          }}
          className="peer absolute inset-0 z-10 m-0 size-full cursor-pointer opacity-0"
        />
        <span
          aria-hidden
          className={cn(
            'relative inline-flex h-6 w-10 shrink-0 items-center rounded-full border border-field-border bg-muted transition-colors motion-reduce:transition-none',
            'peer-checked:border-primary peer-checked:bg-primary peer-focus-visible:outline-2 peer-focus-visible:outline-offset-2 peer-focus-visible:outline-ring',
            'after:absolute after:left-0.5 after:size-4 after:rounded-full after:bg-background after:shadow-xs after:transition-transform motion-reduce:after:transition-none',
            'peer-checked:after:translate-x-4',
          )}
        />
      </span>
      <span aria-hidden className="w-6 text-muted-foreground">
        {checked ? 'On' : 'Off'}
      </span>
    </span>
  )
}

function RuleRow({
  rule,
  choice,
  emailDisabled,
  error,
  onChange,
}: {
  rule: NotificationRule
  choice: Choice
  emailDisabled: boolean
  error: string | undefined
  onChange: (next: Choice) => void
}) {
  const copy = ruleEventCopy[rule.event]
  const descId = `rule-${rule.event}-desc`
  const errorId = `rule-${rule.event}-error`
  const audience = rule.actionable ? requiredRoleLabel(rule.requiredRole) : null
  return (
    <tr className="border-b border-border/60 last:border-b-0">
      <th scope="row" className="px-4 py-2 text-left align-top font-normal">
        <span className="flex flex-wrap items-center gap-2 font-medium">
          {copy.label}
          {audience && <Badge tone="info">{audience}</Badge>}
        </span>
        <span id={descId} className="block text-sm text-muted-foreground">
          {copy.description}
          {rule.locked && (
            <>
              {' '}
              <Lock aria-hidden className="inline size-3.5" /> {lockedReason}
            </>
          )}
        </span>
      </th>
      {rule.locked ? (
        <>
          <td className="px-4 py-2 align-top text-sm">Always on</td>
          <td className="px-4 py-2 align-top text-sm">Always, immediately</td>
        </>
      ) : (
        <>
          <td className="px-4 py-1 align-top">
            <InAppSwitch
              label={copy.label}
              checked={choice.inApp}
              describedBy={error ? errorId : undefined}
              onChange={(inApp) => {
                // Without email (no SMTP or an unverified address) the email choice can't be changed here, so turning the
                // notice off also turns a digest email off (D-1.1.0-27: the digest lists in-app notices).
                const email = !inApp && emailDisabled && choice.email === 'digest' ? 'off' : choice.email
                onChange({ inApp, email })
              }}
            />
          </td>
          <td className="px-4 py-1 align-top">
            <NativeSelect
              id={emailSelectId(rule.event)}
              aria-label={`Email: ${copy.label}`}
              aria-describedby={error ? errorId : undefined}
              aria-invalid={error ? true : undefined}
              invalid={Boolean(error)}
              disabled={emailDisabled}
              value={choice.email}
              wrapperClassName="min-w-40"
              onChange={(e) => {
                onChange({ ...choice, email: e.target.value as EmailDelivery })
              }}
            >
              {emailDeliveries.map((d) => (
                <option key={d} value={d}>
                  {emailDeliveryLabels[d]}
                </option>
              ))}
            </NativeSelect>
            {/* Always rendered, so a new message is announced. */}
            <div aria-live="polite">
              {error && (
                <p id={errorId} className="mt-1 max-w-64 text-sm text-destructive">
                  {error}
                </p>
              )}
            </div>
          </td>
        </>
      )}
    </tr>
  )
}

/**
 * Settings → Notifications → rules (FR-591, SPEC §4.142): every event by group, from the API, with an in-app switch and
 * an email choice (Off, Immediately, Daily digest). Security rows are read-only. Saving sends the whole table.
 */
export function NotificationRulesSection({ rules }: { rules: NotificationRules }) {
  const save = useSaveNotificationRules()
  const [choices, setChoices] = useState<Choices>(() => toChoices(rules))
  const [submitted, setSubmitted] = useState(false)
  const [serverErrors, setServerErrors] = useState<RuleErrors>({ byEvent: {}, other: [] })
  const emailDisabled = rules.emailStatus !== 'ready'
  const notice = rules.emailStatus === 'ready' ? null : emailStatusCopy[rules.emailStatus]

  const choiceOf = (r: NotificationRule): Choice => choices[r.event] ?? r
  const clientError = (r: NotificationRule) => (!r.locked && digestWithoutInApp(choiceOf(r)) ? digestNeedsInAppMessage : undefined)
  const errorOf = (r: NotificationRule) => clientError(r) ?? serverErrors.byEvent[r.event]
  const invalid = allRules(rules).filter((r) => clientError(r))

  const setChoice = (event: NotificationRuleEvent, next: Choice) => {
    setChoices((current) => ({ ...current, [event]: next }))
    setServerErrors((current) => {
      const byEvent = Object.fromEntries(Object.entries(current.byEvent).filter(([key]) => key !== event))
      return { ...current, byEvent }
    })
  }
  const resetTo = (events: readonly NotificationRule[]) => {
    setChoices((current) => ({
      ...current,
      ...Object.fromEntries(events.map((r) => [r.event, { inApp: r.defaultInApp, email: r.defaultEmail }])),
    }))
    setServerErrors({ byEvent: {}, other: [] })
  }

  const onSubmit = () => {
    setSubmitted(true)
    if (invalid.length > 0) {
      return
    }
    const sent = toInputs(rules, choices)
    setServerErrors({ byEvent: {}, other: [] })
    save.mutate(sent, {
      onSuccess: (saved) => {
        setChoices(toChoices(saved))
        setSubmitted(false)
        toast.success('Notification rules saved.')
      },
      onError: (error) => {
        const mapped = serverRuleErrors(error, sent)
        const matched = Object.keys(mapped.byEvent).length > 0
        setServerErrors({
          byEvent: mapped.byEvent,
          other: mapped.other.length > 0 ? mapped.other : matched ? [] : [errorMessage(error, 'notificationRules')],
        })
      },
    })
  }

  const summary: SummaryError[] = [
    ...serverErrors.other.map((message) => ({ message })),
    ...(submitted
      ? allRules(rules).flatMap((r) => {
          const message = errorOf(r)
          return message ? [{ fieldId: emailSelectId(r.event), message: `${ruleEventCopy[r.event].label}: ${message}` }] : []
        })
      : []),
  ]

  return (
    <section aria-labelledby="notification-rules-title" className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 id="notification-rules-title" className="text-lg">
            What you hear about
          </h2>
          <p className="mt-1 max-w-2xl text-sm text-muted-foreground">
            Choose how each event reaches you, in the app and by email. You&apos;re never told about your own actions. The
            daily digest goes out at {digestTime(rules.digestHour)} in your time zone (set in{' '}
            <Link to="/settings/appearance" className="text-primary underline underline-offset-4">
              Appearance
            </Link>
            ), only when you have unread notices.
          </p>
        </div>
        <Button
          variant="secondary"
          onClick={() => {
            resetTo(allRules(rules))
          }}
        >
          Reset all to defaults
        </Button>
      </div>

      {notice && (
        <Alert tone="warning" title={notice.title}>
          <p>
            {notice.body}
            {rules.emailStatus === 'address_not_verified' && (
              <>
                {' '}
                <Link to="/settings/profile" className="underline underline-offset-4">
                  Verify it in Profile
                </Link>
                .
              </>
            )}
          </p>
        </Alert>
      )}

      <ErrorSummary title="We couldn't save your notification rules" errors={summary} />

      {rules.groups.map((group) => {
        const label = ruleGroupLabels[group.group]
        const headingId = `rules-group-${group.group}`
        const changeable = group.events.filter((r) => !r.locked)
        return (
          <section key={group.group} aria-labelledby={headingId} className="flex flex-col gap-2">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h3 id={headingId} className="text-base font-semibold">
                {label}
              </h3>
              {changeable.length > 0 && (
                <Button
                  variant="ghost"
                  aria-label={`Reset ${label} to defaults`}
                  onClick={() => {
                    resetTo(changeable)
                  }}
                >
                  Reset to defaults
                </Button>
              )}
            </div>
            <div className={cn(panelClass, 'overflow-x-auto')}>
              <table className="w-full min-w-[36rem] border-collapse text-sm">
                <caption className="sr-only">{label}</caption>
                <thead>
                  <tr className="border-b border-border text-left text-muted-foreground">
                    <th scope="col" className="px-4 py-2 font-medium">
                      Event
                    </th>
                    <th scope="col" className="w-28 px-4 py-2 font-medium">
                      In app
                    </th>
                    <th scope="col" className="w-48 px-4 py-2 font-medium">
                      Email
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {group.events.map((rule) => (
                    <RuleRow
                      key={rule.event}
                      rule={rule}
                      choice={choiceOf(rule)}
                      emailDisabled={emailDisabled}
                      error={errorOf(rule)}
                      onChange={(next) => {
                        setChoice(rule.event, next)
                      }}
                    />
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        )
      })}

      <div>
        <Button pending={save.isPending} pendingLabel="Saving…" onClick={onSubmit}>
          Save notification rules
        </Button>
      </div>
    </section>
  )
}
