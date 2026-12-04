/** FR-436: the user pack copy (1.0.0 §6, FR-452–FR-462). Import from `@/lib/errors`, never from here. */

import { ApiError } from "./api-error";
import { errorMessage } from "./messages";

/** §4.103: each limit `LIMIT_EXCEEDED` names in `reason`, as "the limit of {limit}" says it. */
const packLimits: Record<string, string> = {
  agents: "30 agents",
  artifacts: "50 artefact templates",
  tools: "20 tools",
  rules: "60 rules",
  rule_checks: "20 checks per rule",
  rule_examples: "20 examples per rule",
  secrets: "20 secrets",
  flows: "20 flows",
  pipelines: "5 pipelines",
  nodes: "60 nodes per pipeline",
  prompt: "60,000 characters per prompt",
  schema: "100 KB per schema",
  canvas: "500 KB per canvas",
};

/**
 * SPEC §6 LIMIT_EXCEEDED: "You've reached the limit of {limit}." with the limit the API named (`reason`), or the generic
 * line when it names none we know.
 */
export function limitExceededMessage(error: unknown): string {
  const limit = error instanceof ApiError && error.reason !== null ? packLimits[error.reason] : undefined;
  return limit ? `You've reached the limit of ${limit}.` : "You've reached this pack's limit. Remove something first.";
}

/**
 * FR-452: a component save that answered 409 CONFLICT because someone saved it first (the stale `version`), not because
 * the key is taken (a create; `fieldErrors.key`) or the component is in use (a delete; `details` lists the users).
 */
export function isStaleWrite(error: unknown): boolean {
  return error instanceof ApiError && error.errorCode === "CONFLICT" && error.details.length === 0 && !("key" in error.fieldErrors);
}

/** FR-462: the copy of an import that changed nothing; the upload's problems are listed after it. */
export const importInvalidHeading = "The file couldn't be imported.";

/** §4.103: a component in use can't be deleted (409 CONFLICT with the users in `details`). */
export function componentInUseMessage(error: unknown, key: string): string | null {
  if (!(error instanceof ApiError) || error.errorCode !== "CONFLICT" || error.details.length === 0) {
    return null;
  }
  return `${key} is used by ${error.details.join(", ")}. Remove it there first.`;
}

/**
 * FR-457: the copy of a tool test the API refused. 429 RATE_LIMITED names the 10-a-minute limit and the wait; 409
 * SECRET_REQUIRED (a secret with no value, or a host not confirmed for it) points to Pack secrets; 400 TOOL_CALL_BLOCKED
 * is the §6 line; anything else is the code's usual copy.
 */
export function toolTestErrorMessage(error: unknown): string {
  if (error instanceof ApiError && error.errorCode === "RATE_LIMITED") {
    const s = error.retryAfterSeconds;
    const wait = s ? `Wait ${String(s)} second${s === 1 ? "" : "s"}` : "Wait a minute";
    return `You can run 10 tool tests a minute. ${wait}, then test again.`;
  }
  if (error instanceof ApiError && error.errorCode === "SECRET_REQUIRED") {
    // The pack builder's line, not the app workspace's (§6 is about an app's own credentials).
    return "A secret this tool sends has no value, or isn't confirmed for this tool's host. An Owner can set it or confirm the host under Pack secrets on the Tools page.";
  }
  return errorMessage(error);
}

/** FR-457: a test call that failed without being blocked: the result's `errorCode`, as copy. */
const toolTestOutcomes: Record<string, string> = {
  SECRET_MISSING: "A secret this tool's headers use has no value. An Owner sets it under Pack secrets on the Tools page.",
  TIMEOUT: "The tool's host didn't answer within 10 seconds.",
  UNREACHABLE: "The tool's host couldn't be reached.",
  TOOL_RESPONSE_TOO_LARGE: "The response was larger than 256 KB, so it wasn't read.",
};

export function toolTestOutcomeMessage(errorCode: string, message: string | null): string {
  return toolTestOutcomes[errorCode] ?? message ?? "The call failed.";
}
