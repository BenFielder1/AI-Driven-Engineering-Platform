import { errorMessages } from "./codes";

/** FR-2: `reason` on `/login?error=GITHUB_AUTH_FAILED&reason=…` (see backend Auth/GitHubAuth.cs). */
export const githubFailureMessages: Readonly<Record<string, string>> = {
  link_required:
    "An account with this GitHub email already exists. Sign in with your password, then link GitHub from your account page.",
  oauth_failed: "GitHub sign-in didn't complete. Try again.",
  email_required:
    "GitHub didn't share a verified email address. Add one to your GitHub account and try again.",
  already_linked:
    "This GitHub account is already linked to another Tevrin user.",
  link_session:
    "Your session ended while linking GitHub. Sign in and try linking again.",
  link_failed: "We couldn't link your GitHub account. Try again.",
  access_denied: "GitHub authorization was cancelled.",
  account_create_failed:
    "We couldn't create an account from your GitHub profile. Try again, or register with email.",
};

/**
 * FR-71: the codes a refused repo tool call records (`ToolCallDto.error`, backend RepoTools), as the result shown in a
 * run's tool log. They are tool results, not endpoint errors, so they live beside `errorMessages` rather than in it.
 */
export const toolCallErrorMessages = {
  UNSAFE_PATH: "Refused: the path is outside the repository or hidden",
  TOOL_LIMIT: "Refused: the run reached its tool limit (25 calls or 400 KB read)",
  NOT_FOUND: "Refused: no such file or directory",
  INVALID_ARGUMENT: "Refused: the arguments were invalid",
  SEARCH_TIMEOUT: "Refused: the search took too long",
  FILE_TOO_LARGE: "Refused: the file is too large to read",
} as const satisfies Record<string, string>;

/** A refused tool call's result in words, with its code, e.g. "Refused: … (UNSAFE_PATH)". */
export function toolCallErrorMessage(code: string): string {
  const copy: string | undefined = (toolCallErrorMessages as Readonly<Record<string, string>>)[code];
  return copy ? `${copy} (${code})` : `Refused (${code})`;
}

export function githubFailureMessage(reason: string | undefined): string {
  return (
    (reason ? githubFailureMessages[reason] : undefined) ??
    errorMessages.GITHUB_AUTH_FAILED
  );
}

/** Git host names for GIT_AUTH_FAILED's `provider` (FR-131, FR-134). */
const gitHostNames: Readonly<Record<string, string>> = { gitlab: "GitLab", bitbucket: "Bitbucket" };

/**
 * FR-131, FR-134: `reason` on `?error=GIT_AUTH_FAILED&reason=…&provider=gitlab|bitbucket` (backend GitLab/GitLabSignIn.cs,
 * Bitbucket/BitbucketSignIn.cs,
 * Tevrin.Domain/GitHosts/GitSignInRules.cs). `{host}` is the Git host's name.
 */
export const gitHostFailureMessages: Readonly<Record<string, string>> = {
  access_denied: "{host} authorization was cancelled.",
  state: "The {host} sign-in expired or was started in another browser. Try again.",
  instance_unavailable: "That {host} instance is disabled or no longer set up for sign-in. Ask an administrator.",
  token_exchange: "{host} didn't accept the sign-in. Try again.",
  host_not_allowed: "That {host} address isn't allowed. Ask an administrator to check the instance.",
  email_required:
    "{host} didn't share a verified email address. Verify an email on your {host} account, or register with email first.",
  already_linked: "This {host} account is already linked to another Tevrin user.",
  link_session: "Your session ended while connecting {host}. Sign in and try again.",
  account_create_failed: "We couldn't create an account from your {host} profile. Try again, or register with email.",
  connection_failed: "Signed in, but we couldn't save your {host} connection. Connect it again from Connections.",
  busy: "Too many sign-ins are in progress. Try again in a minute.",
};

/** Reasons whose copy differs per host (Bitbucket Cloud has one OAuth consumer, not instances; FR-134). */
const gitHostFailureOverrides: Readonly<Record<string, Readonly<Record<string, string>>>> = {
  bitbucket: {
    instance_unavailable:
      "Bitbucket sign-in isn't set up here any more (the OAuth consumer was removed). Ask an administrator, or sign in another way.",
  },
};

/** SPEC §6 GIT_AUTH_FAILED: "Signing in with {host} didn't complete. Try again.", or the reason's specific copy. */
export function gitHostFailureMessage(provider: string | undefined, reason: string | undefined): string {
  const host = (provider ? gitHostNames[provider] : undefined) ?? "your Git host";
  const override = provider && reason ? gitHostFailureOverrides[provider]?.[reason] : undefined;
  const copy =
    override ?? (reason ? gitHostFailureMessages[reason] : undefined) ?? "Signing in with {host} didn't complete. Try again.";
  const text = copy.replaceAll("{host}", host);
  return text.charAt(0).toUpperCase() + text.slice(1);
}

/**
 * FR-538: the copy `/login?error=…` shows above **Try again**: `SIGN_IN_FAILED` (the OIDC callback or a Git-host link
 * completion failed, FR-535), and a Git-host sign-in failure (`GITHUB_AUTH_FAILED`, `GIT_AUTH_FAILED` with `reason` and
 * `provider`). Any other value reads as `SIGN_IN_FAILED`.
 */
export function signInFailureCopy(
  error: string,
  reason: string | undefined,
  provider: string | undefined,
): { title: string; message: string } {
  if (error === "GITHUB_AUTH_FAILED") {
    return { title: "GitHub sign-in failed", message: githubFailureMessage(reason) };
  }
  if (error === "GIT_AUTH_FAILED") {
    return { title: "Sign-in didn't complete", message: gitHostFailureMessage(provider, reason) };
  }
  return { title: "Sign-in didn't complete", message: errorMessages.SIGN_IN_FAILED };
}

/**
 * SPEC §6 CONNECTION_SCOPE_INSUFFICIENT: "This token is missing permissions: {missing}." (`details` lists them). FR-134:
 * Bitbucket may also name scopes Tevrin couldn't confirm (`unverifiableScopes`; a token is saved only when all are
 * verified), with what to do instead.
 */
export function connectionScopeMessage(
  missing: readonly string[],
  unverifiable: readonly string[] = [],
  oauthAvailable = true,
): string {
  const scopes = missing.map((m) => m.trim()).filter(Boolean);
  const unconfirmed = unverifiable.map((m) => m.trim()).filter(Boolean);
  const parts: string[] = [];
  if (scopes.length > 0) {
    parts.push(`This token is missing permissions: ${scopes.join(", ")}.`);
  }
  if (unconfirmed.length > 0) {
    parts.push(
      oauthAvailable
        ? `Tevrin couldn't confirm these permissions: ${unconfirmed.join(", ")}. Connect with Bitbucket (OAuth) instead, or create a repository in your workspace first so Tevrin can check them, then try again.`
        : `Tevrin couldn't confirm these permissions: ${unconfirmed.join(", ")}. Create a repository in the workspace first so Tevrin can check them, then try again.`,
    );
  }
  return parts.length === 0 ? errorMessages.CONNECTION_SCOPE_INSUFFICIENT : parts.join(" ");
}

export type TrackerCopyCode =
  | "TRACKER_NOT_CONNECTED"
  | "TRACKER_QUERY_INVALID"
  | "TRACKER_RATE_LIMITED"
  | "TRACKER_IMPORT_FAILED"
  | "SOURCE_ITEMS_TOO_LARGE";

/** SPEC §6: the tracker codes whose copy has placeholders. The server composes them in full, so its title wins. */
export const composedTrackerCodes: ReadonlySet<string> = new Set<TrackerCopyCode>([
  "TRACKER_NOT_CONNECTED",
  "TRACKER_QUERY_INVALID",
  "TRACKER_RATE_LIMITED",
  "TRACKER_IMPORT_FAILED",
  "SOURCE_ITEMS_TOO_LARGE",
]);

/** SPEC §6: tracker copy with its placeholders filled. No placeholder ever reaches the screen. */
export function trackerCopy(code: TrackerCopyCode, tracker?: string | null, detail?: string | null): string {
  const d = detail?.trim() ?? "";
  switch (code) {
    case "TRACKER_NOT_CONNECTED":
      return errorMessages.TRACKER_NOT_CONNECTED.replace("{tracker}", tracker ?? "this tracker");
    case "TRACKER_QUERY_INVALID":
      return errorMessages.TRACKER_QUERY_INVALID.replace("{tracker}", tracker ?? "The tracker").replace("{detail}", d === "" ? "the query is invalid" : d);
    case "TRACKER_RATE_LIMITED":
      return errorMessages.TRACKER_RATE_LIMITED.replace("{tracker}", tracker ?? "The tracker");
    case "TRACKER_IMPORT_FAILED":
      return errorMessages.TRACKER_IMPORT_FAILED.replace("{tracker}", tracker ?? "the tracker").replace(
        "{detail}",
        d === "" ? "it returned an error or couldn't be reached." : d,
      );
    case "SOURCE_ITEMS_TOO_LARGE":
      return errorMessages.SOURCE_ITEMS_TOO_LARGE.replace(" ({size} of {limit})", "");
  }
}
