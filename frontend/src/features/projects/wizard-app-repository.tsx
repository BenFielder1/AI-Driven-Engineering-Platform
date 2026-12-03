import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { LoadingState } from '../../components/ui/states'
import { connectGitHubHref, type GitHubRepo } from '../github/github-api'
import { GitHubErrorAlert } from '../github/github-error-alert'
import { RepoPicker } from '../github/repo-picker'
import { fieldIds, type Source } from './wizard-request'

/**
 * FR-86 GitHub App option: the repo picker (with Create repository) once the user has connected GitHub, else Connect
 * GitHub. In "start from scratch", a repo with code gets the "Tevrin will build on it" warning (it's treated as an
 * import, never released) and offers "Import instead".
 */
export function AppRepository({
  connectionPending,
  connectionError,
  connected,
  installUrl,
  selected,
  hasCode,
  source,
  error,
  onSelect,
  onImportInstead,
}: {
  connectionPending: boolean
  connectionError: unknown
  connected: boolean
  installUrl: string | null
  selected: string
  hasCode: boolean
  source: Source
  error?: string | undefined
  onSelect: (repo: GitHubRepo) => void
  onImportInstead: () => void
}) {
  if (connectionPending) {
    return <LoadingState label="Checking your GitHub connection…" />
  }
  if (connectionError) {
    return <GitHubErrorAlert error={connectionError} title="We couldn't check your GitHub connection" returnUrl="/projects/new" />
  }
  if (!connected) {
    return (
      <Alert tone="info" title="Connect GitHub to pick a repository">
        <p>
          Connecting opens GitHub and brings you back to a new wizard (what you entered here isn&apos;t kept), so connect
          first, or choose another option.
        </p>
        <p className="mt-2">
          <a href={connectGitHubHref('/projects/new')} className={buttonClasses('primary')}>
            Connect GitHub
          </a>
        </p>
        {error && <p className="mt-2 text-destructive">{error}</p>}
      </Alert>
    )
  }
  return (
    <div className="flex flex-col gap-3">
      <RepoPicker searchId={fieldIds.repoFullName} selected={selected} installUrl={installUrl} error={error} onSelect={onSelect} />
      <p role="status" aria-live="polite" className="text-sm">
        {selected ? (
          <>
            Selected: <span className="font-medium">{selected}</span>
          </>
        ) : (
          <span className="text-muted-foreground">No repository selected yet.</span>
        )}
      </p>
      {selected && hasCode && source === 'scratch' && (
        <Alert tone="warning" title="This repository has code. Tevrin will build on it">
          <p>
            The project is treated as an import of a repository that was never released: the Repository Analyst reads the
            code first, and the first specification covers what is already there. Import it instead to say which version
            is released.
          </p>
          <p className="mt-2">
            <Button variant="secondary" onClick={onImportInstead}>
              Import instead
            </Button>
          </p>
        </Alert>
      )}
    </div>
  )
}
