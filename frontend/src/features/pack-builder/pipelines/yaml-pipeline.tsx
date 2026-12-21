import { useMemo, useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { useScopedPipelines } from '../../../engine/api/pipeline-scope'
import { DiagnosticsList } from '../../../engine/canvas/editor/outline-panel'
import { DefinitionGraphView } from '../../../engine/canvas/run-graph'
import { useEngineProject, engineRoutes } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import { PipelineBuiltIns } from '../pack-page/locked-built-in'
import { diagnosticsState, usePipelineDiagnostics } from './pipeline-hooks'

const ids = { key: 'pipeline-key', title: 'pipeline-title', yaml: 'pipeline-yaml' } as const

/** A new pipeline's first lines: its id (the key), version and title; the stages are the author's. */
const starterYaml = (key: string, title: string) => `pipeline: ${key || '<key>'}\nversion: 1\ntitle: ${title || '<title>'}\n`

/**
 * FR-466: whether Start run offers the pipeline. The draft list (`GET /api/pipelines?projectId=`) holds only the
 * pipelines that compile, so one missing from it has errors.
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
 * FR-459: the read-only graph beside the YAML: the saved pipeline's compiled definition (the draft snapshot holds only
 * pipelines that compile, so a pipeline with errors has no graph until they are fixed).
 */
function YamlGraph({ pipelineKey, title }: { pipelineKey: string; title: string }) {
  const drafts = useScopedPipelines()
  const draft = drafts.data?.find((p) => p.id === pipelineKey)
  if (drafts.isPending) {
    return null
  }
  if (!draft) {
    return <p className="text-sm text-muted-foreground">The graph shows once the saved pipeline compiles.</p>
  }
  return <DefinitionGraphView pipelineId={draft.id} hash={draft.hash} title={title} />
}

/** FR-460: the YAML's diagnostics, checked as the author types (the saved pipeline when nothing changed). */
function YamlProblems({ pipelineKey, yaml }: { pipelineKey: string; yaml: string }) {
  const { project } = useEngineProject()
  const body = useMemo(() => ({ canvas: null, yaml }), [yaml])
  const diagnostics = usePipelineDiagnostics(project.id, pipelineKey, body)
  return (
    <DiagnosticsList
      diagnostics={diagnostics.data ?? []}
      state={diagnosticsState(diagnostics)}
      onShow={() => {
        // YAML diagnostics name a path in the definition, not a canvas node.
      }}
    />
  )
}

/**
 * FR-459: a `yaml` pipeline: the definition text with live diagnostics and, beside it, its read-only graph. A pipeline
 * the canvas can't express (routes, follow-ups, outcomes…) stays here; it isn't converted.
 */
export function YamlPipelineEditor({ item, editable, onReload, reloading }: EditorProps<'pipelines'>) {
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

  const text = (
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
  )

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
      <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => yaml} />
      {item ? (
        <>
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
            <span className="text-muted-foreground">· YAML</span>
            <Runnable pipelineKey={item.key} />
          </p>
          <Alert tone="info">This pipeline is edited as YAML: the canvas can't show everything it uses. The graph beside it is read-only.</Alert>
        </>
      ) : (
        <TextField id={ids.key} label="Key" hint="The pipeline's id in this pack. It can't change later." autoComplete="off" maxLength={40} value={key} onChange={(e) => { setKey(e.target.value) }} error={save.errors.key} />
      )}
      <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={title} readOnly={readOnly} error={save.errors.title} onChange={(e) => { setTitle(e.target.value) }} />
      {item ? (
        <div className="grid gap-4 lg:grid-cols-2">
          <div className="flex min-w-0 flex-col gap-4">
            {text}
            <YamlProblems pipelineKey={item.key} yaml={yaml} />
            {/* FR-622: the official built-ins this pipeline keeps, as locked parts. */}
            <PipelineBuiltIns yaml={yaml} />
          </div>
          <div className="min-w-0">
            <YamlGraph pipelineKey={item.key} title={item.title} />
          </div>
        </div>
      ) : (
        text
      )}
      {editable ? <EditorActions kind="pipelines" item={item} noun="pipeline" listTo={engineRoutes.pipelines} pending={save.pending} /> : <BackToList listTo={engineRoutes.pipelines} />}
    </form>
  )
}
