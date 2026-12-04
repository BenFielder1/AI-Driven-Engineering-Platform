import { useCallback, useMemo, useRef, useState } from 'react'

import { Button } from '../../../components/ui/button'
import { TextField } from '../../../components/ui/text-field'
import { CanvasEditor } from '../../../engine/canvas/editor/canvas-editor'
import { readCanvasDocument, writeCanvasDocument, type CanvasDocument } from '../../../engine/canvas/editor/canvas-document'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { canEditPack, ConflictAlert, TITLE_MAX, titleProblem, UnsavedCopy } from '../builder-common'
import { EditorActions, BackToList } from '../editor-kit'
import type { PackPipeline } from '../pack-api'
import { diagnosticsState, useCanvasAutosave, useCanvasCatalog, usePipelineDiagnostics, type SaveState } from './pipeline-hooks'

const saveText = (s: SaveState) => {
  switch (s.kind) {
    case 'saved':
      return 'All changes saved'
    case 'pending':
      return 'Unsaved changes'
    case 'saving':
      return 'Saving…'
    case 'conflict':
      return 'Not saved: someone else changed this pipeline'
    case 'failed':
      return `Not saved: ${s.message}`
  }
}

/**
 * One editing session of a canvas pipeline: the editor, autosave from the loaded version, and live diagnostics. A
 * reload after a conflict starts a new session from the latest version.
 */
function CanvasSession({ pipeline, onReload, reloading }: { pipeline: PackPipeline; onReload: (unsaved: string) => void; reloading: boolean }) {
  const { project, access } = useEngineProject()
  const editable = canEditPack(access)
  const catalog = useCanvasCatalog(project.id)
  const initial = useMemo(() => readCanvasDocument(pipeline.canvas), [pipeline.canvas])
  const [doc, setDoc] = useState<CanvasDocument>(initial)
  const [title, setTitle] = useState(pipeline.title)
  const latest = useRef({ doc: initial, title: pipeline.title })
  const autosave = useCanvasAutosave(project.id, pipeline, editable)
  const { schedule } = autosave
  const body = useMemo(() => ({ canvas: writeCanvasDocument(doc), yaml: null }), [doc])
  const diagnostics = usePipelineDiagnostics(project.id, pipeline.key, body)
  const titleError = titleProblem(title) ?? undefined

  const onChange = useCallback(
    (next: CanvasDocument) => {
      latest.current = { ...latest.current, doc: next }
      setDoc(next)
      if (!titleProblem(latest.current.title)) {
        schedule(next, latest.current.title)
      }
    },
    [schedule],
  )

  const status = (
    <span className="flex items-center gap-2 text-sm text-muted-foreground">
      <span role="status">{editable ? saveText(autosave.state) : 'Read-only'}</span>
      {autosave.state.kind === 'failed' && (
        <Button variant="secondary" className="min-h-8 px-3" onClick={autosave.flush}>
          Try again
        </Button>
      )}
    </span>
  )

  return (
    <form
      noValidate
      aria-label={`Pipeline ${pipeline.title}`}
      className="flex flex-col gap-4"
      onSubmit={(e) => {
        e.preventDefault()
        autosave.flush()
      }}
    >
      {autosave.state.kind === 'conflict' && (
        <ConflictAlert
          noun="pipeline"
          reloading={reloading}
          onReload={() => {
            onReload(JSON.stringify(writeCanvasDocument(latest.current.doc), null, 2))
          }}
        />
      )}
      <p className="flex flex-wrap items-center gap-2 text-sm">
        <span className="text-muted-foreground">Key</span>
        <code className="font-mono text-xs">{pipeline.key}</code>
        <span className="text-muted-foreground">· Canvas</span>
      </p>
      <TextField
        id="pipeline-title"
        label="Title"
        maxLength={TITLE_MAX}
        value={title}
        readOnly={!editable}
        error={editable ? titleError : undefined}
        onChange={(e) => {
          setTitle(e.target.value)
          latest.current = { ...latest.current, title: e.target.value }
          if (!titleProblem(e.target.value)) {
            schedule(latest.current.doc, e.target.value)
          }
        }}
      />
      <CanvasEditor
        initial={initial}
        catalog={catalog}
        readOnly={!editable}
        diagnostics={diagnostics.data ?? []}
        diagnosticsState={diagnosticsState(diagnostics)}
        onChange={onChange}
        title={title.trim() || pipeline.key}
        status={status}
      />
      {editable ? (
        <EditorActions kind="pipelines" item={pipeline} noun="pipeline" listTo={engineRoutes.pipelines} pending={autosave.state.kind === 'saving'} />
      ) : (
        <BackToList listTo={engineRoutes.pipelines} />
      )}
    </form>
  )
}

/**
 * /engine/:id/pipelines/:key for a `canvas` pipeline (FR-459, FR-461): the canvas editor with autosave. After a 409
 * CONFLICT the user's document stays on the canvas; Reload loads the latest version and keeps theirs below to copy from.
 */
export function CanvasPipeline({ pipeline, reload, reloading }: { pipeline: PackPipeline; reload: () => Promise<{ data?: PackPipeline }>; reloading: boolean }) {
  const [session, setSession] = useState({ generation: 0, pipeline })
  const [unsaved, setUnsaved] = useState<string | null>(null)
  return (
    <>
      <CanvasSession
        key={session.generation}
        pipeline={session.pipeline}
        reloading={reloading}
        onReload={(text) => {
          setUnsaved(text)
          void reload().then((result) => {
            if (result.data) {
              const latest = result.data
              setSession((s) => ({ generation: s.generation + 1, pipeline: latest }))
            }
          })
        }}
      />
      <UnsavedCopy text={unsaved} />
    </>
  )
}
