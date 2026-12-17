import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState, LoadingState, PageHeader } from '../../components/ui/states'
import { githubFailureMessage } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { githubLinkHref, useAuthProviders, useCurrentUser } from '../auth/auth-api'

/** Where a GitHub link comes back to (FR-2). */
export const SECURITY_RETURN_URL = '/settings/security'

/**
 * /settings/security (FR-588, D-1.1.0-21, D-1.1.0-25): the password is changed (or a first one set) only on the sign-in
 * service (`AuthProvidersDto.passwordUrl`, the `auth` host's `/account/password`), so no password reaches the web domain.
 * It's a full-page link, not an app route. Linking GitHub for sign-in (FR-2) is here too; a failed link comes back
 * with `?error=GITHUB_AUTH_FAILED&reason=…`.
 */
export function SecurityPage({ githubError }: { githubError?: { reason?: string } }) {
  const user = useCurrentUser()
  const providers = useAuthProviders()
  if (!user) {
    return null
  }
  const hasPassword = user.hasPassword ?? false
  const passwordUrl = providers.data?.passwordUrl ?? null

  let password
  if (providers.isPending) {
    password = <LoadingState label="Loading sign-in settings…" />
  } else if (providers.isError) {
    password = <ErrorState error={providers.error} title="Sign-in settings couldn't load" onRetry={() => void providers.refetch()} />
  } else if (passwordUrl) {
    password = (
      <div className="flex flex-col gap-3">
        <p className="text-sm text-muted-foreground" id="password-hint">
          {hasPassword
            ? 'Opens the Tevrin sign-in service. Changing your password signs you out everywhere else.'
            : 'Opens the Tevrin sign-in service, so you can sign in with your email too. Setting a password signs you out everywhere else.'}
        </p>
        <div>
          <a href={passwordUrl} className={buttonClasses('secondary')} aria-describedby="password-hint">
            {hasPassword ? 'Change password' : 'Set a password'}
          </a>
        </div>
      </div>
    )
  } else {
    password = (
      <p className="text-sm text-muted-foreground" data-testid="password-unavailable">
        Passwords can&apos;t be changed on this server. Ask an admin.
      </p>
    )
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Security" description="How you sign in to Tevrin." />

      {githubError && (
        <Alert tone="error" role="alert" title="GitHub linking failed">
          <p>{githubFailureMessage(githubError.reason)}</p>
        </Alert>
      )}

      <section aria-labelledby="password-title" className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
        <h2 id="password-title" className="text-lg">
          Password
        </h2>
        {password}
      </section>

      <section aria-labelledby="github-title" className={cn(panelClass, 'p-4')}>
        <h2 id="github-title" className="mb-2 text-lg">
          Sign in with GitHub
        </h2>
        {user.githubLinked ? (
          <p className="text-sm">Your GitHub account is linked. You can sign in with GitHub.</p>
        ) : providers.data?.github ? (
          <>
            <p className="mb-3 text-sm text-muted-foreground">Link GitHub to sign in with it as this account.</p>
            <a href={githubLinkHref(SECURITY_RETURN_URL)} className={buttonClasses('secondary')}>
              Link GitHub
            </a>
          </>
        ) : (
          <p className="text-sm text-muted-foreground">GitHub sign-in isn&apos;t configured on this server.</p>
        )}
      </section>
    </div>
  )
}
