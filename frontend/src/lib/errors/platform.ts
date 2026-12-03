import { withGitHost, type GitHostTerms } from "../git-host";
import { isErrorCode, type ApiError } from "./api-error";
import { errorMessages, type ErrorCode } from "./codes";
import { contextualErrorMessages, type ErrorContext } from "./contexts";

/**
 * Codes recorded on deployments and events before 0.4.0 renamed them (D-V4-4: VERCEL_* → PLATFORM_*). They are no
 * longer API codes, so they aren't in `errorMessages`; copyForCode() still reads them so history stays readable.
 */
const legacyCodeCopy: Readonly<Record<string, string>> = {
  VERCEL_GIT_NOT_CONNECTED: "Vercel couldn't see this repository.",
  VERCEL_PLAN_LIMIT: "The Vercel plan didn't allow this.",
  VERCEL_ERROR: "Vercel reported the build or deployment as failed. The build log says why.",
};

/**
 * Copy for an `errorCode` recorded on a resource (e.g. a failed release), or `null` when the code is unknown. `host`
 * names the project's Git host in host-aware copy (FR-140; default GitHub).
 */
export function copyForCode(
  code: string | null | undefined,
  context?: ErrorContext,
  host?: GitHostTerms,
): string | null {
  if (!isErrorCode(code)) {
    return typeof code === "string" && Object.hasOwn(legacyCodeCopy, code) ? (legacyCodeCopy[code] ?? null) : null;
  }
  const overrides: Partial<Record<ErrorCode, string>> | undefined = context
    ? contextualErrorMessages[context]
    : undefined;
  return withGitHost(overrides?.[code] ?? errorMessages[code], host);
}

/** SPEC §6 `{platform}`: the display name of a deployment platform id (ProblemDetails `platform`, a target's provider). */
export const platformNames: Readonly<Record<string, string>> = {
  vercel: "Vercel",
  netlify: "Netlify",
  cloudflare: "Cloudflare",
  render: "Render",
  railway: "Railway",
  github_pages: "GitHub Pages",
  supabase: "Supabase",
  fake: "the Fake provider",
};

/** Fills `{platform}` (unknown or missing: "the platform"), capitalising the first letter of the result. */
export function withPlatform(text: string, platform: string | null | undefined): string {
  if (!text.includes("{platform}")) {
    return text;
  }
  const name = (platform ? platformNames[platform] : undefined) ?? "the platform";
  const filled = text.replaceAll("{platform}", name);
  return filled.charAt(0).toUpperCase() + filled.slice(1);
}

/** PLATFORM_PLAN_LIMIT: "Your {platform} plan doesn't allow this. {detail}" with the platform's reason, when there is one. */
export function withPlanDetail(code: ErrorCode | null, text: string, detail: string | null | undefined): string {
  const d = detail?.trim();
  return code === "PLATFORM_PLAN_LIMIT" && d ? `${text} ${d}` : text;
}

/**
 * SPEC §6 DEPLOYMENT_GROUP_INVALID: the copy with the problem's `platform` and `reason`. Without a `platform` extension
 * the server's own title has the platform's name; without either, the reason stands alone.
 */
export function deploymentGroupInvalidMessage(error: ApiError): string {
  const reason = error.reason?.trim().replace(/\.+$/, "");
  if (error.platform && reason) {
    return withPlatform(errorMessages.DEPLOYMENT_GROUP_INVALID, error.platform).replace("{reason}", reason);
  }
  if (!error.message.startsWith("Request failed with HTTP")) {
    return error.message;
  }
  return reason ? `These parts can't share a project: ${reason}.` : "These parts can't share a project.";
}

/**
 * FR-144: copy for a code recorded on a deployment target or deployment (the setup job's `errorCode`, a failed
 * deployment), naming its platform; `detail` is the platform's reason for PLATFORM_PLAN_LIMIT. `null` for unknown codes.
 */
export function platformCopy(
  code: string | null | undefined,
  platform: string | null | undefined,
  detail?: string | null,
): string | null {
  const copy = copyForCode(code);
  return copy === null || !isErrorCode(code) ? copy : withPlanDetail(code, withPlatform(copy, platform), detail);
}

/** SPEC §6 job codes whose copy ends with ": {detail}." (the job's recorded message). */
export const jobDetailCodes: ReadonlySet<string> = new Set(["MIGRATION_FAILED", "DATABASE_PROVISIONING_FAILED"]);

/**
 * FR-152, FR-153: copy for a code recorded on a database's provisioning job or a migration run, naming the platform.
 * MIGRATION_FAILED and DATABASE_PROVISIONING_FAILED read "A database migration failed: {detail}." with the recorded
 * message; PLATFORM_PLAN_LIMIT appends the platform's reason. `null` for unknown codes.
 */
export function withJobDetail(
  code: string | null | undefined,
  platform: string | null | undefined,
  detail: string | null | undefined,
): string | null {
  const copy = platformCopy(code, platform, detail);
  const d = detail?.trim().replace(/\.+$/, "");
  if (copy === null || !code || !jobDetailCodes.has(code) || !d) {
    return copy;
  }
  return `${copy.replace(/\.$/, "")}: ${d}.`;
}
