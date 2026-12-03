import type { FieldErrors, UseFormRegister } from 'react-hook-form'

import { Alert } from '../../components/ui/alert'
import { RadioGroup } from '../../components/ui/radio-group'
import { TextField } from '../../components/ui/text-field'
import { ReleasedVersionField } from './released-version-field'
import { limits, localSourcePathMax, type WizardValues } from './schemas'
import type { WizardRepository } from './use-wizard-repository'
import { AppRepository } from './wizard-app-repository'
import { WizardBitbucketRepository } from './wizard-bitbucket-repository'
import { WizardGitLabRepository } from './wizard-gitlab-repository'
import { fieldIds, gitModeOptionLabels, type Source } from './wizard-request'

/** FR-436: the wizard's Repository step (FR-73, FR-86, FR-132, FR-135, FR-141). */
export function WizardRepositoryStep({
  register,
  errors,
  repository,
  importing,
  source,
  gitMode,
  repoFullName,
  repoHasCode,
}: {
  register: UseFormRegister<WizardValues>
  errors: FieldErrors<WizardValues>
  repository: WizardRepository
  importing: boolean
  source: Source
  gitMode: WizardValues['gitMode']
  repoFullName: string
  repoHasCode: boolean
}) {
  const {
    appAvailable,
    gitlabAvailable,
    bitbucketAvailable,
    connection,
    connected,
    pickRepo,
    importInstead,
    gitlabConnectionId,
    gitlabRefs,
    chooseGitLabConnection,
    pickGitLabRepo,
    saveDraftForConnections,
    scratchInstead,
    bitbucketConnectionId,
    bitbucketRefs,
    chooseBitbucketConnection,
    pickBitbucketRepo,
    refs,
    setReleasedChosen,
  } = repository
  return (
    <>
      <RadioGroup
        id={fieldIds.gitMode}
        legend={importing ? 'Where is the repository?' : 'Where should the code live?'}
        inputProps={register('gitMode')}
        error={errors.gitMode?.message}
        options={[
          ...(appAvailable
            ? [
                {
                  value: 'github_app',
                  label: gitModeOptionLabels.github_app,
                  description: importing
                    ? 'Pick a repository the Tevrin GitHub App can access. Recommended.'
                    : 'Pick or create a repository the Tevrin GitHub App can access. Recommended.',
                },
              ]
            : []),
          ...(gitlabAvailable
            ? [
                {
                  value: 'gitlab',
                  label: gitModeOptionLabels.gitlab,
                  description: importing
                    ? 'Pick a GitLab project with one of your GitLab connections.'
                    : 'Pick or create a project on gitlab.com or your GitLab instance. Git work uses your connection.',
                },
              ]
            : []),
          ...(bitbucketAvailable
            ? [
                {
                  value: 'bitbucket',
                  label: gitModeOptionLabels.bitbucket,
                  description: 'Pick a Bitbucket Cloud repository with one of your Bitbucket connections.',
                },
              ]
            : []),
          {
            value: 'github_pat',
            label: gitModeOptionLabels.github_pat,
            description: "For a GitHub repository the Tevrin GitHub App can't be installed on.",
          },
          {
            value: 'local',
            label: gitModeOptionLabels.local,
            description: importing
              ? 'An existing Git repository on the Tevrin server (development and testing only).'
              : 'Tevrin keeps a Git repository for this project on its own data volume.',
          },
        ]}
      />
      {gitMode === 'github_app' && (
        <AppRepository
          connectionPending={connection.isPending}
          connectionError={connection.isError ? connection.error : null}
          connected={connected}
          installUrl={connection.data?.installUrl ?? null}
          selected={repoFullName}
          hasCode={repoHasCode}
          source={source}
          error={errors.repoFullName?.message}
          onSelect={pickRepo}
          onImportInstead={importInstead}
        />
      )}
      {gitMode === 'gitlab' && (
        <WizardGitLabRepository
          connectionFieldId={fieldIds.gitlabConnectionId}
          searchId={fieldIds.repoFullName}
          connectionId={gitlabConnectionId}
          selected={repoFullName}
          importing={importing}
          empty={gitlabRefs.data?.empty}
          connectionError={errors.gitlabConnectionId?.message}
          repoError={errors.repoFullName?.message}
          onConnection={chooseGitLabConnection}
          onSelect={pickGitLabRepo}
          onAddConnection={saveDraftForConnections}
          onImportInstead={importInstead}
          onScratchInstead={scratchInstead}
        />
      )}
      {gitMode === 'bitbucket' && (
        <WizardBitbucketRepository
          connectionFieldId={fieldIds.bitbucketConnectionId}
          searchId={fieldIds.repoFullName}
          connectionId={bitbucketConnectionId}
          selected={repoFullName}
          importing={importing}
          empty={bitbucketRefs.data?.empty}
          connectionError={errors.bitbucketConnectionId?.message}
          repoError={errors.repoFullName?.message}
          onConnection={chooseBitbucketConnection}
          onSelect={pickBitbucketRepo}
          onAddConnection={saveDraftForConnections}
          onImportInstead={importInstead}
          onScratchInstead={scratchInstead}
        />
      )}
      {gitMode === 'github_pat' && (
        <>
          <TextField
            id={fieldIds.repoUrl}
            label="Repository URL"
            hint="For example https://github.com/owner/repo"
            type="url"
            autoComplete="off"
            maxLength={limits.urlMax}
            error={errors.repoUrl?.message}
            {...register('repoUrl')}
          />
          <TextField
            id={fieldIds.gitToken}
            label="Access token (optional)"
            hint="A personal access token with Contents and Pull requests read and write. It is stored encrypted and never shown again."
            type="password"
            autoComplete="new-password"
            maxLength={limits.secretMax}
            error={errors.gitToken?.message}
            {...register('gitToken')}
          />
        </>
      )}
      {gitMode === 'local' &&
        (importing ? (
          <TextField
            id={fieldIds.localSourcePath}
            label="Path of an existing repository on the server (development only)"
            hint="A Git repository directory under the server's import root. Only available where the server allows local imports."
            autoComplete="off"
            spellCheck={false}
            maxLength={localSourcePathMax}
            error={errors.localSourcePath?.message}
            {...register('localSourcePath')}
          />
        ) : (
          <Alert tone="info">
            <p>
              No repository to set up: Tevrin creates and keeps a local Git repository for this project on its data
              volume. Releases are tagged there instead of on GitHub.
            </p>
          </Alert>
        ))}
      <TextField
        id={fieldIds.defaultBranch}
        label="Default branch"
        hint={
          (gitMode === 'github_app' || gitMode === 'gitlab' || gitMode === 'bitbucket') && repoFullName
            ? 'Prefilled from the repository.'
            : undefined
        }
        maxLength={limits.branchMax}
        autoComplete="off"
        error={errors.defaultBranch?.message}
        {...register('defaultBranch')}
      />
      {importing && (
        <ReleasedVersionField
          id={fieldIds.releasedTag}
          listed={gitMode === 'github_app' || gitMode === 'gitlab' || gitMode === 'bitbucket'}
          host={gitMode === 'gitlab' ? 'gitlab' : gitMode === 'bitbucket' ? 'bitbucket' : 'github'}
          repoSelected={Boolean(repoFullName)}
          refs={gitMode === 'gitlab' ? gitlabRefs : gitMode === 'bitbucket' ? bitbucketRefs : refs}
          inputProps={register('releasedTag', {
            onChange: () => {
              setReleasedChosen(true)
            },
          })}
          error={errors.releasedTag?.message}
        />
      )}
    </>
  )
}
