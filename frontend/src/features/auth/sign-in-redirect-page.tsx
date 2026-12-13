import { useEffect, useRef, useState } from 'react'

import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { LoadingState } from '../../components/ui/states'
import { signInFailureCopy } from '../../lib/errors'
import { navigateFullPage, useAppRouter } from '../../lib/navigation'
import { safeReturnUrl } from '../../lib/return-url'
import { useMe } from './auth-api'
import { AuthCard } from './auth-layout'
import { signInStartHref } from './auth-redirects'
import type { LoginSearch } from './auth-search'
import { GitHostLinkPanel } from './git-host-link-panel'

/**
 * FR-538: starts the sign-in with a full-page navigation to `href` (`api`'s `/api/auth/signin`, which redirects to the
 * `auth` host), once per `href`, and says so meanwhile. The link is there in case the browser doesn't follow.
 */
function SignInRedirect({ href, label }: { href: string; label: string }) {
  const started = useRef<string | null>(null)
  useEffect(() => {
    if (started.current === href) {
      return
    }
    started.current = href
    navigateFullPage(href)
  }, [href])
  return (
    <div className="flex flex-col items-center text-center">
      <LoadingState label={label} />
      <p className="text-sm text-muted-foreground">
        Nothing happening?{' '}
        <a href={href} className="font-medium text-primary underline">
          Continue
        </a>
      </p>
    </div>
  )
}

const signInTitle = 'Sign in to Tevrin'

/**
 * /login (FR-538, §4.123): a redirect page. `?returnUrl=X` goes to `/api/auth/signin?returnUrl=X` (X sanitised). With
 * `?error=` (SIGN_IN_FAILED from the OIDC callback, or a Git-host sign-in failure) it doesn't redirect: it shows the
 * mapped copy and **Try again**, which starts the redirect, so a failing `auth` host can't loop. `?link=gitlab|bitbucket`
 * (FR-131, FR-134: a Git-host sign-in waiting to be linked) shows the link panel first.
 */
export function LoginPage({ returnUrl, error, reason, provider, link }: LoginSearch) {
  const router = useAppRouter()
  const me = useMe().data ?? null
  const href = signInStartHref(returnUrl)
  const [linking, setLinking] = useState(link !== undefined)
  const [retrying, setRetrying] = useState(false)

  if (linking && link) {
    return (
      <AuthCard title={signInTitle}>
        <GitHostLinkPanel
          key={link}
          provider={link}
          user={me}
          onDone={() => {
            setLinking(false)
            if (me) {
              router.history.push(safeReturnUrl(returnUrl))
            }
          }}
        />
      </AuthCard>
    )
  }

  // Signed in (after confirming or declining a link): the page is on its way to the destination.
  if (me) {
    return (
      <AuthCard title={signInTitle}>
        <LoadingState />
      </AuthCard>
    )
  }

  if (error && !retrying) {
    const failure = signInFailureCopy(error, reason, provider)
    return (
      <AuthCard title={signInTitle}>
        <Alert tone="error" role="alert" title={failure.title} className="mb-4">
          <p>{failure.message}</p>
        </Alert>
        <Button
          className="w-full"
          onClick={() => {
            setRetrying(true)
          }}
        >
          Try again
        </Button>
      </AuthCard>
    )
  }

  return (
    <AuthCard title={signInTitle}>
      <SignInRedirect href={href} label="Signing you in…" />
    </AuthCard>
  )
}

/** /register (FR-538): goes to `/api/auth/signin?returnUrl=X&prompt=create`, the `auth` host's Create an account page. */
export function RegisterPage({ returnUrl }: { returnUrl?: string }) {
  return (
    <AuthCard title="Create your Tevrin account">
      <SignInRedirect href={signInStartHref(returnUrl, 'create')} label="Taking you to create your account…" />
    </AuthCard>
  )
}
