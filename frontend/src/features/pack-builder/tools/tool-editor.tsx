import { useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { Link } from '../../../lib/navigation'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import type { ToolTier } from '../pack-api'
import { SchemaBuilder, schemaDraftOf, schemaOfDraft, type SchemaDraft } from '../templates/schema-builder'
import { HeadersEditor } from './headers-editor'
import { TierPicker } from './tier-picker'
import { headerProblems, headersOf, minimumTier, rowsOf, secretNamesIn, tierAllowed, tierLabels, toolMethods, urlProblem, type HeaderRow } from './tool-model'
import { ToolTestPanel } from './tool-test-panel'
import { usePackSecrets } from './tools-api'

const ids = {
  key: 'tool-key',
  title: 'tool-title',
  description: 'tool-description',
  inputSchema: 'tool-input-schema',
  method: 'tool-method',
  url: 'tool-url',
  headers: 'tool-headers',
  tier: 'tool-tier',
} as const

interface Draft {
  key: string
  title: string
  description: string
  method: string
  url: string
  tier: ToolTier
}

/** Secret names this tool's headers use that have no value yet (FR-455: their calls fail until an Owner sets them). */
function MissingSecrets({ names }: { names: readonly string[] }) {
  if (names.length === 0) {
    return null
  }
  return (
    <Alert tone="warning" role="status" title="Missing secret values">
      {names.join(', ')} {names.length === 1 ? 'has' : 'have'} no value, so calls fail until a project Owner sets{' '}
      {names.length === 1 ? 'it' : 'them'} under Pack secrets on the Tools page.
    </Alert>
  )
}

/**
 * FR-455: an HTTP tool's editor: the description the model reads, the input schema (field list or raw JSON), the method
 * and URL template, headers that may send pack secrets, and the tier. Below it: the agents that may call it, and for a
 * saved tool the test call (FR-457).
 */
export function ToolEditor({ item, editable, onReload, reloading }: EditorProps<'tools'>) {
  const { project } = useEngineProject()
  const secrets = usePackSecrets(project.id)
  const [draft, setDraft] = useState<Draft>({
    key: item?.key ?? '',
    title: item?.title ?? '',
    description: item?.description ?? '',
    method: item?.method ?? 'GET',
    url: item?.url ?? '',
    tier: item?.tier ?? 'read',
  })
  const [schema, setSchema] = useState<SchemaDraft>(() => schemaDraftOf(item?.inputSchema ?? null))
  const [headers, setHeaders] = useState<HeaderRow[]>(() => rowsOf(item?.headers ?? {}))
  const save = useSaveComponent({ kind: 'tools', item, itemTo: engineRoutes.tool, noun: 'tool', fieldIds: ids })
  const readOnly = !editable
  const update = <F extends keyof Draft>(field: F, value: Draft[F]) => {
    setDraft((d) => ({ ...d, [field]: value }))
  }
  const secretNames = secrets.isSuccess ? secrets.data.map((s) => s.name) : []
  const used = secretNamesIn(headers.map((h) => h.value))
  // Names the headers use (as typed, before saving) that have no value in the pack.
  const missing = secrets.isSuccess ? used.filter((n) => secrets.data.find((s) => s.name === n)?.hasValue !== true) : []

  const submit = () => {
    const errors: Record<string, string> = {}
    const keyError = item ? null : keyProblem(draft.key, false)
    const titleError = titleProblem(draft.title)
    if (keyError) errors.key = keyError
    if (titleError) errors.title = titleError
    if (draft.description.trim() === '') errors.description = 'Describe what the tool does: the model reads this to decide when to call it.'
    const result = schemaOfDraft(schema)
    if ('problem' in result) errors.inputSchema = result.problem
    const url = urlProblem(draft.url, 'schema' in result ? result.schema : null)
    if (url) errors.url = url
    if (headerProblems(headers).size > 0) errors.headers = 'Fix the highlighted headers.'
    const fields = {
      title: draft.title.trim(),
      description: draft.description.trim(),
      inputSchema: 'schema' in result ? result.schema : null,
      method: draft.method,
      url: draft.url.trim(),
      headers: headersOf(headers),
      tier: draft.tier,
    }
    save.save(errors, {
      create: () => ({ key: draft.key, ...fields }),
      update: () => ({ ...fields, version: item?.version ?? 0 }),
    })
  }

  return (
    <div className="flex flex-col gap-4">
      <form
        noValidate
        aria-label={item ? `Tool ${item.title}` : 'New tool'}
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => JSON.stringify({ ...draft, headers: headersOf(headers) }, null, 2)} />
        <MissingSecrets names={missing} />
        {item ? (
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
            <Badge tone={item.tier === 'destructive' ? 'danger' : item.tier === 'write' ? 'warning' : 'info'}>{tierLabels[item.tier]}</Badge>
          </p>
        ) : (
          <TextField
            id={ids.key}
            label="Key"
            hint="Agents name the tool by its key. It can't change later."
            autoComplete="off"
            maxLength={40}
            value={draft.key}
            onChange={(e) => {
              update('key', e.target.value)
            }}
            error={save.errors.key}
          />
        )}
        <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={draft.title} readOnly={readOnly} error={save.errors.title} onChange={(e) => { update('title', e.target.value) }} />
        <TextAreaField
          id={ids.description}
          label="Description"
          hint="The text the model sees: what the tool does and when to call it."
          rows={3}
          value={draft.description}
          readOnly={readOnly}
          error={save.errors.description}
          onChange={(e) => {
            update('description', e.target.value)
          }}
        />
        <SchemaBuilder id={ids.inputSchema} legend="Input schema (the arguments the model sends)" draft={schema} onChange={setSchema} readOnly={readOnly} error={save.errors.inputSchema} />
        <div className="grid gap-4 md:grid-cols-[10rem_1fr]">
          <SelectField
            id={ids.method}
            label="Method"
            value={draft.method}
            disabled={readOnly}
            error={save.errors.method}
            onChange={(e) => {
              const method = e.target.value
              // §4.107: the tier rises with the method; it never falls below the method's minimum.
              setDraft((d) => ({ ...d, method, tier: tierAllowed(method, d.tier) ? d.tier : minimumTier(method) }))
            }}
          >
            {toolMethods.map((m) => (
              <option key={m} value={m}>
                {m}
              </option>
            ))}
          </SelectField>
          <TextField
            id={ids.url}
            label="URL template"
            hint="https:// and a fixed host. {name} in the path or query is filled from a text, number or yes/no argument."
            autoComplete="off"
            spellCheck={false}
            className="[&_input]:font-mono"
            value={draft.url}
            readOnly={readOnly}
            error={save.errors.url}
            onChange={(e) => {
              update('url', e.target.value)
            }}
          />
        </div>
        <HeadersEditor id={ids.headers} rows={headers} secretNames={secretNames} readOnly={readOnly} error={save.errors.headers} onChange={setHeaders} />
        <TierPicker id={ids.tier} method={draft.method} value={draft.tier} readOnly={readOnly} error={save.errors.tier} onChange={(tier) => { update('tier', tier) }} />
        {editable ? <EditorActions kind="tools" item={item} noun="tool" listTo={engineRoutes.tools} pending={save.pending} /> : <BackToList listTo={engineRoutes.tools} />}
      </form>
      {item && (
        <Section id="tool-used-by" title="Used by agents">
          {item.usedByAgents.length === 0 ? (
            <p className="text-sm text-muted-foreground">No agent may call this tool yet. Choose it in an agent’s Tools.</p>
          ) : (
            <ul aria-label="Agents that may call it" className="flex flex-wrap gap-2 text-sm">
              {item.usedByAgents.map((agent) => (
                <li key={agent}>
                  <Link to={engineRoutes.agent} params={{ id: project.id, key: agent }} className="underline-offset-4 hover:underline">
                    {agent}
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Section>
      )}
      {item && <ToolTestPanel projectId={project.id} tool={item} editable={editable} />}
    </div>
  )
}
