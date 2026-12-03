import { withGitHost, type GitHostTerms } from "../git-host";
import { detailValue, type ApiError, type StackViolation } from "./api-error";
import { errorMessages } from "./codes";

/**
 * SPEC §6 STACK_INCOMPATIBLE: "These stack choices don't work together: {reasons}." The reasons are the violations'
 * reason texts (each once), or the generic copy when the server sent none.
 */
export function stackIncompatibleMessage(violations: readonly StackViolation[]): string {
  const reasons = [...new Set(violations.map((v) => v.reason.trim().replace(/\.$/, "")).filter(Boolean))];
  return reasons.length === 0
    ? errorMessages.STACK_INCOMPATIBLE
    : `These stack choices don't work together: ${reasons.join("; ")}.`;
}

const profileLayerWords: Readonly<Record<string, string>> = {
  frontend: "Frontend",
  backend: "Backend",
  data: "Data",
  vcs: "Version control",
  hosts: "Hosts",
};

/**
 * SPEC §6 STACK_PROFILE_INCOMPLETE: "Answer these before approving: {layers}." The layers are the ProblemDetails
 * `details` (`backend`, …), named as the Analysis page names them.
 */
export function stackProfileIncompleteMessage(layers: readonly string[]): string {
  const names = layers.map((l) => profileLayerWords[l.trim().toLowerCase()] ?? l.trim()).filter(Boolean);
  return errorMessages.STACK_PROFILE_INCOMPLETE.replace("{layers}", names.length > 0 ? names.join(", ") : "the layers that need your input");
}

/**
 * ROLLBACK_BLOCKED has several reasons (FR-45); the server names the release-related ones in its title or in a
 * `reason: …` detail. Only the reasons are matched here, never a tag (tags may carry a suffix such as `v6-aide.2`).
 */
export const rollbackBlockedMessages = {
  versionReleased:
    "This version is released and closed, so it can't be rolled back. Start a new version to make changes.",
  releasePartiallyApplied:
    "A rollback isn't possible because the release is partially applied: it's awaiting its merge on the Git host, or it was merged or tagged but didn't finish. Merge or close the pull or merge request, or retry the release, first.",
  /**
   * Shown before asking: the release is awaiting its merge on the Git host (FR-65; the API says
   * release_partially_applied). Host-aware (FR-140): show it through rollbackAwaitingMergeMessage().
   */
  awaitingMerge:
    "A rollback isn't possible while the release is awaiting its merge on {host} (the release is partially applied). Merge or close the {pr} first.",
  releaseRunning:
    "A rollback isn't possible while a release is merging and tagging. Wait for it to finish, then try again.",
} as const;

/** FR-65, FR-140: rollbackBlockedMessages.awaitingMerge naming the project's Git host (default GitHub). */
export function rollbackAwaitingMergeMessage(host?: GitHostTerms): string {
  return withGitHost(rollbackBlockedMessages.awaitingMerge, host);
}

export function rollbackBlockedMessage(error: ApiError): string | null {
  const reason = `${detailValue(error, "reason") ?? ""} ${error.message}`.toLowerCase();
  if (/version[ _-]released/.test(reason)) {
    return rollbackBlockedMessages.versionReleased;
  }
  if (/partially[ _-]applied/.test(reason)) {
    return rollbackBlockedMessages.releasePartiallyApplied;
  }
  if (/release is (merging|running)|release_running/.test(reason)) {
    return rollbackBlockedMessages.releaseRunning;
  }
  return null;
}

/** FR-58: the `reason` values of RESTORE_NOT_ALLOWED (backend RestoreReasons). */
export const restoreReasons = [
  "stage_completed",
  "stage_not_reached",
  "other_release_version",
  "corrupted",
  "releasing",
] as const;

export type RestoreReason = (typeof restoreReasons)[number];

/**
 * FR-58: why a version can't be restored, per reason. `stage` is the stage that produces the type ("Specification").
 * Used both for the hidden action's explanation and for a 409 RESTORE_NOT_ALLOWED from the server.
 */
export function restoreNotAllowedMessage(reason: RestoreReason, stage: string): string {
  switch (reason) {
    case "stage_completed":
      return `${stage} is complete. Roll back the project to change it.`;
    case "stage_not_reached":
      return `${stage} hasn't been reached yet in this version.`;
    case "other_release_version":
      return "Only versions of the release version in development can be restored. Older release versions are read-only.";
    case "corrupted":
      return "This version failed its integrity check, so it can't be restored.";
    case "releasing":
      return "The project is being released, so nothing can be restored until the release finishes.";
  }
}

export function isRestoreReason(value: unknown): value is RestoreReason {
  return typeof value === "string" && (restoreReasons as readonly string[]).includes(value);
}
