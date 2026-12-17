import { useEffect, useRef, useState, type ReactNode } from 'react'

import { EmptyState } from '../../components/shared/empty-state'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { LoadingState } from '../../components/ui/states'
import { errorMessage, isApiError } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { useConfirmEmailVerification } from '../auth/auth-api'

/** The token in a `#token=…` fragment, or null. */
export function tokenFromHash(hash: string): string | null {
  const token = new URLSearchParams(hash.replace(/^#/, '')).get('token')?.trim()
  return token === undefined || token === '' ? null : token
}

/** Terminal failures: the link can't be used again, so there's no retry. */
const terminalTitles = {
  LINK_USED: 'This link has already been used',
  LINK_EXPIRED: 'This link has expired',
  NOT_FOUND: 'This link isn’t valid',
} as const

type Terminal = keyof typeof terminalTitles
const isTerminal = (code: string | null | undefined): code is Terminal => code === 'LINK_USED' || code === 'LINK_EXPIRED' || code === 'NOT_FOUND'

function AccountLink({ label = 'Go to your account' }: { label?: string }) {
  return (
    <Link to="/settings/profile" className={buttonClasses('secondary')}>
      {label}
    </Link>
  )
}

/**
 * /verify-email#token=… (FR-483, D-1.0.0-61): confirms an email verification link. The token is read from the URL
 * fragment (so it never reaches a server log), the fragment is removed from the address bar at once with
 * `history.replaceState`, and the token is sent only in the body of `POST /api/auth/verify-email/confirm`. It is kept in
 * memory for a retry and never stored. States: no token, confirming, verified, used, expired, unknown, other errors.
 */
export function VerifyEmailPage() {
  const confirm = useConfirmEmailVerification()
  const token = useRef<string | null>(null)
  const started = useRef(false)
  const [missing, setMissing] = useState(false)
  const { mutate } = confirm

  useEffect(() => {
    if (started.current) {
      return
    }
    started.current = true
    token.current = tokenFromHash(window.location.hash)
    if (window.location.hash) {
      window.history.replaceState(window.history.state, '', `${window.location.pathname}${window.location.search}`)
    }
    if (token.current === null) {
      setMissing(true)
      return
    }
    mutate(token.current)
  }, [mutate])

  let title: string
  let body
  if (missing) {
    title = 'This link is incomplete'
    body = (
      <EmptyState
        variant="error"
        headingLevel={1}
        title={title}
        description="Open the whole link from the verification email, or ask for a new one in Settings → Profile."
        action={<AccountLink />}
        className="my-6"
      />
    )
  } else if (confirm.isSuccess) {
    title = 'Your email is verified'
    body = (
      <EmptyState
        variant="no_data"
        headingLevel={1}
        title={title}
        description="Private workflows you've been invited to are now visible to you in the marketplace."
        action={<AccountLink />}
        className="my-6"
      />
    )
  } else if (confirm.isError) {
    const code = isApiError(confirm.error) ? confirm.error.errorCode : null
    title = isTerminal(code) ? terminalTitles[code] : 'The link couldn’t be checked'
    body = (
      <EmptyState
        variant="error"
        headingLevel={1}
        title={title}
        description={errorMessage(confirm.error, 'verifyEmailLink')}
        action={
          isTerminal(code) ? (
            <AccountLink />
          ) : (
            <Button
              variant="secondary"
              pending={confirm.isPending}
              onClick={() => {
                if (token.current) {
                  mutate(token.current)
                }
              }}
            >
              Try again
            </Button>
          )
        }
        className="my-6"
      />
    )
  } else {
    title = 'Verifying your email'
    body = (
      <>
        <h1 className="sr-only">{title}</h1>
        <LoadingState label="Verifying your email…" />
      </>
    )
  }

  return <VerifyEmailTitle title={title}>{body}</VerifyEmailTitle>
}

function VerifyEmailTitle({ title, children }: { title: string; children: ReactNode }) {
  useDocumentTitle(title)
  return <div className="mx-auto max-w-xl px-4">{children}</div>
}
