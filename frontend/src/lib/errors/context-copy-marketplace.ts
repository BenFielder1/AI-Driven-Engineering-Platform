import type { ErrorCode } from "./codes";

/**
 * 1.0.0 M101 (FR-479–FR-485, FR-522): context-specific copy for publishing, listings, invites, the marketplace and email
 * verification. Merged into `contextualErrorMessages` in ./contexts.ts.
 */
export const marketplaceContextMessages = {
  /** POST …/pack/versions (FR-479). SPEC §6 errors, worded for the Publish form. */
  publishVersion: {
    VERSION_INVALID: "Enter the version as MAJOR.MINOR.PATCH, for example 1.2.0.",
    VERSION_NOT_GREATER: "The version must be greater than every version already published or withdrawn.",
    PACK_INVALID: "Fix the pipeline's errors first.",
    PACK_SLUG_TAKEN: "That name is taken. Choose another.",
    CONFLICT: "Nothing has changed since the latest published version. Change the pack, then publish.",
    FORBIDDEN: "Only project Owners publish versions.",
  },
  /**
   * A builder save, create or delete (FR-452–FR-459). FR-624, D-1.1.0-39: on an official pack's project the first save
   * makes the project copy, and one that would leave a copy that can't run is refused with PACK_INVALID (nothing kept).
   */
  packComponentSave: {
    PACK_INVALID: "This change would leave your copy of the pack unable to run, so nothing was saved. Fix the problems listed, then save again.",
    FORBIDDEN: "Only Contributors and Owners edit this pack.",
  },
  /** POST …/pack/discard-changes (FR-624, D-1.1.0-41): Owner only; CONFLICT is a copy edited since the page loaded. */
  discardPackChanges: {
    CONFLICT: "The copy changed since you opened this page, so nothing was discarded. Check the latest changes, then try again.",
    PROJECT_KIND_MISMATCH: "This project already follows the official pack, so there is nothing to discard.",
    FORBIDDEN: "Only project Owners discard a copy's changes.",
  },
  /** PUT …/pack/listing (FR-480): CONFLICT is the stale `version`. */
  packListing: {
    CONFLICT: "Someone else changed the listing at the same time. Reload it and try again.",
    FORBIDDEN: "Only project Owners edit the listing.",
  },
  /** POST …/pack/withdraw, …/restore, …/versions/{version}/withdraw (FR-481). */
  withdrawPack: {
    CONFLICT: "That can't be done in the listing's current state. Reload the page to see the latest.",
    FORBIDDEN: "Only project Owners withdraw or restore the pack.",
  },
  /** POST / DELETE …/pack/invites (FR-482). */
  packInvites: {
    LIMIT_EXCEEDED: "You've reached the limit of 200 invited addresses. Remove some first.",
    FORBIDDEN: "Only project Owners manage the invite list.",
    NOT_FOUND: "That address isn't on the invite list any more.",
  },
  /** PATCH …/pack/secrets/{name} with `providedBy` (FR-522): CONFLICT is a data source's `base` secret. */
  packSecretProvider: {
    CONFLICT: "This secret is a data source's base address, so only the publisher can provide it.",
    FORBIDDEN: "Only project Owners say who provides a secret.",
  },
  /** POST /api/auth/verify-email (FR-483). */
  requestEmailVerification: {
    CONFLICT: "Your email is already verified, or this server can't send email. Reload the page to see which.",
    RATE_LIMITED: "You've asked for several links recently. Use the latest one, or try again tomorrow.",
  },
  /** PUT and DELETE /api/me/avatar (FR-589): at most 10 uploads per 10 minutes (D-1.1.0-26). */
  avatarUpload: {
    RATE_LIMITED: "You've changed your picture several times recently. Wait a few minutes, then try again.",
  },
  /** POST /api/auth/verify-email/confirm (FR-483, D-1.0.0-61): the /verify-email page. */
  verifyEmailLink: {
    LINK_USED: "This verification link has already been used. If it was you, your email is already verified.",
    LINK_EXPIRED: "This verification link has expired. Ask for a new one in Settings → Profile.",
    NOT_FOUND:
      "This verification link isn't valid. Open the newest link from the email, or ask for a new one in Settings → Profile.",
    RATE_LIMITED: "Too many attempts from this network. Wait a few minutes, then open the link again.",
  },
  /** POST /api/admin/users/{id}/verify-email (FR-483). */
  adminVerifyEmail: {
    NOT_FOUND: "That user no longer exists.",
  },
  /**
   * POST /api/apps/{appId}/access (FR-486, PROGRESS M102a: 404 hidden, 403 ACCESS_BLOCKED, 409 PACK_NOT_LISTED, 409
   * LIMIT_EXCEEDED, in that order).
   */
  requestAppAccess: {
    NOT_FOUND: "This workflow isn't available to you any more, so your app can't request it.",
    ACCESS_BLOCKED: "The publisher has blocked this app, so it can't request this workflow.",
    PACK_NOT_LISTED: "This workflow isn't accepting new apps right now.",
    LIMIT_EXCEEDED: "This app already uses 50 workflows, the most it can. Remove one on its Access page first.",
  },
  /** DELETE /api/apps/{appId}/access/{slug} (FR-487): CONFLICT is a blocked or revoked grant. */
  removeAppAccess: {
    CONFLICT: "This access has already ended, so there's nothing to remove. Reload the page to see its state.",
    NOT_FOUND: "This app has no access to that workflow any more.",
  },
  /** POST …/pack/access/{appId}/block | unblock (FR-487, §4.109): CONFLICT is a forbidden transition. */
  packAccessBlock: {
    CONFLICT: "That can't be done in the app's current state. Reload the page to see the latest.",
    NOT_FOUND: "That app no longer has a grant for this pack.",
    FORBIDDEN: "Only project Owners block and unblock apps.",
  },
  /** PUT / DELETE /api/apps/{appId}/access/{slug}/secrets/{name} (FR-523): browser session only. */
  appPackSecret: {
    FORBIDDEN: "Secret values can only be changed from a signed-in browser session.",
    NOT_FOUND: "The workflow's latest version no longer has this secret. Reload the page.",
  },
  /**
   * PUT /api/apps/{appId}/llm (FR-497, §4.115): an app's runs use only its owner's own connections, never the
   * publisher's or a system key. LLM_PROVIDER_UNAVAILABLE is a provider turned off on this server.
   */
  appLlmBinding: {
    CREDENTIAL_NOT_OWNER: "That connection belongs to someone else. An app's runs use only your own connections: choose one of yours.",
    NOT_FOUND: "That connection no longer exists. Choose another, or add one in Connections.",
    LLM_PROVIDER_UNAVAILABLE: "This provider is turned off on this server. Choose another provider.",
    CONFLICT: "The app was changed at the same time. Reload the page and try again.",
  },
  /** GET /api/apps/{appId}/runs (FR-500): VALIDATION is a filter the API refused (a bad subject, status or cursor). */
  appRuns: {
    VALIDATION: "One of the filters isn't valid. Check the subject, then apply the filters again.",
    NOT_FOUND: "Only the app's owner can see its runs.",
  },
  /** POST /api/pipeline-runs/{runId}/cancel from an app's run page (FR-500, FR-333). */
  cancelAppRun: {
    RUN_NOT_ACTIVE: "This run has already ended, so there's nothing to cancel. The page now shows its latest state.",
    RUN_CONTROLLED_BY_HOST: "This run is controlled by its host and can't be cancelled from here.",
    FORBIDDEN: "Only the app's owner can cancel its runs.",
  },
  /** DELETE /api/apps/{appId}/workspaces/{workspaceId} (FR-500, §4.112). */
  deleteAppWorkspace: {
    NOT_FOUND: "That workspace no longer exists: it may have been deleted already. The list now shows the current workspaces.",
  },
  /** GET /api/apps/{appId}/webhooks[/{id}/deliveries] (FR-498). */
  appWebhooks: {
    NOT_FOUND: "This webhook no longer exists, or only the app's owner can see it. Reload the page.",
  },
  /**
   * POST and PATCH /api/apps/{appId}/webhooks[/{id}] (FR-498): LIMIT_EXCEEDED is the 5-per-app limit; FORBIDDEN is a
   * personal access token (creating shows the secret, so it needs a browser session, D-1.0.0-64).
   */
  appWebhookSave: {
    VALIDATION: "Check the URL and the events: the URL must be https:// on port 443 at a public host, with at least one event.",
    LIMIT_EXCEEDED: "This app already has 5 webhooks, the most it can. Delete one first.",
    FORBIDDEN: "Webhooks can only be added from a signed-in browser session.",
    NOT_FOUND: "This webhook no longer exists. The list now shows the current webhooks.",
  },
  /** POST /api/apps/{appId}/webhooks/{id}/test (FR-498, D-1.0.0-64). */
  appWebhookTest: {
    RATE_LIMITED: "A test delivery from the last minute is still on its way. Send another once it has had a minute.",
    CONFLICT: "This webhook is paused, so it can't be tested. Resume it first.",
    NOT_FOUND: "This webhook no longer exists. The list now shows the current webhooks.",
  },
  /** POST /api/apps/{appId}/webhooks/{id}/rotate (FR-498): browser session only. */
  appWebhookRotate: {
    FORBIDDEN: "Webhook secrets can only be rotated from a signed-in browser session.",
    NOT_FOUND: "This webhook no longer exists. The list now shows the current webhooks.",
  },
  /** DELETE /api/apps/{appId}/webhooks/{id} (FR-498). */
  appWebhookDelete: {
    NOT_FOUND: "This webhook was already deleted. The list now shows the current webhooks.",
  },
  /** POST /api/admin/official-packs/{slug}/unlist | list (FR-484). */
  officialPackListing: {
    NOT_FOUND: "That official pack isn't on this instance.",
    CONFLICT: "The listing changed at the same time. Reload the page and try again.",
  },
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;
