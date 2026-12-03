import { useCallback, useEffect, useRef, useState } from 'react'
import { type Control, type UseFormGetFieldState, type UseFormGetValues, type UseFormResetField, type UseFormSetValue, useWatch } from 'react-hook-form'

import { useAuthProviders } from '../auth/auth-api'
import { type BitbucketRepo, useBitbucketConnections, useBitbucketRepoRefs } from '../bitbucket/bitbucket-api'
import { type GitHubRepo, useGitHubConnection, useGitHubRepoRefs } from '../github/github-api'
import { type GitLabRepo, useGitLabInstances, useGitLabRepoRefs } from '../gitlab/gitlab-api'
import { suggestNextVersion } from '../versions/semver'
import { defaultReleasedTag, releasedOptions, semverOfTag } from './released-versions'
import { NEVER_RELEASED, releasedTagOf, type WizardValues } from './schemas'
import { saveWizardDraft } from './wizard-draft'

/**
 * FR-436: the wizard's Repository step state (FR-73, FR-86, FR-132, FR-135, FR-141): the Git options, the picked
 * repository and its refs, the released version and the version to develop.
 */
export function useWizardRepository({
  control,
  getValues,
  setValue,
  getFieldState,
  resetField,
  draft,
  gitMode,
  repoFullName,
  importing,
  releasedTag,
  releasedVersion,
  step,
}: {
  control: Control<WizardValues>
  getValues: UseFormGetValues<WizardValues>
  setValue: UseFormSetValue<WizardValues>
  getFieldState: UseFormGetFieldState<WizardValues>
  resetField: UseFormResetField<WizardValues>
  draft: unknown
  gitMode: WizardValues['gitMode']
  repoFullName: string
  importing: boolean
  releasedTag: string
  releasedVersion: string
  step: number
}) {
  // FR-86: the GitHub App option exists once an App is registered; it is the default when the user is connected.
  const providers = useAuthProviders()
  const appAvailable = providers.data?.githubMode === 'app'
  const connection = useGitHubConnection(appAvailable)
  const connected = connection.data?.connected === true && connection.data.status === 'valid'
  // A restored wizard keeps its Git option.
  const defaultApplied = useRef(draft !== null)
  useEffect(() => {
    if (!defaultApplied.current && appAvailable && connected && !getFieldState('gitMode').isDirty) {
      defaultApplied.current = true
      setValue('gitMode', 'github_app')
    }
  }, [appAvailable, connected, getFieldState, setValue])

  // The list may not know whether a repo is empty; its refs always do (FR-86). They also list releases and tags (FR-73).
  const refs = useGitHubRepoRefs(gitMode === 'github_app' && repoFullName ? repoFullName : null)
  // FR-141: a picked GitLab project's or Bitbucket repository's refs, read with the chosen connection.
  const gitlabConnectionId = useWatch({ control, name: 'gitlabConnectionId' })
  const gitlabRepoId = useWatch({ control, name: 'gitlabRepoId' })
  const gitlabRefs = useGitLabRepoRefs(gitMode === 'gitlab' ? gitlabConnectionId : '', gitMode === 'gitlab' ? gitlabRepoId : '')
  const bitbucketConnectionId = useWatch({ control, name: 'bitbucketConnectionId' })
  const bitbucketRepoId = useWatch({ control, name: 'bitbucketRepoId' })
  const bitbucketRefs = useBitbucketRepoRefs(
    gitMode === 'bitbucket' ? bitbucketConnectionId : '',
    gitMode === 'bitbucket' ? bitbucketRepoId : '',
  )
  // The host's own suggestion (GitLab, Bitbucket): the tag to preselect and the version to develop.
  const hostRefsData = gitMode === 'gitlab' ? gitlabRefs.data : gitMode === 'bitbucket' ? bitbucketRefs.data : undefined
  const refsData = gitMode === 'github_app' ? refs.data : hostRefsData
  useEffect(() => {
    if (refs.data) {
      setValue('repoHasCode', !refs.data.empty)
    }
  }, [refs.data, setValue])
  useEffect(() => {
    if (hostRefsData) {
      setValue('repoHasCode', !hostRefsData.empty)
    }
  }, [hostRefsData, setValue])

  /**
   * Whether the user chose the released version / edited the version to develop. Kept here rather than read from
   * RHF's dirty state, which also turns true for programmatic prefills once any other field changes.
   */
  const [releasedChosen, setReleasedChosen] = useState(draft !== null)
  const [versionEdited, setVersionEdited] = useState(draft !== null)
  const resetReleased = useCallback(() => {
    setReleasedChosen(false)
    resetField('releasedTag')
  }, [resetField])

  // FR-73: preselect the latest release once a repo's refs are known, unless the user already chose. FR-141: GitLab and
  // Bitbucket say which one (`preselectedTag`; `null` = never released).
  useEffect(() => {
    if (refsData && importing && !releasedChosen) {
      setValue(
        'releasedTag',
        hostRefsData ? (hostRefsData.preselectedTag ?? NEVER_RELEASED) : defaultReleasedTag(releasedOptions(refsData)),
      )
    }
  }, [refsData, hostRefsData, importing, releasedChosen, setValue])

  // A typed tag (URL + token, Local) doesn't carry over to the picker, and a picked one doesn't carry over to the field.
  const previousMode = useRef(gitMode)
  useEffect(() => {
    if (previousMode.current !== gitMode) {
      // A repository picked on one host doesn't carry over to another (FR-132, FR-135).
      const pickerHosts: readonly WizardValues['gitMode'][] = ['gitlab', 'bitbucket']
      if (pickerHosts.includes(previousMode.current) || pickerHosts.includes(gitMode)) {
        setValue('repoFullName', '')
        setValue('installationId', '')
        setValue('gitlabRepoId', '')
        setValue('bitbucketRepoId', '')
        setValue('repoHasCode', false)
      }
      previousMode.current = gitMode
      resetReleased()
    }
  }, [gitMode, resetReleased, setValue])

  // FR-132: the GitLab option exists while any GitLab instance is enabled.
  const gitlabInstances = useGitLabInstances()
  const gitlabAvailable = (gitlabInstances.data?.length ?? 0) > 0 || gitMode === 'gitlab'
  const chooseGitLabConnection = useCallback(
    (id: string, instanceId: string) => {
      if (instanceId !== getValues('gitlabInstanceId')) {
        setValue('gitlabInstanceId', instanceId)
      }
      if (id !== getValues('gitlabConnectionId')) {
        setValue('gitlabConnectionId', id, { shouldValidate: getFieldState('gitlabConnectionId').invalid })
        setValue('repoFullName', '')
        setValue('gitlabRepoId', '')
        setValue('repoHasCode', false)
        resetReleased()
      }
    },
    [getValues, setValue, getFieldState, resetReleased],
  )
  const pickGitLabRepo = (repo: GitLabRepo) => {
    if (repo.id !== getValues('gitlabRepoId')) {
      resetReleased()
    }
    setValue('repoFullName', repo.fullPath, { shouldValidate: getFieldState('repoFullName').invalid })
    setValue('gitlabRepoId', repo.id)
    // Known from the project's refs (FR-86), which load next.
    setValue('repoHasCode', false)
    setValue('defaultBranch', repo.defaultBranch ?? 'main', { shouldValidate: true })
  }
  /** FR-141: an empty GitLab project or Bitbucket repository has nothing to import, so the wizard starts from scratch on it. */
  const scratchInstead = () => {
    setValue('source', 'scratch', { shouldDirty: true })
  }
  /** "Connect GitLab / Bitbucket under Connections": saves the wizard (FR-159 draft) before Connections opens. */
  const saveDraftForConnections = () => {
    saveWizardDraft(getValues(), step)
  }

  // FR-135: the Bitbucket option shows where Bitbucket is in use: the OAuth consumer is configured, or the user has a
  // connection (API tokens work without the consumer).
  const bitbucketConnections = useBitbucketConnections()
  const bitbucketAvailable =
    providers.data?.bitbucket === true || (bitbucketConnections.data?.length ?? 0) > 0 || gitMode === 'bitbucket'
  const chooseBitbucketConnection = useCallback(
    (id: string) => {
      if (id !== getValues('bitbucketConnectionId')) {
        setValue('bitbucketConnectionId', id, { shouldValidate: getFieldState('bitbucketConnectionId').invalid })
        setValue('repoFullName', '')
        setValue('bitbucketRepoId', '')
        setValue('repoHasCode', false)
        resetReleased()
      }
    },
    [getValues, setValue, getFieldState, resetReleased],
  )
  const pickBitbucketRepo = (repo: BitbucketRepo) => {
    if (repo.id !== getValues('bitbucketRepoId')) {
      resetReleased()
    }
    setValue('repoFullName', repo.fullName, { shouldValidate: getFieldState('repoFullName').invalid })
    setValue('bitbucketRepoId', repo.id)
    // Known from the repository's refs (FR-86, FR-141), which load next.
    setValue('repoHasCode', false)
    setValue('defaultBranch', repo.mainBranch ?? 'main', { shouldValidate: true })
  }

  // Keep the released tag's semver in sync, and prefill the version to develop with its next minor (FR-73). FR-141:
  // with GitLab's or Bitbucket's own preselection, the version it suggests.
  useEffect(() => {
    setValue('releasedVersion', semverOfTag(releasedTag, refsData) ?? '')
  }, [releasedTag, refsData, setValue])
  const hostSuggestion =
    hostRefsData?.preselectedTag === releasedTagOf({ releasedTag }) ? hostRefsData.suggestedDevelopmentVersion : null
  useEffect(() => {
    if (!versionEdited) {
      setValue('developmentVersion', hostSuggestion ?? suggestNextVersion(releasedVersion || null))
    }
  }, [releasedVersion, hostSuggestion, versionEdited, setValue])

  const pickRepo = (repo: GitHubRepo) => {
    if (repo.fullName !== getValues('repoFullName')) {
      resetReleased()
    }
    setValue('repoFullName', repo.fullName, { shouldValidate: getFieldState('repoFullName').invalid })
    setValue('installationId', String(repo.installationId))
    setValue('repoHasCode', repo.empty === false)
    setValue('defaultBranch', repo.defaultBranch, { shouldValidate: true })
  }

  /** FR-86: a repo with code in "start from scratch" becomes an import that was never released. */
  const importInstead = () => {
    setValue('source', 'import', { shouldDirty: true })
    setReleasedChosen(true)
    setValue('releasedTag', NEVER_RELEASED, { shouldDirty: true })
  }

  return {
    appAvailable,
    connection,
    connected,
    refs,
    gitlabConnectionId,
    gitlabRefs,
    bitbucketConnectionId,
    bitbucketRefs,
    gitlabAvailable,
    bitbucketAvailable,
    chooseGitLabConnection,
    pickGitLabRepo,
    chooseBitbucketConnection,
    pickBitbucketRepo,
    scratchInstead,
    saveDraftForConnections,
    setReleasedChosen,
    setVersionEdited,
    pickRepo,
    importInstead,
  }
}

export type WizardRepository = ReturnType<typeof useWizardRepository>
