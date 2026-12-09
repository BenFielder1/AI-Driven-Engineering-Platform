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
  /** POST /api/auth/verify-email/confirm (FR-483, D-1.0.0-61): the /verify-email page. */
  verifyEmailLink: {
    LINK_USED: "This verification link has already been used. If it was you, your email is already verified.",
    LINK_EXPIRED: "This verification link has expired. Ask for a new one on your Account page.",
    NOT_FOUND:
      "This verification link isn't valid. Open the newest link from the email, or ask for a new one on your Account page.",
    RATE_LIMITED: "Too many attempts from this network. Wait a few minutes, then open the link again.",
  },
  /** POST /api/admin/users/{id}/verify-email (FR-483). */
  adminVerifyEmail: {
    NOT_FOUND: "That user no longer exists.",
  },
  /** POST /api/admin/official-packs/{slug}/unlist | list (FR-484). */
  officialPackListing: {
    NOT_FOUND: "That official pack isn't on this instance.",
    CONFLICT: "The listing changed at the same time. Reload the page and try again.",
  },
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;
