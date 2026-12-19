import type { FieldValues, Path, UseFormSetError } from "react-hook-form";

import { ApiError, detailValue } from "./api-error";
import type { ErrorCode } from "./codes";
import { contextualErrorMessages, messageFor, rateLimitWaitContexts, retryAfterContexts, type ErrorContext } from "./contexts";
import { llmRefusalMessage } from "./llm-refusal";
import { composedTrackerCodes, connectionScopeMessage, trackerCopy, type TrackerCopyCode } from "./integrations";
import { deploymentGroupInvalidMessage, withPlanDetail, withPlatform } from "./platform";
import { rollbackBlockedMessage, stackIncompatibleMessage, stackProfileIncompleteMessage } from "./resources";

/**
 * FR-142: copy for a failed platform connection call. A provider's own context wins (Vercel's team tokens, Cloudflare's
 * cfat_ refusal, Railway's workspace id), then the shared platform copy with `{provider}` filled in.
 */
export function platformConnectionMessage(error: unknown, provider: { id: string; name: string }): string {
  const own = `${provider.id}Connection`;
  const providerContext = Object.hasOwn(contextualErrorMessages, own) ? (own as ErrorContext) : undefined;
  const code = error instanceof ApiError ? error.errorCode : null;
  const overrides: Partial<Record<ErrorCode, string>> | undefined = providerContext
    ? contextualErrorMessages[providerContext]
    : undefined;
  const context = code !== null && overrides?.[code] ? providerContext : "platformConnection";
  return errorMessage(error, context).replaceAll("{provider}", provider.name);
}

/** FR-169: copy for a failed browse call, naming the tracker. */
export function trackerBrowseMessage(error: unknown, tracker: string): string {
  return errorMessage(error, "trackerBrowse").replaceAll("{tracker}", tracker);
}
/** "42 seconds" / "3 minutes" for a Retry-After wait. */
function waitCopy(seconds: number): string {
  if (seconds < 120) {
    return `${String(seconds)} second${seconds === 1 ? "" : "s"}`;
  }
  return `${String(Math.ceil(seconds / 60))} minutes`;
}

/**
 * 501 NOT_IMPLEMENTED: a contract stub whose backend hasn't landed yet (ApiProblems.NotImplementedCode; not a domain
 * code, so it isn't in `errorMessages` and maps by status).
 */
export const notImplementedMessage = "This isn't available yet. It arrives in a later Tevrin update.";

/** User-facing copy for any thrown error; `context` selects overrides from `contextualErrorMessages`. */
export function errorMessage(error: unknown, context?: ErrorContext): string {
  if (error instanceof ApiError) {
    if (error.errorCode === "RATE_LIMITED" && error.retryAfterSeconds) {
      const s = error.retryAfterSeconds;
      // A context's own copy wins; those in `rateLimitWaitContexts` also name the Retry-After wait.
      const override = context ? (contextualErrorMessages[context] as Partial<Record<ErrorCode, string>>).RATE_LIMITED : undefined;
      if (override) {
        return context && rateLimitWaitContexts.has(context) ? `${override} You can try again in ${waitCopy(s)}.` : override;
      }
      return `Too many attempts. Try again in ${String(s)} second${s === 1 ? "" : "s"}.`;
    }
    if (error.errorCode === "GITHUB_RATE_LIMITED" && error.retryAfterSeconds) {
      return `GitHub's rate limit was reached. Try again in ${waitCopy(error.retryAfterSeconds)}.`;
    }
    if (context === "createArtifactDraft" && error.errorCode === "CONFLICT") {
      const latest = detailValue(error, "latestVersion");
      if (latest && /^\d+$/.test(latest)) {
        return `Someone saved a newer version (v${latest}) while you were editing. Your text is kept here: copy it, then cancel and edit again to start from v${latest}.`;
      }
    }
    if (
      error.errorCode === "UPSTREAM_RATE_LIMITED" &&
      error.retryAfterSeconds &&
      context &&
      retryAfterContexts.has(context)
    ) {
      return messageFor("UPSTREAM_RATE_LIMITED", context).replace(
        "in a few minutes",
        `in ${waitCopy(error.retryAfterSeconds)}`,
      );
    }
    if (error.errorCode === "CONNECTION_SCOPE_INSUFFICIENT") {
      const override: Partial<Record<ErrorCode, string>> | undefined = context
        ? contextualErrorMessages[context]
        : undefined;
      if (override?.CONNECTION_SCOPE_INSUFFICIENT) {
        return override.CONNECTION_SCOPE_INSUFFICIENT;
      }
      return connectionScopeMessage(error.details, error.unverifiableScopes);
    }
    if (error.errorCode === "STACK_INCOMPATIBLE") {
      return stackIncompatibleMessage(error.violations);
    }
    // FR-610: a refusal that names its agents says what each needs.
    const refusal = llmRefusalMessage(error);
    if (refusal) {
      return refusal;
    }
    if (error.errorCode === "ROLLBACK_BLOCKED") {
      const blocked = rollbackBlockedMessage(error);
      if (blocked) {
        return blocked;
      }
    }
    if (error.errorCode === "DEPLOYMENT_GROUP_INVALID") {
      return deploymentGroupInvalidMessage(error);
    }
    if (error.errorCode === "STACK_PROFILE_INCOMPLETE") {
      return stackProfileIncompleteMessage(error.details);
    }
    if (error.errorCode && composedTrackerCodes.has(error.errorCode)) {
      return error.message.startsWith("Request failed with HTTP")
        ? trackerCopy(error.errorCode as TrackerCopyCode)
        : error.message;
    }
    if (error.errorCode === "SOURCE_ARTIFACT_MISSING") {
      // D-0.8.0-19: the problem's `reason` is the missing artifact's title; no placeholder reaches the screen.
      const artifact = error.reason?.trim() ?? "";
      return messageFor("SOURCE_ARTIFACT_MISSING", context).replaceAll("{artifact}", artifact === "" ? "the source artifact" : artifact);
    }
    if (error.errorCode === "INVALID_STATE") {
      const reason = error.message.startsWith("Request failed with HTTP") ? "" : error.message.trim();
      if (reason) {
        return `This can't be done right now. ${/[.!?]$/.test(reason) ? reason : `${reason}.`}`;
      }
    }
    if (error.errorCode) {
      const generic = error.message.startsWith("Request failed with HTTP");
      return withPlanDetail(
        error.errorCode,
        withPlatform(messageFor(error.errorCode, context), error.platform),
        generic ? null : error.message,
      );
    }
    if (error.status === 501) {
      return notImplementedMessage;
    }
    return "Something went wrong on our side. Try again.";
  }
  if (error instanceof TypeError) {
    return "We couldn't reach the server. Check your connection and try again.";
  }
  return "Something went wrong. Try again.";
}

/**
 * The server's reasons behind an error, for codes where they help the user act (PHASE_PRECONDITION_FAILED lists the
 * unmet entry conditions, FR-11; INVALID_PLAN every broken plan rule, FR-29). Falls back to the ProblemDetails title
 * when there are no `details`.
 */
const codesWithReasons: readonly ErrorCode[] = [
  "PHASE_PRECONDITION_FAILED",
  "INVALID_PLAN",
];

export function errorReasons(error: unknown): string[] {
  if (
    !(error instanceof ApiError) ||
    error.errorCode === null ||
    !codesWithReasons.includes(error.errorCode)
  ) {
    return [];
  }
  if (error.details.length > 0) {
    return [...error.details];
  }
  return error.message ? [error.message] : [];
}
/**
 * Maps a VALIDATION `errors` dictionary onto React Hook Form fields (keys compared case-insensitively).
 * Returns the messages that didn't match a known field so the caller can show them in the summary.
 */
export function applyFieldErrors<T extends FieldValues>(
  error: unknown,
  setError: UseFormSetError<T>,
  fields: readonly Path<T>[],
): string[] {
  if (!(error instanceof ApiError)) {
    return [];
  }
  const unmatched: string[] = [];
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    const field = fields.find((f) => f.toLowerCase() === key.toLowerCase());
    const message = messages.join(" ");
    if (field) {
      setError(field, { type: "server", message });
    } else if (message) {
      unmatched.push(message);
    }
  }
  return unmatched;
}
