import { useEffect, useRef, useState } from 'react'
import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { EmptyState, ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { ruleEventCopy } from './notification-labels'
import {
  useDeletePersonalChannel,
  usePersonalChannels,
  useTestPersonalChannel,
  type NotificationRules,
  type PersonalChannel,
  type PersonalChannelTest,
} from './notification-settings-api'
import { channelName, PersonalChannelForm } from './personal-channel-form'

type Editing = { mode: 'add' } | { mode: 'edit'; channel: PersonalChannel } | null

/** The outcome of the latest test send of a channel, or the error of the request. */
type TestOutcome = { result: PersonalChannelTest } | { error: string }

function eventsSummary(channel: PersonalChannel): string {
  if (channel.events.length === 0) {
    return 'No events picked, so it gets nothing yet.'
  }
  const labels = channel.events.map((e) => ruleEventCopy[e].label)
  return `${String(labels.length)} event${labels.length === 1 ? '' : 's'}: ${labels.join(', ')}`
}

function TestResult({ outcome }: { outcome: TestOutcome | undefined }) {
  return (
    <p role="status" className="text-sm">
      {outcome &&
        ('error' in outcome ? (
          <span className="text-destructive">{outcome.error}</span>
        ) : outcome.result.sent ? (
          <span>Test message sent.</span>
        ) : (
          <span className="text-destructive">
            {outcome.result.error ? `The test message wasn't sent: ${outcome.result.error}` : "The test message wasn't sent."}
          </span>
        ))}
    </p>
  )
}

/**
 * Settings → Notifications → Personal channels (FR-592): up to `maxPersonalChannels` email, Slack, Teams or webhook
 * channels that get the events the user picks from every project they belong to. Test sends one message.
 */
export function PersonalChannelsSection({ rules }: { rules: NotificationRules }) {
  const channels = usePersonalChannels()
  const remove = useDeletePersonalChannel()
  const test = useTestPersonalChannel()
  const [editing, setEditing] = useState<Editing>(null)
  const [deleting, setDeleting] = useState<PersonalChannel | null>(null)
  const [tests, setTests] = useState<Record<string, TestOutcome>>({})
  const addRef = useRef<HTMLButtonElement>(null)
  const openerRef = useRef<HTMLElement | null>(null)

  const max = rules.maxPersonalChannels
  const list = channels.data?.channels ?? []
  const atLimit = list.length >= max

  // A new channel takes the focus once its row is in the list (the Add button may now be disabled at the limit).
  const focusChannel = useRef<string | null>(null)
  useEffect(() => {
    const id = focusChannel.current
    if (id && channels.data?.channels.some((c) => c.id === id)) {
      document.getElementById(`personal-channel-${id}`)?.focus()
      focusChannel.current = null
    }
  }, [channels.data])

  const closeEditor = (saved?: PersonalChannel) => {
    const adding = editing?.mode === 'add'
    setEditing(null)
    if (adding && saved) {
      focusChannel.current = saved.id
      return
    }
    const opener = openerRef.current
    requestAnimationFrame(() => {
      ;(opener?.isConnected ? opener : addRef.current)?.focus()
    })
  }

  const sendTest = (channel: PersonalChannel) => {
    test.mutate(channel.id, {
      onSuccess: (result) => {
        setTests((t) => ({ ...t, [channel.id]: { result } }))
      },
      onError: (error) => {
        setTests((t) => ({ ...t, [channel.id]: { error: errorMessage(error, 'personalChannelTest') } }))
      },
    })
  }

  return (
    <section aria-labelledby="personal-channels-title" className="flex flex-col gap-4">
      <div>
        <h2 id="personal-channels-title" className="text-lg">
          Personal channels
        </h2>
        <p className="mt-1 max-w-2xl text-sm text-muted-foreground">
          Send the events you pick, from every project you belong to, to your own email address, Slack, Microsoft Teams or
          a webhook. Events that ask for a decision reach you only in projects where you can make it. One event never
          reaches the same address twice: if a project channel posts to the same address, you get one message.
        </p>
      </div>

      {channels.isPending && <LoadingState label="Loading your channels…" />}
      {channels.isError && <ErrorState error={channels.error} onRetry={() => void channels.refetch()} />}
      {channels.isSuccess && (
        <>
          {list.length === 0 && editing === null && (
            <EmptyState title="No personal channels yet">Add one to get events outside Tevrin.</EmptyState>
          )}
          {list.length > 0 && (
            <ul aria-label="Your personal channels" className={cn(panelClass, 'divide-y divide-border')}>
              {list.map((channel) => {
                const name = channelName(channel)
                return (
                  <li key={channel.id} className="flex flex-col gap-2 p-4">
                    <div className="flex flex-wrap items-start justify-between gap-3">
                      <div className="min-w-0">
                        <p id={`personal-channel-${channel.id}`} tabIndex={-1} className="font-medium break-all outline-none focus-visible:underline">
                          {name}
                        </p>
                        <p className="text-sm text-muted-foreground">{eventsSummary(channel)}</p>
                      </div>
                      <div className="flex flex-wrap gap-2">
                        <Button
                          variant="secondary"
                          aria-label={`Send a test to ${name}`}
                          pending={test.isPending && test.variables === channel.id}
                          pendingLabel="Sending…"
                          onClick={() => {
                            sendTest(channel)
                          }}
                        >
                          Send a test
                        </Button>
                        <Button
                          variant="secondary"
                          aria-label={`Edit ${name}`}
                          onClick={(e) => {
                            openerRef.current = e.currentTarget
                            setEditing({ mode: 'edit', channel })
                          }}
                        >
                          Edit
                        </Button>
                        <Button
                          variant="ghost"
                          aria-label={`Remove ${name}`}
                          onClick={() => {
                            setDeleting(channel)
                          }}
                        >
                          Remove
                        </Button>
                      </div>
                    </div>
                    <TestResult outcome={tests[channel.id]} />
                    {editing?.mode === 'edit' && editing.channel.id === channel.id && (
                      <PersonalChannelForm key={channel.id} rules={rules} channel={editing.channel} onDone={closeEditor} />
                    )}
                  </li>
                )
              })}
            </ul>
          )}
          {editing?.mode === 'add' && <PersonalChannelForm rules={rules} onDone={closeEditor} />}
          {editing?.mode !== 'add' && (
            <div className="flex flex-wrap items-center gap-3">
              <Button
                ref={addRef}
                variant="secondary"
                disabled={atLimit}
                aria-describedby="personal-channels-limit"
                onClick={() => {
                  openerRef.current = addRef.current
                  setEditing({ mode: 'add' })
                }}
              >
                Add personal channel
              </Button>
              <p id="personal-channels-limit" className="text-sm text-muted-foreground">
                {atLimit
                  ? `You have ${String(list.length)} of ${String(max)} personal channels. Remove one to add another.`
                  : `${String(list.length)} of ${String(max)} personal channels.`}
              </p>
            </div>
          )}
          {remove.isError && (
            <Alert tone="error" role="alert" title="We couldn't remove the channel">
              <p>{errorMessage(remove.error, 'personalChannelDelete')}</p>
            </Alert>
          )}
        </>
      )}

      <ConfirmDialog
        open={deleting !== null}
        title="Remove this channel?"
        confirmLabel="Remove channel"
        pendingLabel="Removing…"
        pending={remove.isPending}
        destructive
        fallbackFocusRef={addRef}
        onCancel={() => {
          setDeleting(null)
        }}
        onConfirm={() => {
          if (!deleting) {
            return
          }
          remove.mutate(deleting.id, {
            onSuccess: () => {
              toast.success('Channel removed.')
            },
            onSettled: () => {
              setDeleting(null)
            },
          })
        }}
      >
        {deleting && <>{channelName(deleting)} stops getting events straight away. Messages still waiting for it are skipped.</>}
      </ConfirmDialog>
    </section>
  )
}
