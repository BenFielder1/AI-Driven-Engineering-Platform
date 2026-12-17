import { useEffect, useRef, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useForm, useWatch } from 'react-hook-form'
import { z } from 'zod'
import { toast } from 'sonner'

import { ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { SelectField } from '../../components/ui/select-field'
import { TextField } from '../../components/ui/text-field'
import { applyFieldErrors, isApiError, personalChannelErrorMessage } from '../../lib/errors'
import { channelTypeLabels, channelTypes } from '../projects/labels'
import { limits } from '../projects/schemas'
import { channelAddressIssues, signingKeyHint, urlIsSecret, webhookUrlHint } from '../projects/settings/channel-address'
import { SecretField, type SecretAction } from '../projects/settings/secret-field'
import { requiredRoleLabel, ruleEventCopy, ruleGroupLabels, type NotificationRuleEvent } from './notification-labels'
import {
  useCreatePersonalChannel,
  useUpdatePersonalChannel,
  type CreatePersonalChannel,
  type NotificationRules,
  type PersonalChannel,
  type UpdatePersonalChannel,
} from './notification-settings-api'

const formSchema = z.object({
  type: z.enum(channelTypes),
  target: z.string(),
  secretAction: z.enum(['keep', 'replace', 'clear']),
  secret: z.string(),
  events: z.array(z.string()),
})

type FormValues = z.infer<typeof formSchema>

/** A personal channel's name in lists and button names, e.g. "Slack (hooks.slack.com/…)". */
export const channelName = (c: Pick<PersonalChannel, 'type' | 'target'>) => `${channelTypeLabels[c.type]} (${c.target})`

/** True when the form must send a secret: none is saved, or the user chose Replace. */
const entering = (v: Pick<FormValues, 'secretAction'>, saved: PersonalChannel | undefined) =>
  !saved?.hasSecret || v.secretAction === 'replace'

/**
 * The create body. Email and webhook: `target`; Slack and Teams: the incoming-webhook URL as `secret`; webhook: its signing
 * key as `secret`.
 */
export function toCreateBody(v: FormValues): CreatePersonalChannel {
  const events = v.events as NotificationRuleEvent[]
  if (urlIsSecret(v.type)) {
    return { type: v.type, secret: v.secret.trim(), events }
  }
  return { type: v.type, target: v.target.trim(), ...(v.type === 'webhook' ? { secret: v.secret } : {}), events }
}

/**
 * The PATCH body. A Slack or Teams target is the masked URL, so it's never sent back: the URL goes as `secret` only
 * when the user replaces it. A webhook's key likewise only when replaced. The type can't change.
 */
export function toUpdateBody(v: FormValues, saved: PersonalChannel): UpdatePersonalChannel {
  const body: UpdatePersonalChannel = { events: v.events as NotificationRuleEvent[] }
  const sendSecret = entering(v, saved)
  if (urlIsSecret(saved.type)) {
    if (sendSecret) {
      body.secret = v.secret.trim()
    }
    return body
  }
  body.target = v.target.trim()
  if (saved.type === 'webhook' && sendSecret) {
    body.secret = v.secret
  }
  return body
}

const fieldIds = { target: 'personal-channel-target', secret: 'personal-channel-secret', events: 'personal-channel-events' } as const

/**
 * Add or edit a personal channel (FR-592). The address checks and the secret handling are the project channel's
 * (`channel-address.ts`, `SecretField`); the events picker lists the rule events by group, marking those that reach
 * only members who can act on them.
 */
export function PersonalChannelForm({
  rules,
  channel,
  onDone,
}: {
  rules: NotificationRules
  /** The channel to edit; a new one when absent. */
  channel?: PersonalChannel
  /** Called with the saved channel, or with nothing on Cancel. */
  onDone: (saved?: PersonalChannel) => void
}) {
  const create = useCreatePersonalChannel()
  const update = useUpdatePersonalChannel()
  const pending = create.isPending || update.isPending
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const firstRef = useRef<HTMLElement | null>(null)
  const {
    register,
    control,
    handleSubmit,
    setValue,
    setError,
    formState: { errors, isSubmitted },
  } = useForm<FormValues>({
    resolver: zodResolver(
      formSchema.superRefine((v, ctx) => {
        const type = channel?.type ?? v.type
        for (const issue of channelAddressIssues({ type, target: v.target, secret: v.secret, entering: entering(v, channel) })) {
          ctx.addIssue({ code: 'custom', path: [issue.path], message: issue.message })
        }
        if (v.events.length === 0) {
          ctx.addIssue({ code: 'custom', path: ['events'], message: 'Choose at least one event.' })
        }
      }),
    ),
    defaultValues: {
      type: channel?.type ?? 'email',
      target: channel && !urlIsSecret(channel.type) ? channel.target : '',
      secretAction: 'keep',
      secret: '',
      events: channel ? [...channel.events] : [],
    },
  })
  const type = useWatch({ control, name: 'type' })
  const secretAction = useWatch({ control, name: 'secretAction' })

  useEffect(() => {
    // A Slack or Teams channel being edited has no address field: start at its events.
    ;(firstRef.current ?? document.getElementById(fieldIds.events))?.focus()
  }, [])

  const setSecretAction = (a: SecretAction) => {
    setValue('secretAction', a)
    setValue('secret', '')
  }

  const onSubmit = handleSubmit((v) => {
    setServerErrors([])
    const onError = (error: unknown) => {
      const unmatched = applyFieldErrors(error, setError, ['target', 'secret', 'events'])
      setServerErrors(unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [personalChannelErrorMessage(error, rules.maxPersonalChannels)])
    }
    if (channel) {
      update.mutate(
        { id: channel.id, body: toUpdateBody(v, channel) },
        {
          onSuccess: (saved) => {
            toast.success('Channel saved.')
            onDone(saved)
          },
          onError,
        },
      )
    } else {
      create.mutate(toCreateBody(v), {
        onSuccess: (saved) => {
          toast.success('Channel added.')
          onDone(saved)
        },
        onError,
      })
    }
  })

  const summary: SummaryError[] = [
    ...serverErrors.map((message) => ({ message })),
    ...(isSubmitted
      ? (['target', 'secret', 'events'] as const).flatMap((f) => {
          const message = errors[f]?.message
          return message ? [{ fieldId: fieldIds[f], message }] : []
        })
      : []),
  ]
  const typeField = register('type')
  const secretField = register('secret')
  const targetField = register('target')
  const isSet = Boolean(channel?.hasSecret)
  const title = channel ? `Edit ${channelName(channel)}` : 'Add a personal channel'

  return (
    <form
      noValidate
      aria-labelledby="personal-channel-form-title"
      className="flex flex-col gap-4 rounded-lg border border-border bg-background p-4"
      onSubmit={(e) => void onSubmit(e)}
    >
      <h3 id="personal-channel-form-title" className="text-base font-semibold">
        {title}
      </h3>
      <ErrorSummary title="We couldn't save the channel" errors={summary} />
      <div className="grid gap-4 sm:grid-cols-3">
        {channel ? (
          <p className="text-sm">
            <span className="block font-medium">Type</span>
            {channelTypeLabels[channel.type]}
          </p>
        ) : (
          <SelectField
            label="Type"
            {...typeField}
            ref={(el) => {
              typeField.ref(el)
              firstRef.current = el
            }}
            onChange={(e) => {
              setSecretAction('keep')
              void typeField.onChange(e)
            }}
          >
            {channelTypes.map((t) => (
              <option key={t} value={t}>
                {channelTypeLabels[t]}
              </option>
            ))}
          </SelectField>
        )}
        {!urlIsSecret(type) && (
          <TextField
            id={fieldIds.target}
            label={type === 'email' ? 'Email address' : 'Webhook URL'}
            type={type === 'email' ? 'email' : 'url'}
            autoComplete="off"
            className="sm:col-span-2"
            error={errors.target?.message}
            {...targetField}
            ref={(el: HTMLInputElement | null) => {
              targetField.ref(el)
              if (channel) {
                firstRef.current = el
              }
            }}
          />
        )}
      </div>
      {urlIsSecret(type) && (
        <SecretField
          id={fieldIds.secret}
          label={`${channelTypeLabels[type]} webhook URL`}
          nounPhrase={`${channelTypeLabels[type]} webhook URL`}
          isSet={isSet}
          setDetail={isSet ? channel?.target : undefined}
          action={secretAction}
          onActionChange={setSecretAction}
          allowClear={false}
          required
          hint={webhookUrlHint(type)}
          maxLength={limits.urlMax}
          error={errors.secret?.message}
          inputProps={secretField}
        />
      )}
      {type === 'webhook' && (
        <SecretField
          id={fieldIds.secret}
          label="Signing key"
          isSet={isSet}
          action={secretAction}
          onActionChange={setSecretAction}
          allowClear={false}
          required
          hint={signingKeyHint}
          maxLength={limits.secretMax}
          error={errors.secret?.message}
          inputProps={secretField}
        />
      )}
      <fieldset aria-describedby={errors.events?.message ? 'personal-channel-events-error' : 'personal-channel-events-hint'}>
        <legend className="text-sm font-medium">Events</legend>
        <p id="personal-channel-events-hint" className="mb-2 text-sm text-muted-foreground">
          This channel gets the events you pick from every project you belong to.
          {channel?.events.length === 0 && ' It has no events yet: pick at least one to save it.'}
        </p>
        <div className="flex flex-col gap-3">
          {rules.groups.map((group) => (
            <fieldset key={group.group}>
              <legend className="mb-1 text-sm text-muted-foreground">{ruleGroupLabels[group.group]}</legend>
              <div className="grid gap-x-4 gap-y-1 sm:grid-cols-2">
                {group.events.map((rule) => {
                  const id = rule.event === rules.groups[0]?.events[0]?.event ? fieldIds.events : `personal-channel-event-${rule.event}`
                  const audience = rule.actionable ? requiredRoleLabel(rule.requiredRole) : null
                  const audienceId = `${id}-audience`
                  return (
                    <div key={rule.event} className="flex min-h-8 items-center gap-2">
                      <input
                        id={id}
                        type="checkbox"
                        value={rule.event}
                        className="size-4 accent-primary"
                        aria-describedby={audience ? audienceId : undefined}
                        {...register('events')}
                      />
                      <label htmlFor={id} className="text-sm">
                        {ruleEventCopy[rule.event].label}
                      </label>
                      {audience && (
                        <span id={audienceId}>
                          <Badge tone="info">{audience}</Badge>
                        </span>
                      )}
                    </div>
                  )
                })}
              </div>
            </fieldset>
          ))}
        </div>
        {errors.events?.message && (
          <p id="personal-channel-events-error" className="mt-1 text-sm text-destructive">
            {errors.events.message}
          </p>
        )}
      </fieldset>
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={pending} pendingLabel="Saving…">
          {channel ? 'Save channel' : 'Add channel'}
        </Button>
        <Button
          variant="secondary"
          onClick={() => {
            onDone()
          }}
          disabled={pending}
        >
          Cancel
        </Button>
      </div>
    </form>
  )
}
