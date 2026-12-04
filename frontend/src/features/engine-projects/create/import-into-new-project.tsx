import { useState } from 'react'

import { PageHeader } from '../../../components/shared/page-header'
import { panelClass } from '../../../components/shared/panel-class'
import { Alert, ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { fieldClass } from '../../../components/ui/field-classes'
import { Link } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { ImportProblems, importErrorMessage, packFileTypes } from '../../pack-builder/import-dialog'
import { importPackFiles, type PackImportProblem } from '../../pack-builder/pack-api'
import type { Project } from '../../projects/projects-api'

/** The pack file input of /engine/new (a `.zip`, as Export makes it). */
export function PackFileField({ id, error, onChange }: { id: string; error: string | undefined; onChange: (file: File | null) => void }) {
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium">
        Pack file
      </label>
      <p id={`${id}-hint`} className="text-sm text-muted-foreground">
        A pack .zip: tevrin-pack.yaml, agents, artefact schemas, flows and pipelines.
      </p>
      <input
        id={id}
        type="file"
        accept={packFileTypes.zip}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? `${id}-hint ${id}-error` : `${id}-hint`}
        className={fieldClass(Boolean(error))}
        onChange={(e) => {
          onChange(e.target.files?.[0] ?? null)
        }}
      />
      {error && (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </div>
  )
}

/** A project created for an import whose upload didn't go in (its problems, or another failure). */
export interface ImportRecovery {
  project: Project
  problems: PackImportProblem[]
  failure: string | null
}

/**
 * FR-441, FR-462: `source: import` creates the project with an empty pack; this then uploads the file into it. An
 * empty pack has nothing to replace, so a replacement question can't come up; if it does, the upload is confirmed.
 */
export function useImportIntoNewProject(onImported: (project: Project) => void) {
  const [recovery, setRecovery] = useState<ImportRecovery | null>(null)
  const [pending, setPending] = useState(false)

  const run = async (project: Project, file: File) => {
    setPending(true)
    try {
      let outcome = await importPackFiles(project.id, [file], false)
      if (outcome.kind === 'confirm') {
        outcome = await importPackFiles(project.id, [file], true)
      }
      if (outcome.kind === 'imported') {
        setRecovery(null)
        onImported(project)
      } else {
        setRecovery({ project, problems: outcome.kind === 'problems' ? outcome.problems : [], failure: null })
      }
    } catch (error) {
      setRecovery({ project, problems: [], failure: importErrorMessage(error) })
    } finally {
      setPending(false)
    }
  }

  return {
    recovery,
    pending,
    start: (project: Project, file: File) => void run(project, file),
    retry: (file: File) => {
      if (recovery) {
        void run(recovery.project, file)
      }
    },
  }
}

/** The project exists but the pack file didn't import: the problems, another try, or the empty project. */
export function PackImportRecovery({ recovery, onRetry, pending }: { recovery: ImportRecovery; onRetry: (file: File) => void; pending: boolean }) {
  const [file, setFile] = useState<File | null>(null)
  const [missing, setMissing] = useState<string | undefined>(undefined)
  return (
    <>
      <PageHeader title="New engine project" description={`${recovery.project.name} was created, but its pack file couldn't be imported.`} className="mb-6" />
      <form
        noValidate
        aria-label="Import a pack file"
        className={cn(panelClass, 'flex max-w-2xl flex-col gap-5 p-4 sm:p-6')}
        onSubmit={(e) => {
          e.preventDefault()
          if (!file) {
            setMissing('Choose a pack file (.zip).')
            return
          }
          onRetry(file)
        }}
      >
        {recovery.failure && <ErrorSummary title="We couldn't import the file" errors={[{ message: recovery.failure }]} />}
        {recovery.problems.length > 0 && <ImportProblems problems={recovery.problems} />}
        <Alert tone="info">Nothing was imported. Fix the file and try again, or open the project and build its pack from scratch.</Alert>
        <PackFileField
          id="engine-project-retry-file"
          error={missing}
          onChange={(next) => {
            setFile(next)
            setMissing(undefined)
          }}
        />
        <div className="flex flex-wrap gap-2">
          <Button type="submit" pending={pending} pendingLabel="Importing…">
            Import again
          </Button>
          <Link to="/engine/$id" params={{ id: recovery.project.id }} className={buttonClasses('secondary')}>
            Open the project
          </Link>
        </div>
      </form>
    </>
  )
}
