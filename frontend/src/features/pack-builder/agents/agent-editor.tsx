import { useState } from 'react'

import { Badge } from '../../../components/ui/badge'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { useLlmProviders } from '../../connections/connections-api'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { llmProviderLabels } from '../../projects/labels'
import { fromCatalog } from '../../projects/model-options'
import { ModelPicker, ModelRetirementBadge, type GroupedCatalogModel } from '../../projects/model-picker'
import { keyProblem, TITLE_MAX, titleProblem, UsedBy } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import { AgentToolsField } from './agent-tools-field'
import { PromptPreviewPanel } from './prompt-preview-panel'

/** §4.103: a prompt is at most 60,000 characters. */
const PROMPT_MAX = 60_000

const ids = {
  key: 'agent-key',
  title: 'agent-title',
  description: 'agent-description',
  model: 'agent-model',
  prompt: 'agent-prompt',
  tools: 'agent-tools',
} as const

interface Draft {
  key: string
  title: string
  description: string
  model: string
  prompt: string
}

const PLACEHOLDER_HELP =
  'Markdown. {{BRIEF}} is filled with the input artefact `brief` (keys in upper case; add ? for an optional one, e.g. {{NOTES?}}). {{FEEDBACK?}} gets reviewer feedback on a retry. A line <!-- user --> splits the system prompt from the first user message.'

/**
 * FR-453: an agent's editor (FR-455: and the pack tools it may call). The key is fixed once created. Saving a changed prompt raises its prompt version by one
 * (the API does it), so prompt comparison tells versions apart. The pipelines that use the agent and a preview with
 * sample inputs are below the form.
 */
export function AgentEditor({ item, editable, onReload, reloading }: EditorProps<'agents'>) {
  const { project } = useEngineProject()
  const [tools, setTools] = useState<string[]>(item?.tools ?? [])
  const [draft, setDraft] = useState<Draft>({
    key: item?.key ?? '',
    title: item?.title ?? '',
    description: item?.description ?? '',
    model: item?.model ?? '',
    prompt: item?.prompt ?? '',
  })
  // FR-603: the model field searches every enabled provider's catalog and flags retiring models (M126 adds the provider).
  const providers = useLlmProviders()
  const catalog: GroupedCatalogModel[] = (providers.data ?? []).flatMap((p) =>
    p.catalog.map((m) => ({ ...m, group: llmProviderLabels[p.provider] })),
  )
  const chosenModel = catalog.find((m) => m.id === draft.model.trim())
  const save = useSaveComponent({ kind: 'agents', item, itemTo: engineRoutes.agent, noun: 'agent', fieldIds: ids })
  const set = (field: keyof Draft) => (e: { target: { value: string } }) => {
    setDraft((d) => ({ ...d, [field]: e.target.value }))
  }
  const promptChanged = item !== undefined && draft.prompt !== item.prompt

  const submit = () => {
    const errors: Record<string, string> = {}
    const keyError = item ? null : keyProblem(draft.key, false)
    const titleError = titleProblem(draft.title)
    if (keyError) errors.key = keyError
    if (titleError) errors.title = titleError
    if (draft.prompt.trim() === '') errors.prompt = 'Write the prompt.'
    else if (draft.prompt.length > PROMPT_MAX) errors.prompt = 'Use at most 60,000 characters.'
    const fields = {
      title: draft.title.trim(),
      description: draft.description.trim(),
      prompt: draft.prompt,
      model: draft.model.trim() === '' ? null : draft.model.trim(),
      // FR-455: the pack tools this agent may call.
      tools,
    }
    save.save(errors, {
      create: () => ({ key: draft.key, ...fields }),
      update: () => ({ ...fields, version: item?.version ?? 0 }),
    })
  }

  const readOnly = !editable
  return (
    <div className="flex flex-col gap-4">
      <form
        noValidate
        aria-label={item ? `Agent ${item.title}` : 'New agent'}
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => draft.prompt} />
        {item ? (
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
            <Badge tone="info">Prompt version {item.promptVersion}</Badge>
            {promptChanged && <span className="text-muted-foreground">Saving makes it version {item.promptVersion + 1}.</span>}
          </p>
        ) : (
          <TextField
            id={ids.key}
            label="Key"
            hint="Pipelines name the agent by its key. It can't change later."
            autoComplete="off"
            maxLength={40}
            value={draft.key}
            onChange={set('key')}
            error={save.errors.key}
          />
        )}
        <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={draft.title} onChange={set('title')} error={save.errors.title} readOnly={readOnly} />
        <TextAreaField
          id={ids.description}
          label="Description (optional)"
          rows={2}
          value={draft.description}
          onChange={set('description')}
          error={save.errors.description}
          readOnly={readOnly}
        />
        {readOnly ? (
          <div className="flex flex-col gap-1">
            <TextField id={ids.model} label="Model (optional)" value={draft.model} readOnly placeholder="The project's LLM settings" />
            <div>
              <ModelRetirementBadge model={chosenModel ? fromCatalog(chosenModel) : undefined} />
            </div>
          </div>
        ) : (
          <ModelPicker
            id={ids.model}
            label="Model (optional)"
            hint="A model this agent prefers. Search the catalog or enter any id. Blank uses the project's LLM settings."
            catalog={catalog}
            value={draft.model}
            onChange={(model) => {
              setDraft((d) => ({ ...d, model }))
            }}
            error={save.errors.model}
            emptyLabel="Use the project's LLM settings"
          />
        )}
        {!readOnly && providers.isError && (
          <p className="text-sm text-muted-foreground" data-testid="agent-model-catalog-error">
            The model catalog couldn&apos;t load, so enter a model id.
          </p>
        )}
        <TextAreaField
          id={ids.prompt}
          label="Prompt"
          hint={PLACEHOLDER_HELP}
          rows={14}
          className="[&_textarea]:font-mono [&_textarea]:text-xs"
          value={draft.prompt}
          onChange={set('prompt')}
          error={save.errors.prompt}
          readOnly={readOnly}
        />
        <AgentToolsField id={ids.tools} value={tools} onChange={setTools} readOnly={readOnly} error={save.errors.tools} />
        {editable ? <EditorActions kind="agents" item={item} noun="agent" listTo={engineRoutes.agents} pending={save.pending} /> : <BackToList listTo={engineRoutes.agents} />}
      </form>
      {item && (
        <Section id="agent-used-by" title="Used by">
          <UsedBy projectId={project.id} usedBy={item.usedBy} noun="agent" />
        </Section>
      )}
      <PromptPreviewPanel prompt={draft.prompt} />
    </div>
  )
}
