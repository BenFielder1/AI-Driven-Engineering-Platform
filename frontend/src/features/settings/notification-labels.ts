import type { Schemas } from '../../api/client'

/**
 * FR-591, FR-592 (1.1.0), SPEC §4.142: the words of Settings → Notifications. The table itself comes from the API
 * (`GET /api/me/notification-rules`), so this module holds only copy: a label and a one-line description per event, the
 * group headings, the email choices and the email status notices.
 */

export type NotificationRuleEvent = Schemas['NotificationRuleEvent']
export type NotificationRuleGroup = Schemas['NotificationRuleGroup']
export type EmailDelivery = Schemas['EmailDelivery']
export type NotificationEmailStatus = Schemas['NotificationEmailStatus']

export const ruleEventCopy: Record<NotificationRuleEvent, { label: string; description: string }> = {
  gate_required: { label: 'Gate opened', description: 'A gate is waiting for a decision.' },
  gate_reminder: { label: 'Gate reminder', description: 'A gate has waited for 24 hours.' },
  gate_overdue: { label: 'Gate overdue', description: 'A gate is past its deadline.' },
  artifact_ready: { label: 'Artefact ready for review', description: 'An agent finished an artefact that needs a review.' },
  stack_profile_ready: { label: 'Stack recommendation ready', description: 'The stack analysis is ready to approve.' },
  release_awaiting_merge: { label: 'Release waiting for a merge', description: 'A release pull request needs merging.' },
  input_required: { label: 'Input needed', description: 'A run is waiting for an answer from you.' },
  budget_exceeded: { label: 'Budget reached', description: 'A run reached its budget and is waiting.' },
  tool_approval: { label: 'Tool approval', description: 'An agent wants to use a tool that needs approval.' },
  run_failed: { label: 'Run failed', description: 'A run stopped with an error.' },
  tracker_import_failed: { label: 'Tracker import failed', description: 'Items from an issue tracker couldn’t be imported.' },
  step_blocked: { label: 'Step blocked', description: 'A step can’t go on without help.' },
  run_finished: { label: 'Run finished', description: 'A run completed.' },
  run_paused_reminder: { label: 'Paused run reminder', description: 'A run has been paused for a while.' },
  review_completed: { label: 'Review finished', description: 'The review of a version is done.' },
  release_completed: { label: 'Released', description: 'A version was released.' },
  release_failed: { label: 'Release failed', description: 'A release didn’t complete.' },
  rollback: { label: 'Rolled back', description: 'A project went back to an earlier version.' },
  deployment_failed: { label: 'Deployment failed', description: 'A deployment didn’t complete.' },
  preview_ready: { label: 'Preview ready', description: 'A preview deployment is ready to open.' },
  database_provisioning_failed: { label: 'Database setup failed', description: 'A database couldn’t be created.' },
  database_expiring: { label: 'Database expiring', description: 'A temporary database will be removed soon.' },
  migration_failed: { label: 'Migration failed', description: 'A database migration didn’t complete.' },
  deployment_target_attention: { label: 'Deployment target needs attention', description: 'A deployment target needs a fix.' },
  connection_invalid: { label: 'Connection stopped working', description: 'One of your own connections needs reconnecting.' },
  llm_binding_cleared: { label: 'Model connection removed', description: 'A project lost the LLM connection it used.' },
  git_binding_cleared: { label: 'Repository connection removed', description: 'A project lost its Git connection.' },
  model_retiring: { label: 'Model retiring', description: 'A model a project uses will be retired.' },
  contract_version_published: { label: 'New contract version', description: 'A workflow an app uses has a new contract version.' },
  report_outcome: { label: 'Report outcome', description: 'A report you sent has been reviewed.' },
  password_changed: { label: 'Password changed', description: 'Your account’s password was changed or set.' },
  app_connected: { label: 'New app connected', description: 'An app was given access to your account.' },
  registration_changed: { label: 'App registration changed', description: 'An app’s sign-in registration changed.' },
}

export const ruleGroupLabels: Record<NotificationRuleGroup, string> = {
  waiting_for_you: 'Waiting for you',
  runs: 'Runs',
  releases_and_deployments: 'Releases and deployments',
  connections_and_account: 'Connections and account',
  security: 'Security',
}

export const emailDeliveryLabels: Record<EmailDelivery, string> = {
  off: 'Off',
  now: 'Immediately',
  digest: 'Daily digest',
}

export const emailDeliveries = ['off', 'now', 'digest'] as const satisfies readonly EmailDelivery[]

/** §4.142: "Email needs SMTP and a verified address; otherwise its column says what is missing." */
export const emailStatusCopy: Record<Exclude<NotificationEmailStatus, 'ready'>, { title: string; body: string }> = {
  smtp_not_configured: {
    title: 'Email isn’t set up on this instance',
    body: 'Your email choices are kept, and they apply once an admin sets up email.',
  },
  address_not_verified: {
    title: 'Verify your email address to get emails',
    body: 'Your email choices are kept, and they apply once your address is verified.',
  },
}

/** Who an actionable event reaches (D-1.1.0-27): only the members who can act on it. */
export function requiredRoleLabel(role: Schemas['ProjectRole'] | null | undefined): string | null {
  switch (role) {
    case 'owner':
      return 'Owners only'
    case 'contributor':
      return 'Contributors and Owners only'
    default:
      return null
  }
}

/** The digest's local hour, e.g. 8 → "08:00". */
export const digestTime = (hour: number) => `${String(hour).padStart(2, '0')}:00`

/** Why a Security row can't be changed. */
export const lockedReason = 'Security notices are always on, in the app and by email.'

/** The client mirror of the server rule (D-1.1.0-27): the digest lists unread in-app notices. */
export const digestNeedsInAppMessage =
  'The daily digest lists in-app notices. Turn the in-app notice on, or choose Immediately or Off.'
