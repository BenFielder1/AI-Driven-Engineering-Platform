import type { UseFormSetError } from 'react-hook-form'

import { errorMessage, isApiError } from '../../lib/errors'
import { parsePicks } from '../trackers/tracker-picks'
import { normalizeVersion } from '../versions/semver'
import { releasedTagOf, type WizardValues } from './schemas'
import { credentialErrorTarget, type Field, firstStepWithError, LAST_STEP, stepIndex, wizardFieldOfKey } from './wizard-request'

interface Refetchable {
  refetch: () => Promise<unknown>
}

export interface CreateErrorContext {
  setError: UseFormSetError<WizardValues>
  goTo: (step: number) => void
  setServerError: (value: { message: string; error?: unknown }) => void
  failVersion: (field: 'developmentVersion' | 'releasedTag' | 'initialVersion', error: unknown) => void
  showStackField: (fields: readonly Field[]) => void
  llmProviders: Refetchable
  refs: Refetchable
  gitlabRefs: Refetchable
  bitbucketRefs: Refetchable
}

/**
 * FR-436: a failed create, mapped to the step and field it is about (or the step's error alert). The codes and their
 * targets are in SPEC §6 and FR-73, FR-86, FR-88, FR-114, FR-116, FR-136, FR-157, FR-159, FR-171 and FR-178.
 */
export function handleCreateError(error: unknown, values: WizardValues, ctx: CreateErrorContext) {
  const { setError, goTo, setServerError, failVersion, showStackField, llmProviders, refs, gitlabRefs, bitbucketRefs } = ctx
  const importValues = values.source === 'import'
  if (isApiError(error, 'VALIDATION')) {
    const unmatched: string[] = []
    const matched: Partial<Record<Field, string>> = {}
    for (const [field, messages] of Object.entries(error.fieldErrors)) {
      const target = wizardFieldOfKey(field, values.gitMode)
      if (target) {
        matched[target] = messages.join(' ')
        setError(target, { type: 'server', message: messages.join(' ') })
      } else {
        unmatched.push(messages.join(' '))
      }
    }
    const target = firstStepWithError(matched)
    if (target !== LAST_STEP) {
      goTo(target)
    }
    if (target === stepIndex('stack')) {
      showStackField(Object.keys(matched) as Field[])
    }
    setServerError({ message: unmatched.length > 0 ? unmatched.join(' ') : errorMessage(error) })
  } else if (isApiError(error, 'VERSION_INVALID')) {
    // Import: the version to develop, unless it is valid, in which case the released tag isn't a version.
    failVersion(
      !importValues
        ? 'initialVersion'
        : normalizeVersion(values.developmentVersion) && releasedTagOf(values) !== null
          ? 'releasedTag'
          : 'developmentVersion',
      error,
    )
  } else if (importValues && (isApiError(error, 'VERSION_NOT_GREATER') || isApiError(error, 'TAG_EXISTS'))) {
    failVersion('developmentVersion', error)
  } else if (importValues && values.gitMode === 'github_pat' && isApiError(error, 'NOT_FOUND')) {
    // FR-73: the repository to import doesn't exist, or the token can't see it.
    setError('repoUrl', { type: 'server', message: errorMessage(error, 'createProject') })
    goTo(stepIndex('repository'))
  } else if (
    (values.gitMode === 'gitlab' || values.gitMode === 'bitbucket') &&
    (isApiError(error, 'CREDENTIAL_NOT_OWNER') ||
      isApiError(error, 'GIT_NOT_CONNECTED') ||
      isApiError(error, 'NOT_FOUND') ||
      isApiError(error, 'FORBIDDEN')) &&
    credentialErrorTarget(error, values, importValues) === 'git'
  ) {
    // FR-136: the binding must be the caller's own, valid connection; FR-132, FR-135: with write access to a
    // repository it can see. The connection's problems go on the connection, the repository's on the picker.
    const keys = Object.keys(error.fieldErrors).map((k) => k.toLowerCase())
    const onConnection = keys.includes('git.connectionid') || keys.includes('git.instanceid')
      ? true
      : keys.includes('git.repoid')
        ? false
        : isApiError(error, 'CREDENTIAL_NOT_OWNER') || isApiError(error, 'GIT_NOT_CONNECTED')
    const bitbucket = values.gitMode === 'bitbucket'
    setError(onConnection ? (bitbucket ? 'bitbucketConnectionId' : 'gitlabConnectionId') : 'repoFullName', {
      type: 'server',
      message: errorMessage(error, bitbucket ? 'createProjectBitbucket' : 'createProjectGitLab'),
    })
    goTo(stepIndex('repository'))
  } else if (isApiError(error, 'STACK_INFER_NO_CODE')) {
    // FR-178: the repository has no code to analyse; choose a stack instead.
    goTo(stepIndex('stack'))
    setServerError({ message: errorMessage(error, 'createProject'), error })
  } else if (isApiError(error, 'STACK_INCOMPATIBLE') || isApiError(error, 'VCS_MISMATCH')) {
    // FR-116, FR-117: the composition breaks a rule (the reasons are listed), or the VCS isn't the repo's host.
    goTo(stepIndex('stack'))
    setServerError({ message: errorMessage(error, 'createProject'), error })
  } else if (isApiError(error, 'LLM_PROVIDER_UNAVAILABLE')) {
    // FR-157, FR-159: the provider was turned off, or the user can no longer use it. Choose again.
    void llmProviders.refetch()
    setError('llmProvider', { type: 'server', message: errorMessage(error, 'createProject') })
    goTo(stepIndex('configuration'))
  } else if (
    values.llmCredentialId &&
    (isApiError(error, 'CREDENTIAL_NOT_OWNER') || isApiError(error, 'NOT_FOUND')) &&
    credentialErrorTarget(error, values, importValues) === 'llm'
  ) {
    // FR-159: the AI model section's connection isn't the caller's, or no longer exists.
    void llmProviders.refetch()
    setError('llmCredentialId', { type: 'server', message: errorMessage(error, 'createProjectLlm') })
    goTo(stepIndex('configuration'))
  } else if (
    isApiError(error, 'SOURCE_ITEMS_TOO_LARGE') ||
    (parsePicks(values.sourceImports).length > 0 &&
      (isApiError(error, 'CREDENTIAL_NOT_OWNER') || isApiError(error, 'NOT_FOUND')) &&
      credentialErrorTarget(error, values, importValues) === 'other')
  ) {
    // FR-171: the imported items are too many, or a tracker connection isn't the caller's any more.
    goTo(stepIndex('idea'))
    setServerError({ message: errorMessage(error, 'sourceImport'), error })
  } else if (
    isApiError(error, 'CREDENTIAL_NOT_OWNER') ||
    (isApiError(error, 'NOT_FOUND') && credentialErrorTarget(error, values, importValues) === 'deployment')
  ) {
    // FR-88: only the caller's own Vercel connections can be used.
    setError('vercelConnectionId', { type: 'server', message: errorMessage(error, 'createProject') })
    goTo(stepIndex('deployment'))
  } else if (isApiError(error, 'PLATFORM_GIT_NOT_CONNECTED') || isApiError(error, 'PLATFORM_PLAN_LIMIT')) {
    goTo(stepIndex('deployment'))
    setServerError({ message: errorMessage(error, 'createProject'), error })
  } else if (importValues && isApiError(error, 'TAG_NOT_FOUND')) {
    void (values.gitMode === 'gitlab'
      ? gitlabRefs.refetch()
      : values.gitMode === 'bitbucket'
        ? bitbucketRefs.refetch()
        : refs.refetch())
    failVersion('releasedTag', error)
  } else {
    setServerError({
      message: errorMessage(
        error,
        values.gitMode === 'gitlab'
          ? 'createProjectGitLab'
          : values.gitMode === 'bitbucket'
            ? 'createProjectBitbucket'
            : 'createProject',
      ),
      error,
    })
  }
}
