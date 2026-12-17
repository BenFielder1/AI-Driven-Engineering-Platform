import type { ErrorCode } from "./codes";

/**
 * 1.1.0 M123 (FR-591, FR-592): context-specific copy for Settings → Notifications. Merged into `contextualErrorMessages`
 * in ./contexts.ts. Import from `@/lib/errors`, never from here.
 */
export const settingsContextMessages = {
  /** PUT /api/me/notification-rules (FR-591): browser session only. */
  notificationRules: {
    VALIDATION: "Some choices can't be saved. Check the highlighted rows.",
    FORBIDDEN: "Notification rules can only be changed from a signed-in browser session.",
  },
  /**
   * POST and PATCH /api/me/notification-channels (FR-592). `{max}` is the instance's limit (`maxPersonalChannels`), filled
   * in by `personalChannelErrorMessage`.
   */
  personalChannel: {
    VALIDATION: "Check the channel's address and events.",
    LIMIT_EXCEEDED: "You can have at most {max} personal channels. Remove one first.",
    NOT_FOUND: "This channel no longer exists. The list now shows your current channels.",
    FORBIDDEN: "Personal channels can only be changed from a signed-in browser session.",
  },
  /** POST /api/me/notification-channels/{id}/test (FR-592): at most 5 a minute. */
  personalChannelTest: {
    RATE_LIMITED: "You've sent several test messages in the last minute. Wait a moment, then try again.",
    NOT_FOUND: "This channel no longer exists. The list now shows your current channels.",
    FORBIDDEN: "Test messages can only be sent from a signed-in browser session.",
  },
  /** DELETE /api/me/notification-channels/{id} (FR-592). */
  personalChannelDelete: {
    NOT_FOUND: "This channel was already removed. The list now shows your current channels.",
    FORBIDDEN: "Personal channels can only be removed from a signed-in browser session.",
  },
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;
