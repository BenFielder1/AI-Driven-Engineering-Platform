import { useRef, useState, type ReactNode } from 'react'

import { EmptyState } from '../../components/shared/empty-state'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState, LoadingState } from '../../components/ui/states'
import type { PipelineAccess } from '../../engine/run-control/access'
import { isApiError } from '../../lib/errors'
import { isWriter } from '../../lib/permissions'
import { Link } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { engineRoutes, isOfficialPack, useEngineProject } from '../engine-projects/project/engine-project-access'
import { ImportDialog } from './import-dialog'
import { usePackComponents, useUserPack } from './pack-api'
import { packSources } from './pack-page/pack-page-api'

/** SPEC §2, FR-452: Contributors and Owners edit the pack; a Viewer reads it (every builder page is read-only). */
export const canEditPack = (access: PipelineAccess) => isWriter(access.role)

/** §4.103: an artefact template's key (it is an artefact key) and every other component's key. */
export const templateKeyPattern = /^[a-z][a-z0-9_]{1,39}$/
export const componentKeyPattern = /^[a-z][a-z0-9-]{1,39}$/

/** §4.103: a title is 1–200 characters. */
export const TITLE_MAX = 200

/** The copy for a key that breaks §4.103. */
export function keyProblem(key: string, template: boolean): string | null {
  if (key.trim() === '') {
    return 'Enter a key.'
  }
  const pattern = template ? templateKeyPattern : componentKeyPattern
  if (!pattern.test(key)) {
    return template
      ? 'Use 2–40 lower-case letters, digits and underscores, starting with a letter.'
      : 'Use 2–40 lower-case letters, digits and hyphens, starting with a letter.'
  }
  return null
}

export function titleProblem(title: string): string | null {
  if (title.trim() === '') {
    return 'Enter a title.'
  }
  return title.trim().length > TITLE_MAX ? `Use at most ${String(TITLE_MAX)} characters.` : null
}

/**
 * What uses a component (FR-453, FR-454, FR-458, §4.103), as the API's `usedBy` lists it: pipeline keys, then `flow <key>`
 * (an agent a flow arranges) and `agent <key>` (a tool an agent may call). The same list a refused delete names. Each
 * links to its editor; pipelines show their titles once loaded.
 */
export function UsedBy({ projectId, usedBy, noun }: { projectId: string; usedBy: readonly string[]; noun: string }) {
  const pipelines = usePackComponents(projectId, 'pipelines')
  if (usedBy.length === 0) {
    return <p className="text-sm text-muted-foreground">Nothing uses this {noun} yet.</p>
  }
  const titleOf = (key: string) => (pipelines.isSuccess ? pipelines.data.find((p) => p.key === key)?.title : undefined) ?? key
  return (
    <ul aria-label="Used by" className="flex flex-wrap gap-2 text-sm">
      {usedBy.map((entry) => {
        const [kind, key] = entry.includes(' ') ? (entry.split(' ', 2) as [string, string]) : ['pipeline', entry]
        const link =
          kind === 'flow'
            ? { to: engineRoutes.flow, label: `Flow ${key}` }
            : kind === 'agent'
              ? { to: engineRoutes.agent, label: `Agent ${key}` }
              : { to: engineRoutes.pipeline, label: titleOf(key) }
        return (
          <li key={entry}>
            <Link to={link.to} params={{ id: projectId, key }} className="underline-offset-4 hover:underline">
              {link.label}
            </Link>
          </li>
        )
      })}
    </ul>
  )
}

/** A Viewer's note: the page is read-only (FR-452 acceptance). */
export function ReadOnlyNotice() {
  return (
    <Alert tone="info" role="status">
      You can view this pack but not change it. Ask a project Owner to make you a Contributor.
    </Alert>
  )
}

/**
 * FR-452: a save answered 409 CONFLICT (someone saved first). What the user typed stays in the form; Reload loads the
 * latest and keeps their text below it to copy from.
 */
export function ConflictAlert({ noun, onReload, reloading }: { noun: string; onReload: () => void; reloading: boolean }) {
  return (
    <Alert tone="warning" role="alert" title={`Someone else changed this ${noun}`}>
      <p>Your changes weren't saved. Reload to get the latest version; your text stays on the page to copy from.</p>
      <Button variant="secondary" className="mt-2" onClick={onReload} pending={reloading} pendingLabel="Reloading…">
        Reload
      </Button>
    </Alert>
  )
}

/** After a reload, the text the user had typed, to copy into the latest version. */
export function UnsavedCopy({ text }: { text: string | null }) {
  if (text === null) {
    return null
  }
  return (
    <details className="rounded-md border border-border p-3 text-sm">
      <summary className="cursor-pointer font-medium">Your unsaved changes</summary>
      <pre className="mt-2 max-h-80 overflow-auto font-mono text-xs break-words whitespace-pre-wrap">{text}</pre>
    </details>
  )
}

/** The page's h2 with its actions (the layout holds the h1). */
export function BuilderHeading({ id, title, actions }: { id: string; title: string; actions?: ReactNode }) {
  return (
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 id={id} className="text-xl">
        {title}
      </h2>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </div>
  )
}

/**
 * FR-624, §7.1, §7.4: where the builder's edits go. Following an official pack, the first saved change makes the
 * project's own copy; on a copy, the original doesn't change. Nothing for a pack of the project's own.
 */
export function CopyNotice() {
  const { project, access } = useEngineProject()
  const pack = useUserPack(project.id)
  const title = project.pack?.title ?? 'the pack'
  if (isOfficialPack(project)) {
    return (
      <Alert tone="info" role="status" title={`Following the official ${title} pack`}>
        {canEditPack(access)
          ? 'Your first saved change makes your own copy of it for this project. The original, and other projects that use it, don’t change.'
          : 'This project runs the official pack as Tevrin updates it.'}
      </Alert>
    )
  }
  if (pack.data?.source === packSources.copy) {
    return (
      <Alert tone="info" role="status">
        You&apos;re editing your own copy of {title}. The original doesn&apos;t change.
      </Alert>
    )
  }
  return null
}

/**
 * A builder page (FR-453–FR-459): for any engine project with a pack, its own or (FR-624) an official pack it follows or
 * its copy of one, with the document title, where the edits go and, for a Viewer, the read-only note.
 */
export function BuilderPage({ id, title, actions, children }: { id: string; title: string; actions?: ReactNode; children: ReactNode }) {
  const { project, access } = useEngineProject()
  useDocumentTitle(`${title} · ${project.name}`)
  if (!project.pack) {
    return (
      <EmptyState
        variant="no_data"
        headingLevel={2}
        title="This project has no pack"
        description="There is nothing to edit here yet."
        action={
          <Link to={engineRoutes.overview} params={{ id: project.id }} className={buttonClasses('secondary')}>
            Back to the overview
          </Link>
        }
      />
    )
  }
  return (
    <section aria-labelledby={id} className="flex flex-col gap-4">
      <BuilderHeading id={id} title={title} actions={actions} />
      <CopyNotice />
      {!canEditPack(access) && <ReadOnlyNotice />}
      {children}
    </section>
  )
}

/** "Upload …": a single pack file for this page's kind, imported through FR-462 (Contributors and up). */
export function UploadButton({ label, accept, description }: { label: string; accept: string; description: string }) {
  const { project, access } = useEngineProject()
  const [open, setOpen] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  if (!canEditPack(access)) {
    return null
  }
  return (
    <>
      <Button
        ref={opener}
        variant="secondary"
        onClick={() => {
          setOpen(true)
        }}
      >
        {label}
      </Button>
      {open && (
        <ImportDialog
          projectId={project.id}
          title={label}
          description={description}
          accept={accept}
          fallbackFocusRef={opener}
          onClose={() => {
            setOpen(false)
          }}
        />
      )}
    </>
  )
}

/** A component that isn't in the pack (404), or a load failure with a retry. */
export function ComponentLoadFailure({ error, onRetry, noun, listTo }: { error: unknown; onRetry: () => void; noun: string; listTo: string }) {
  const { project } = useEngineProject()
  if (isApiError(error, 'NOT_FOUND')) {
    return (
      <EmptyState
        variant="no_data"
        headingLevel={3}
        title={`${noun[0]?.toUpperCase() ?? ''}${noun.slice(1)} not found`}
        description="It may have been renamed or deleted."
        action={
          <Link to={listTo} params={{ id: project.id }} className={buttonClasses('secondary')}>
            Back to the list
          </Link>
        }
      />
    )
  }
  return <ErrorState error={error} onRetry={onRetry} title={`The ${noun} couldn't load`} />
}

/** The loading line of a builder list or editor. */
export const Loading = ({ label }: { label: string }) => <LoadingState label={label} />
