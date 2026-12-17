import { withGitHost } from "../git-host";
import { errorMessages, type ErrorCode } from "./codes";
import { integrationContextMessages } from "./context-copy-integrations";
import { marketplaceContextMessages } from "./context-copy-marketplace";
import { projectContextMessages } from "./context-copy-projects";
import { settingsContextMessages } from "./context-copy-settings";

/**
 * Context-specific copy for codes whose generic message is misleading in a particular action (still the one place
 * for error copy, CLAUDE.md rule 4). Pass the context to `errorMessage(error, context)`.
 */
export const contextualErrorMessages = {
  ...projectContextMessages,
  ...integrationContextMessages,
  ...marketplaceContextMessages,
  ...settingsContextMessages,
} as const satisfies Record<string, Partial<Record<ErrorCode, string>>>;

export type ErrorContext = keyof typeof contextualErrorMessages;

/**
 * Contexts whose UPSTREAM_RATE_LIMITED copy names the Retry-After wait instead of "a few minutes" (Bitbucket's hourly
 * budget can hold requests back for longer, FR-135).
 */
export const retryAfterContexts: ReadonlySet<ErrorContext> = new Set<ErrorContext>([
  "bitbucketConnection",
  "platformConnection",
  "trackerBrowse",
  "bitbucketRepos",
  "createBitbucketRepo",
  "createProjectBitbucket",
  "gitBindingBitbucket",
  "detectStackBitbucket",
]);

/** Contexts whose RATE_LIMITED copy is followed by the Retry-After wait when the API sends one (FR-498 test pings). */
export const rateLimitWaitContexts: ReadonlySet<ErrorContext> = new Set<ErrorContext>(["appWebhookTest", "avatarUpload", "personalChannelTest"]);

/** Copy for a code, preferring the context's override. */
export function messageFor(code: ErrorCode, context?: ErrorContext): string {
  const overrides: Partial<Record<ErrorCode, string>> | undefined = context
    ? contextualErrorMessages[context]
    : undefined;
  return withGitHost(overrides?.[code] ?? errorMessages[code]);
}
