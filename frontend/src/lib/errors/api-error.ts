import { errorMessages, type ErrorCode } from "./codes";

export function isErrorCode(code: unknown): code is ErrorCode {
  return typeof code === "string" && Object.hasOwn(errorMessages, code);
}

const statusFallback: Partial<Record<number, ErrorCode>> = {
  400: "VALIDATION",
  401: "UNAUTHENTICATED",
  403: "FORBIDDEN",
  404: "NOT_FOUND",
  409: "CONFLICT",
  429: "RATE_LIMITED",
};

/** STACK_INCOMPATIBLE `violations[]` (FR-116): the choice (`layer`), the option, the rule id and its reason. */
export interface StackViolation {
  layer: string;
  option: string;
  rule: string;
  reason: string;
}

/**
 * FR-610: an agent a PROVIDER_NOT_CONFIGURED or MODEL_UNAVAILABLE refusal names (ProblemDetails `agents`): its key, the
 * provider's wire value (no usable connection) and the model (retired) it would run on.
 */
export interface RefusedAgent {
  agent: string;
  provider: string;
  model: string;
}

interface ProblemBody {
  title?: string | null;
  violations?: unknown;
  agents?: unknown;
  errorCode?: string;
  reason?: string;
  installUrl?: string;
  platform?: string;
  errors?: Record<string, string[]>;
  details?: string[];
  unverifiableScopes?: unknown;
  traceId?: string;
}

/** A failed API call, normalised from a ProblemDetails body (or a bare status). */
export class ApiError extends Error {
  readonly status: number;
  readonly errorCode: ErrorCode | null;
  readonly fieldErrors: Record<string, string[]>;
  /** ProblemDetails `details`: the individual reasons (e.g. the unmet entry conditions of PHASE_PRECONDITION_FAILED). */
  readonly details: readonly string[];
  readonly retryAfterSeconds: number | null;
  readonly traceId: string | undefined;
  /** ProblemDetails `reason`: the machine-readable sub-reason of some codes (RESTORE_NOT_ALLOWED, FR-58). */
  readonly reason: string | null;
  /** ProblemDetails `installUrl` (GITHUB_APP_NOT_INSTALLED, FR-81/FR-83): the Tevrin GitHub App's install link. */
  readonly installUrl: string | null;
  /** ProblemDetails `violations` (STACK_INCOMPATIBLE, FR-116): each broken compatibility rule. */
  readonly violations: readonly StackViolation[];
  /** ProblemDetails `unverifiableScopes` (CONNECTION_SCOPE_INSUFFICIENT on a Bitbucket token, FR-134). */
  readonly unverifiableScopes: readonly string[];
  /** ProblemDetails `platform` (PLATFORM_* codes, FR-144): the platform id that fills `{platform}` in the copy. */
  readonly platform: string | null;
  /** ProblemDetails `agents` (PROVIDER_NOT_CONFIGURED, MODEL_UNAVAILABLE, FR-610): the agents the refusal names. */
  readonly agents: readonly RefusedAgent[];

  constructor(init: {
    status: number;
    errorCode: ErrorCode | null;
    title?: string | null;
    fieldErrors?: Record<string, string[]>;
    details?: readonly string[];
    retryAfterSeconds?: number | null;
    traceId?: string;
    reason?: string | null;
    installUrl?: string | null;
    violations?: readonly StackViolation[];
    unverifiableScopes?: readonly string[];
    platform?: string | null;
    agents?: readonly RefusedAgent[];
  }) {
    super(init.title ?? `Request failed with HTTP ${String(init.status)}`);
    this.name = "ApiError";
    this.status = init.status;
    this.errorCode = init.errorCode;
    this.fieldErrors = init.fieldErrors ?? {};
    this.details = init.details ?? [];
    this.retryAfterSeconds = init.retryAfterSeconds ?? null;
    this.traceId = init.traceId;
    this.reason = init.reason ?? null;
    this.installUrl = init.installUrl ?? null;
    this.violations = init.violations ?? [];
    this.unverifiableScopes = init.unverifiableScopes ?? [];
    this.platform = init.platform ?? null;
    this.agents = init.agents ?? [];
  }
}

/** Builds an ApiError from an openapi-fetch `{ error, response }` pair. */
export function toApiError(error: unknown, response: Response): ApiError {
  const body: ProblemBody =
    typeof error === "object" && error !== null ? error : {};
  const code = isErrorCode(body.errorCode)
    ? body.errorCode
    : (statusFallback[response.status] ?? null);
  const retryAfter = Number.parseInt(
    response.headers.get("Retry-After") ?? "",
    10,
  );
  return new ApiError({
    status: response.status,
    errorCode: code,
    title: body.title,
    fieldErrors: body.errors ?? {},
    details: Array.isArray(body.details)
      ? body.details.filter((d) => typeof d === "string")
      : [],
    retryAfterSeconds:
      Number.isFinite(retryAfter) && retryAfter > 0 ? retryAfter : null,
    traceId: body.traceId,
    reason: typeof body.reason === "string" ? body.reason : null,
    installUrl: typeof body.installUrl === "string" && body.installUrl.startsWith("https://") ? body.installUrl : null,
    violations: parseViolations(body.violations),
    unverifiableScopes: Array.isArray(body.unverifiableScopes)
      ? body.unverifiableScopes.filter((d): d is string => typeof d === "string")
      : [],
    platform: typeof body.platform === "string" ? body.platform : null,
    agents: parseAgents(body.agents),
  });
}

function isViolation(value: unknown): value is StackViolation {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const v = value as Record<string, unknown>;
  return ["layer", "option", "rule", "reason"].every((k) => typeof v[k] === "string");
}

function parseViolations(value: unknown): StackViolation[] {
  return Array.isArray(value) ? value.filter(isViolation) : [];
}

function isRefusedAgent(value: unknown): value is RefusedAgent {
  if (typeof value !== "object" || value === null) {
    return false;
  }
  const v = value as Record<string, unknown>;
  return ["agent", "provider", "model"].every((k) => typeof v[k] === "string");
}

function parseAgents(value: unknown): RefusedAgent[] {
  return Array.isArray(value) ? value.filter(isRefusedAgent) : [];
}

/** The value of a `key: value` entry in ProblemDetails `details` (e.g. `latestVersion: 5`), if present. */
export function detailValue(error: ApiError, key: string): string | null {
  const prefix = `${key}:`;
  const entry = error.details.find((d) => d.startsWith(prefix));
  return entry === undefined ? null : entry.slice(prefix.length).trim();
}

export function isApiError(
  error: unknown,
  code?: ErrorCode,
): error is ApiError {
  return (
    error instanceof ApiError &&
    (code === undefined || error.errorCode === code)
  );
}
