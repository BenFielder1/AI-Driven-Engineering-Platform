import { panelClass } from '../../components/shared/panel-class'
import { PageHeader } from '../../components/ui/states'
import { isAdmin } from '../../lib/permissions'
import { cn } from '../../lib/utils'
import { CommitCreditPreference } from '../account/commit-credit-preference'
import { EmailVerificationSection } from '../account/email-verification-section'
import { useCurrentUser } from '../auth/auth-api'
import { NotificationPreferencesSection } from '../notifications/notification-preferences-section'
import { AvatarSection } from './avatar-section'
import { ProfileNameForm } from './profile-name-form'

/**
 * /settings/profile (FR-587, FR-589; was /account): picture, display name, email (read-only, with its verification
 * state, FR-483) and commit credit (FR-177). FR-595: the system role shows here only to an admin. The notification
 * mute list (FR-47) stays here until Settings → Notifications replaces it (FR-591, M123).
 */
export function ProfilePage() {
  const user = useCurrentUser()
  if (!user) {
    return null
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="Profile" description="How you appear in Tevrin, and the email your account uses." />
      <AvatarSection user={user} />
      <ProfileNameForm user={user} />
      <EmailVerificationSection user={user} />
      {isAdmin(user) && (
        <section aria-labelledby="system-role-title" className={cn(panelClass, 'p-4')}>
          <h2 id="system-role-title" className="mb-2 text-lg">
            System role
          </h2>
          <p className="text-sm">
            Admin. You can open the Admin pages and manage every project, user and integration on this server.
          </p>
        </section>
      )}
      <CommitCreditPreference user={user} />
      <NotificationPreferencesSection />
    </div>
  )
}
