/**
 * The ONE place that maps API `errorCode`s to user copy (CLAUDE.md rule 4). Mirrors
 * backend/src/Tevrin.Domain/Common/ErrorCodes.cs (endpoint codes and agent-run codes; Guardian codes are separate). The engine
 * codes are declared in backend/src/Tevrin.Engine.Domain/Common/EngineErrorCodes.cs and re-exported there (FR-434).
 *
 * FR-436: the copy is split by area under ./errors/, and this file is its single public entry point. Import from
 * `@/lib/errors` (or a relative path to this file), never from ./errors/*.
 */

export { errorCodes, errorMessages, type ErrorCode } from "./errors/codes";
export { contextualErrorMessages, messageFor, type ErrorContext } from "./errors/contexts";
export { ApiError, detailValue, isApiError, toApiError, type RefusedAgent, type StackViolation } from "./errors/api-error";
export {
  agentKeyLabel,
  llmRefusal,
  llmRefusalLine,
  llmRefusalMessage,
  providerLabel,
  type LlmRefusalCode,
} from "./errors/llm-refusal";
export {
  connectionScopeMessage,
  gitHostFailureMessage,
  gitHostFailureMessages,
  githubFailureMessage,
  githubFailureMessages,
  signInFailureCopy,
  toolCallErrorMessage,
  toolCallErrorMessages,
  trackerCopy,
} from "./errors/integrations";
export {
  componentInUseMessage,
  importInvalidHeading,
  isStaleWrite,
  limitExceededMessage,
  ruleDiagnosticMessage,
  ruleTestErrorMessage,
  secretProviderErrorMessage,
  toolTestErrorMessage,
  toolTestOutcomeMessage,
} from "./errors/packs";
export {
  AVATAR_MAX_BYTES,
  AVATAR_TYPES,
  avatarErrorMessage,
  avatarRejectionMessage,
  avatarRejectionReasons,
  personalChannelErrorMessage,
  type AvatarRejectionReason,
} from "./errors/account";
export { errorNextSteps, nextStepFor, nextStepForCode, offlineNextStep } from "./errors/next-steps";
export { copyForCode, jobDetailCodes, platformCopy, platformNames, withJobDetail, withPlatform } from "./errors/platform";
export {
  isRestoreReason,
  restoreNotAllowedMessage,
  restoreReasons,
  rollbackAwaitingMergeMessage,
  rollbackBlockedMessages,
  stackIncompatibleMessage,
  stackProfileIncompleteMessage,
  type RestoreReason,
} from "./errors/resources";
export {
  applyFieldErrors,
  errorMessage,
  errorReasons,
  notImplementedMessage,
  platformConnectionMessage,
  trackerBrowseMessage,
} from "./errors/messages";
