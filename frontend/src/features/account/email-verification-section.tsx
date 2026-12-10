import { useState } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { errorMessage } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { useAuthProviders, useRequestEmailVerification, type User } from '../auth/auth-api'

/**
 * FR-483 (SPEC §7 Account): whether the account's email is verified, and how to verify it. Only a verified email matches
 * a private workflow's invite (§4.108). With SMTP configured (`AuthProvidersDto.emailVerification`) an unverified
 * account asks for a link (202; 409 when already verified or SMTP is off; 429 past the cap). Without SMTP it says the
 * other ways: signing in through a Git host with this email, or an admin.
 */
export function EmailVerificationSection({ user }: { user: User }) {
  const providers = useAuthProviders()
  const request = useRequestEmailVerification()
  const [outcome, setOutcome] = useState<{ tone: 'success' | 'error'; text: string } | null>(null)
  const verified = user.emailVerified === true
  const canSend = providers.data?.emailVerification === true

  return (
    <section aria-labelledby="email-title" className={cn(panelClass, 'flex flex-col gap-3 p-5')}>
      <div className="flex flex-wrap items-center gap-2">
        <h2 id="email-title" className="text-lg">
          Email
        </h2>
        <Badge tone={verified ? 'success' : 'warning'}>{verified ? 'Verified' : 'Not verified'}</Badge>
      </div>
      <p className="text-sm break-all">{user.email}</p>
      {verified ? (
        <p className="text-sm text-muted-foreground">Private workflows you&apos;re invited to with this address show in the marketplace.</p>
      ) : (
        <>
          <p className="text-sm text-muted-foreground">
            Verify it to see private workflows you&apos;re invited to. Invites match verified emails only.
          </p>
          {providers.isSuccess && !canSend && (
            <p className="text-sm" data-testid="smtp-not-configured">
              This server can&apos;t send email, so it can&apos;t send a verification link. Sign in with GitHub, GitLab or
              Bitbucket using this email, or ask an admin to mark it verified.
            </p>
          )}
          {canSend && (
            <div>
              <Button
                variant="secondary"
                pending={request.isPending}
                pendingLabel="Sending…"
                onClick={() => {
                  setOutcome(null)
                  request.mutate(undefined, {
                    onSuccess: () => {
                      setOutcome({ tone: 'success', text: `We've sent a link to ${user.email}. Open it to verify your email.` })
                    },
                    onError: (error) => {
                      setOutcome({ tone: 'error', text: errorMessage(error, 'requestEmailVerification') })
                    },
                  })
                }}
              >
                Send verification link
              </Button>
            </div>
          )}
        </>
      )}
      <div role={outcome?.tone === 'error' ? 'alert' : 'status'} aria-live={outcome?.tone === 'error' ? 'assertive' : 'polite'}>
        {outcome && (
          <Alert tone={outcome.tone} title={outcome.tone === 'success' ? 'Link sent' : 'No link was sent'}>
            <p>{outcome.text}</p>
          </Alert>
        )}
      </div>
    </section>
  )
}
