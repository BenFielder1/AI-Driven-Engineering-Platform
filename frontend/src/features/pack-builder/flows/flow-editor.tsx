import { useState } from 'react'

import type { Schemas } from '../../../api/client'
import { SelectField } from '../../../components/ui/select-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem, UsedBy } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import { usePackComponents, type FlowKind } from '../pack-api'
import { FlowDiagram } from './flow-diagram'
import { configOf, flowGraph, flowKindHelp, flowKindLabels, settingsOf, type FlowSettings } from './flow-model'
import { FlowSettingsForm } from './flow-settings-form'

const ids = { key: 'flow-key', title: 'flow-title', kind: 'flow-kind', config: 'flow-settings' } as const
const kinds = Object.keys(flowKindLabels) as FlowKind[]

/**
 * FR-458: a flow's editor. The kind decides the settings (participants and roles, sides, the answering and aggregating
 * agents, the mapped list, the drafts and who picks), and the diagram shows who speaks to whom as they change. Only the
 * pack's own agents can be chosen.
 */
export function FlowEditor({ item, editable, onReload, reloading }: EditorProps<'flows'>) {
  const { project } = useEngineProject()
  const agents = usePackComponents(project.id, 'agents')
  const [key, setKey] = useState(item?.key ?? '')
  const [title, setTitle] = useState(item?.title ?? '')
  const [kind, setKind] = useState<FlowKind>(item?.kind ?? 'conversation')
  const [settings, setSettings] = useState<FlowSettings>(() => settingsOf(item?.kind ?? 'conversation', item?.config ?? {}))
  const save = useSaveComponent({ kind: 'flows', item, itemTo: engineRoutes.flow, noun: 'flow', fieldIds: ids })
  const readOnly = !editable
  const agentOptions = (agents.data ?? []).map((a) => ({ key: a.key, title: a.title }))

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
    const config = configOf(kind, settings) as Schemas['JsonElement']
    save.save(errors, {
      create: () => ({ key, title: title.trim(), kind, config }),
      update: () => ({ title: title.trim(), kind, config, version: item?.version ?? 0 }),
    })
  }

  return (
    <div className="flex flex-col gap-4">
      <form
        noValidate
        aria-label={item ? `Flow ${item.title}` : 'New flow'}
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => JSON.stringify(configOf(kind, settings), null, 2)} />
        {item ? (
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
          </p>
        ) : (
          <TextField id={ids.key} label="Key" hint="Pipelines name the flow by its key. It can't change later." autoComplete="off" maxLength={40} value={key} onChange={(e) => { setKey(e.target.value) }} error={save.errors.key} />
        )}
        <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={title} readOnly={readOnly} error={save.errors.title} onChange={(e) => { setTitle(e.target.value) }} />
        <SelectField
          id={ids.kind}
          label="Kind"
          hint={flowKindHelp[kind]}
          value={kind}
          disabled={readOnly}
          error={save.errors.kind}
          onChange={(e) => {
            const next = e.target.value as FlowKind
            setKind(next)
            setSettings(settingsOf(next, configOf(kind, settings)))
          }}
        >
          {kinds.map((k) => (
            <option key={k} value={k}>
              {flowKindLabels[k]}
            </option>
          ))}
        </SelectField>
        <fieldset id={ids.config} className="flex flex-col gap-3" aria-describedby={save.errors.config ? `${ids.config}-error` : undefined}>
          <legend className="text-sm font-medium">Settings</legend>
          {agents.isSuccess && agentOptions.length === 0 && (
            <p className="text-sm text-muted-foreground">This pack has no agents yet. Add agents first, then arrange them here.</p>
          )}
          <FlowSettingsForm kind={kind} settings={settings} onChange={setSettings} agents={agentOptions} readOnly={readOnly} />
          {save.errors.config && (
            <p id={`${ids.config}-error`} className="text-sm text-destructive">
              {save.errors.config}
            </p>
          )}
        </fieldset>
        {editable ? <EditorActions kind="flows" item={item} noun="flow" listTo={engineRoutes.flows} pending={save.pending} /> : <BackToList listTo={engineRoutes.flows} />}
      </form>
      <Section id="flow-diagram" title="Who speaks to whom">
        <FlowDiagram graph={flowGraph(kind, settings)} />
      </Section>
      {item && (
        <Section id="flow-used-by" title="Used by">
          <UsedBy projectId={project.id} usedBy={item.usedBy} noun="flow" />
        </Section>
      )}
    </div>
  )
}
