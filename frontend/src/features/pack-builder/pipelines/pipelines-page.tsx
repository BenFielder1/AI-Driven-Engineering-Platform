import { useState } from 'react'

import { TextField } from '../../../components/ui/text-field'
import { emptyDocument } from '../../../engine/canvas/editor/canvas-document'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { BuilderPage, ComponentLoadFailure, keyProblem, Loading, TITLE_MAX, titleProblem } from '../builder-common'
import { ComponentList } from '../component-list'
import { ComponentEditorPage, EditorActions, SaveFeedback, useSaveComponent } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { usePackComponent, type PackPipeline } from '../pack-api'
import { CanvasPipeline } from './canvas-pipeline'
import { YamlPipelineEditor } from './yaml-pipeline'

type Mode = PackPipeline['mode']
const ids = { key: 'pipeline-key', title: 'pipeline-title', canvas: 'pipeline-mode-canvas' } as const

/** FR-459: a new canvas pipeline: its key and title, then the canvas editor opens on an empty document. */
function NewCanvasPipeline() {
  const [key, setKey] = useState('')
  const [title, setTitle] = useState('')
  const save = useSaveComponent({ kind: 'pipelines', item: undefined, itemTo: engineRoutes.pipeline, noun: 'pipeline', fieldIds: ids })
  return (
    <form
      noValidate
      aria-label="New pipeline"
      className="flex flex-col gap-4"
      onSubmit={(e) => {
        e.preventDefault()
        const errors: Record<string, string> = {}
        const keyError = keyProblem(key, false)
        const titleError = titleProblem(title)
        if (keyError) {
          errors.key = keyError
        }
        if (titleError) {
          errors.title = titleError
        }
        save.save(errors, {
          create: () => ({ key, title: title.trim(), mode: 'canvas', yaml: null, canvas: emptyDocument() }),
          update: () => ({ title: title.trim(), mode: 'canvas', yaml: null, version: 0 }),
        })
      }}
    >
      <SaveFeedback save={save} unsavedText={() => ''} />
      <TextField id={ids.key} label="Key" hint="The pipeline's id in this pack. It can't change later." autoComplete="off" maxLength={40} value={key} onChange={(e) => { setKey(e.target.value) }} error={save.errors.key} />
      <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={title} error={save.errors.title} onChange={(e) => { setTitle(e.target.value) }} />
      <EditorActions kind="pipelines" item={undefined} noun="pipeline" listTo={engineRoutes.pipelines} pending={save.pending} />
    </form>
  )
}

/** FR-459: New pipeline: choose the canvas or YAML, then its key and title. */
function NewPipeline() {
  const [mode, setMode] = useState<Mode>('canvas')
  const option = (value: Mode, label: string, description: string) => (
    <label className="flex items-start gap-2 text-sm">
      <input
        id={value === 'canvas' ? ids.canvas : undefined}
        type="radio"
        name="pipeline-mode"
        value={value}
        className="mt-1 h-4 w-4"
        checked={mode === value}
        onChange={() => {
          setMode(value)
        }}
      />
      <span>
        <span className="font-medium">{label}</span>
        <span className="block text-muted-foreground">{description}</span>
      </span>
    </label>
  )
  return (
    <div className="flex flex-col gap-4">
      <fieldset className="flex flex-col gap-2">
        <legend className="mb-1 text-sm font-medium">Edit as</legend>
        {option('canvas', 'Canvas', 'Place agents, gates, flows and ends, and connect them. Saves as you go.')}
        {option('yaml', 'YAML', 'Write the engine definition, for routes, follow-ups and anything the canvas can’t show.')}
      </fieldset>
      {mode === 'canvas' ? <NewCanvasPipeline /> : <YamlPipelineEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    </div>
  )
}

const upload = {
  label: 'Upload a pipeline',
  accept: packFileTypes.pipeline,
  description: 'A pipelines/<key>.pipeline.yaml or <key>.canvas.json file. It opens on the canvas when the canvas can show it, else as YAML. A pipeline with the same key is replaced after you confirm.',
}

/** /engine/:id/pipelines (FR-459): the pack's pipelines (1–5), New (`?new=1`, canvas or YAML) and Upload. */
export function PipelinesPage() {
  return (
    <ComponentList
      kind="pipelines"
      title="Pipelines"
      noun="pipeline"
      listTo={engineRoutes.pipelines}
      itemTo={engineRoutes.pipeline}
      emptyDescription="A pipeline runs the pack's agents stage by stage, with gates between them. Create one, or upload a pipeline file."
      upload={upload}
      meta={(p) => (p.mode === 'canvas' ? 'Canvas' : 'YAML')}
      renderCreate={() => <NewPipeline />}
    />
  )
}

/**
 * /engine/:id/pipelines/:key (FR-459, FR-461): a `canvas` pipeline in the canvas editor, a `yaml` one as text with its
 * read-only graph. States: loading, not found or error, invalid (the diagnostics), conflict (Reload), read-only (Viewer).
 */
export function PipelinePage({ componentKey }: { componentKey: string }) {
  const { project } = useEngineProject()
  const item = usePackComponent(project.id, 'pipelines', componentKey)
  if (item.data?.mode === 'canvas') {
    return (
      <BuilderPage id="pack-pipelines-editor-title" title={item.data.title}>
        <CanvasPipeline pipeline={item.data} reload={() => item.refetch()} reloading={item.isFetching} />
      </BuilderPage>
    )
  }
  if (item.isPending || item.isError) {
    return (
      <BuilderPage id="pack-pipelines-editor-title" title="Pipeline">
        {item.isPending ? (
          <Loading label="Loading the pipeline…" />
        ) : (
          <ComponentLoadFailure error={item.error} onRetry={() => void item.refetch()} noun="pipeline" listTo={engineRoutes.pipelines} />
        )}
      </BuilderPage>
    )
  }
  return <ComponentEditorPage kind="pipelines" componentKey={componentKey} noun="pipeline" listTo={engineRoutes.pipelines} render={(props) => <YamlPipelineEditor {...props} />} />
}
