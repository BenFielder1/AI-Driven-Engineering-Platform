import { Alert } from '../../components/ui/alert'
import { buttonClasses } from '../../components/ui/button-classes'
import { PageHeader } from '../../components/ui/states'
import { githubFailureMessage } from '../../lib/errors'
import { githubLinkHref, useAuthProviders, useCurrentUser } from '../auth/auth-api'
import { NotificationPreferencesSection } from '../notifications/notification-preferences-section'
import { ApiTokensSection } from './api-tokens-section'
import { CommitCreditPreference } from './commit-credit-preference'
import { EmailVerificationSection } from './email-verification-section'
import { panelClass } from '../../components/shared/panel-class'
import { cn } from '../../lib/utils'

const roleLabel = { admin: 'Admin', user: 'User' } as const

/** /account: profile and system role (FR-3), email verification (FR-483), linked GitHub (FR-2), commit credit (FR-177), notification preferences (§2, FR-47), API tokens (FR-4). */
export function AccountPage({ githubError }: { githubError?: { reason?: string } }) {
  const user = useCurrentUser()
  const providers = useAuthProviders()

  if (!user) {
    return null
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Account" />

      {githubError && (
        <Alert tone="error" role="alert" title="GitHub linking failed">
          <p>{githubFailureMessage(githubError.reason)}</p>
        </Alert>
      )}

      <section aria-labelledby="profile-title" className={cn(panelClass, 'p-5')}>
        <h2 id="profile-title" className="mb-4 text-lg">
          Profile
        </h2>
        <div className="flex items-start gap-4">
          {user.avatarUrl && <img src={user.avatarUrl} alt="" className="h-14 w-14 rounded-full" />}
          <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
            <dt className="text-muted-foreground">Name</dt>
            <dd className="break-words">{user.name}</dd>
            <dt className="text-muted-foreground">Email</dt>
            <dd className="break-all">{user.email}</dd>
            <dt className="text-muted-foreground">System role</dt>
            <dd>{roleLabel[user.systemRole]}</dd>
          </dl>
        </div>
      </section>

      <EmailVerificationSection user={user} />

      <section aria-labelledby="github-title" className={cn(panelClass, 'p-5')}>
        <h2 id="github-title" className="mb-2 text-lg">
          GitHub
        </h2>
        {user.githubLinked ? (
          <p className="text-sm">Your GitHub account is linked. You can sign in with GitHub.</p>
        ) : providers.data?.github ? (
          <>
            <p className="mb-3 text-sm text-muted-foreground">Link GitHub to sign in with it as this account.</p>
            <a href={githubLinkHref('/account')} className={buttonClasses('secondary')}>
              Link GitHub
            </a>
          </>
        ) : (
          <p className="text-sm text-muted-foreground">GitHub sign-in isn&apos;t configured on this server.</p>
        )}
      </section>

      <CommitCreditPreference user={user} />

      <NotificationPreferencesSection />

      <ApiTokensSection />
    </div>
  )
}
