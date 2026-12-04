import { useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem } from '../builder-common'
import { ComponentList } from '../component-list'
import { BackToList, ComponentEditorPage, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import { packFileTypes } from '../import-dialog'

const ids = { key: 'pipeline-key', title: 'pipeline-title', yaml: 'pipeline-yaml' } as const

/** A new pipeline's first lines: its id (the key), version and title; the stages are the author's. */
const starterYaml = (key: string, title: string) => `pipeline: ${key || '<key>'}\nversion: 1\ntitle: ${title || '<title>'}\n`

/**
 * FR-466: whether Start run offers the pipeline. The draft list (`GET /api/pipelines?projectId=`) leaves out pipelines
 * that don't compile, so one missing from it has errors.
 */
function Runnable({ pipelineKey }: { pipelineKey: string }) {
  const drafts = useScopedPipelines()
  if (!drafts.isSuccess) {
    return null
  }
  return drafts.data.some((p) => p.id === pipelineKey) ? (
    <Badge tone="success">Compiles: Start run offers it</Badge>
  ) : (
    <Badge tone="warning">Has errors: Start run doesn't offer it</Badge>
  )
}

/**
 * FR-459 (until the canvas, M92): a pipeline edited as its YAML definition. A saved pipeline may be invalid; a run
 * needs it to compile (FR-460, FR-466).
 */
function PipelineEditor({ item, editable, onReload, reloading }: EditorProps<'pipelines'>) {
  const [key, setKey] = useState(item?.key ?? '')
  const [title, setTitle] = useState(item?.title ?? '')
  // A new pipeline shows the starter lines (following its key and title) until the author edits the text.
  const [edited, setEdited] = useState<string | null>(item ? (item.yaml ?? '') : null)
  const yaml = edited ?? starterYaml(key, title)
  const save = useSaveComponent({ kind: 'pipelines', item, itemTo: engineRoutes.pipeline, noun: 'pipeline', fieldIds: ids })
  const readOnly = !editable

  const submit = () => {
    const errors: Record<string, string> = {}
    const keyError = item ? null : keyProblem(key, false)
    const titleError = titleProblem(title)
    if (keyError) {
      errors.key = keyError
    }
    if (titleError) {
      errors.title = titleError
    }
    if (yaml.trim() === '') {
      errors.yaml = 'Write the pipeline definition.'
    }
    save.save(errors, {
      create: () => ({ key, title: title.trim(), mode: 'yaml', yaml }),
      update: () => ({ title: title.trim(), mode: 'yaml', yaml, version: item?.version ?? 0 }),
    })
  }

  return (
    <form
      noValidate
      aria-label={item ? `Pipeline ${item.title}` : 'New pipeline'}
      className="flex flex-col gap-4"
      onSubmit={(e) => {
        e.preventDefault()
        submit()
      }}
    >
      <Alert tone="info">The canvas editor comes in a later milestone. For now a pipeline is edited as its YAML definition.</Alert>
      <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => yaml} />
      {item ? (
        <p className="flex flex-wrap items-center gap-2 text-sm">
          <span className="text-muted-foreground">Key</span>
          <code className="font-mono text-xs">{item.key}</code>
          <Runnable pipelineKey={item.key} />
        </p>
      ) : (
        <TextField id={ids.key} label="Key" hint="The pipeline's id in this pack. It can't change later." autoComplete="off" maxLength={40} value={key} onChange={(e) => { setKey(e.target.value) }} error={save.errors.key} />
      )}
      <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={title} readOnly={readOnly} error={save.errors.title} onChange={(e) => { setTitle(e.target.value) }} />
      <TextAreaField
        id={ids.yaml}
        label="Definition (YAML)"
        hint={item ? undefined : 'The engine definition language: stages, artefacts, statuses, gates. Name only this pack’s agents, templates and flows.'}
        rows={22}
        spellCheck={false}
        className="[&_textarea]:font-mono [&_textarea]:text-xs"
        value={yaml}
        readOnly={readOnly}
        error={save.errors.yaml}
        onChange={(e) => {
          setEdited(e.target.value)
        }}
      />
      {editable ? <EditorActions kind="pipelines" item={item} noun="pipeline" listTo={engineRoutes.pipelines} pending={save.pending} /> : <BackToList listTo={engineRoutes.pipelines} />}
    </form>
  )
}

const upload = {
  label: 'Upload a pipeline',
  accept: packFileTypes.pipeline,
  description: 'A pipelines/<key>.pipeline.yaml file. A pipeline with the same key is replaced after you confirm.',
}

/** /engine/:id/pipelines (FR-459): the pack's pipelines (1–5), New (`?new=1`) and Upload. */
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
      meta={() => 'YAML'}
      renderCreate={() => <PipelineEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    />
  )
}

/** /engine/:id/pipelines/:key (FR-459): one pipeline's YAML. */
export function PipelinePage({ componentKey }: { componentKey: string }) {
  return (
    <ComponentEditorPage
      kind="pipelines"
      componentKey={componentKey}
      noun="pipeline"
      listTo={engineRoutes.pipelines}
      render={(props) => <PipelineEditor {...props} />}
    />
  )
}
