import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { DataTable } from '../../../components/shared/data-table'
import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { ErrorState } from '../../../components/ui/states'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage, isApiError } from '../../../lib/errors'
import { keyedElement, neighbourOf } from '../../../lib/focus-target'
import { formatNumber } from '../../../lib/format'
import { Loading } from '../builder-common'
import { useAddInvites, usePackInvites, useRemoveInvite } from './publish-api'
import { INVITES_MAX, parseEmails } from './publish-model'
import { DateTime } from '../../../components/shared/date-time'

/** Paste or type several addresses at once; the box keeps what wasn't added so it can be fixed. */
function AddInvitesForm({ projectId, count }: { projectId: string; count: number }) {
  const add = useAddInvites(projectId)
  const [text, setText] = useState('')
  const [error, setError] = useState<string | null>(null)

  const submit = () => {
    const { emails, invalid } = parseEmails(text)
    if (invalid.length > 0) {
      setError(`${invalid.length === 1 ? 'This isn’t an email address' : 'These aren’t email addresses'}: ${invalid.join(', ')}.`)
      return
    }
    if (emails.length === 0) {
      setError('Enter one or more email addresses.')
      return
    }
    if (count + emails.length > INVITES_MAX) {
      setError(`That would make more than ${String(INVITES_MAX)} invited addresses. Remove some first.`)
      return
    }
    setError(null)
    add.mutate(emails, {
      onSuccess: () => {
        setText('')
        toast.success(emails.length === 1 ? `${emails[0] ?? ''} invited.` : `${String(emails.length)} addresses invited.`)
      },
      onError: (e) => {
        const field = isApiError(e) ? Object.values(e.fieldErrors)[0]?.[0] : undefined
        setError(field ?? errorMessage(e, 'packInvites'))
      },
    })
  }

  return (
    <form
      noValidate
      aria-label="Invite addresses"
      className="flex flex-col gap-3"
      onSubmit={(e) => {
        e.preventDefault()
        submit()
      }}
    >
      <TextAreaField
        id="invite-emails"
        label="Email addresses"
        hint="One or more, separated by commas or new lines. Addresses already invited are skipped."
        rows={3}
        autoComplete="off"
        spellCheck={false}
        value={text}
        error={error ?? undefined}
        onChange={(e) => {
          setText(e.target.value)
        }}
      />
      <div>
        <Button type="submit" pending={add.isPending} pendingLabel="Inviting…" disabled={count >= INVITES_MAX}>
          Invite
        </Button>
      </div>
    </form>
  )
}

/**
 * FR-482, §4.108: the private listing's invite list (Owners only; nobody else ever sees it). Up to 200 addresses, added
 * several at once and removed one at a time. Only an account whose email is verified and equals an invited address
 * (case-insensitively) sees the listing. Removing one stops that account's apps' access at once, so it is confirmed.
 */
export function InvitesSection({ projectId, isPublic }: { projectId: string; isPublic: boolean }) {
  const invites = usePackInvites(projectId, true)
  const remove = useRemoveInvite(projectId)
  const [confirming, setConfirming] = useState<string | null>(null)
  const container = useRef<HTMLDivElement>(null)
  /** Focus after a removal: the next (or previous) address's Remove button, else the invite box. */
  const fallback = useRef<HTMLElement | null>(null)

  let body
  if (invites.isPending) {
    body = <Loading label="Loading the invite list…" />
  } else if (invites.isError) {
    body = <ErrorState error={invites.error} onRetry={() => void invites.refetch()} title="The invite list couldn't load" />
  } else {
    const count = invites.data.length
    body = (
      <div ref={container} className="flex flex-col gap-4">
        <p className="text-sm text-muted-foreground">
          An invited person sees the private listing once their account&apos;s email is verified. Only Owners of this project see
          these addresses. When this server can send email, each new address gets one notice with the listing&apos;s link.
        </p>
        {isPublic && (
          <Alert tone="info" role="status" title="The listing is public">
            <p>Everyone can see it, so the invite list has no effect until you make the listing private.</p>
          </Alert>
        )}
        <p role="status" aria-live="polite" className="text-sm">
          {formatNumber(count)} of {formatNumber(INVITES_MAX)} addresses invited
        </p>
        {/* FR-564: a table from 768 px, stacked rows below. */}
        {count > 0 && (
          <DataTable
            caption="Invited addresses"
            rows={invites.data}
            rowKey={(invite) => invite.email}
            columns={[
              { key: 'email', header: 'Email', primary: true, cell: (invite) => <span className="font-medium break-all whitespace-normal">{invite.email}</span> },
              {
                key: 'added',
                header: 'Added',
                cell: (invite) => (
                  <span className="text-muted-foreground">
                    <DateTime iso={invite.addedAt} />
                    {invite.addedByName && ` by ${invite.addedByName}`}
                  </span>
                ),
              },
              {
                key: 'remove',
                header: 'Actions',
                align: 'right',
                cell: (invite) => (
                  <Button
                    variant="ghost"
                    aria-label={`Remove ${invite.email}`}
                    data-focus-key={`remove:${invite.email}`}
                    onClick={() => {
                      setConfirming(invite.email)
                    }}
                  >
                    Remove
                  </Button>
                ),
              },
            ]}
          />
        )}
        <AddInvitesForm projectId={projectId} count={count} />
      </div>
    )
  }

  return (
    <Section id="publish-invites-title" title="Invite list">
      {body}
      <ConfirmDialog
        open={confirming !== null}
        fallbackFocusRef={fallback}
        title={confirming ? `Remove ${confirming}?` : ''}
        confirmLabel="Remove"
        pendingLabel="Removing…"
        pending={remove.isPending}
        destructive
        onCancel={() => {
          setConfirming(null)
        }}
        onConfirm={() => {
          if (confirming === null) {
            return
          }
          const email = confirming
          const emails = invites.data?.map((i) => i.email) ?? []
          const next = neighbourOf(emails, emails.indexOf(email))
          remove.mutate(email, {
            onSuccess: () => {
              // The last address leaves the list with it, so then the invite box takes focus.
              fallback.current = keyedElement(container.current, next === null ? null : `remove:${next}`) ?? document.getElementById('invite-emails')
              setConfirming(null)
              toast.success(`${email} removed.`)
            },
            onError: (error) => {
              setConfirming(null)
              toast.error(errorMessage(error, 'packInvites'))
            },
          })
        }}
      >
        They can no longer see the private listing, and their apps lose access to it at once.
      </ConfirmDialog>
    </Section>
  )
}
