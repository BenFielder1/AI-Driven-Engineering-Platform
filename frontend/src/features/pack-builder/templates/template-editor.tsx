import { useState } from 'react'

import type { Schemas } from '../../../api/client'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem, UsedBy } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import type { TemplateFormat } from '../pack-api'
import { SampleCheck, SchemaBuilder, schemaDraftOf, schemaOfDraft, type SchemaDraft } from './schema-builder'

type Approval = Schemas['ArtifactApproval']
type Cascade = Schemas['CascadeMode']
type Scope = Schemas['ArtifactScope']

export const formatLabels: Record<TemplateFormat, string> = { json: 'JSON', markdown: 'Markdown', text: 'Text' }
const approvalLabels: Record<Approval, string> = { required: 'A person approves each version', auto_lock: 'Locks when produced' }
const cascadeLabels: Record<Cascade, string> = {
  downstream: 'Invalidate what was built from it',
  self_and_downstream: 'Invalidate it and what was built from it',
  none: 'Invalidate nothing',
}
const scopeLabels: Record<Scope, string> = { run: 'Each run has its own', project: 'One per project, shared by runs' }

const ids = {
  key: 'template-key',
  title: 'template-title',
  format: 'template-format',
  schema: 'template-schema',
  skeleton: 'template-skeleton',
  approval: 'template-approval',
  cascade: 'template-cascade',
  scope: 'template-scope',
} as const

interface Draft {
  key: string
  title: string
  format: TemplateFormat
  skeleton: string
  approval: Approval
  cascade: Cascade
  input: boolean
  scope: Scope
}

/**
 * FR-454: an artefact template's editor: format, approval, cascade, input and scope; for `json` the schema (field
 * list or raw JSON) and a sample check, for `markdown` the skeleton the producing agent receives.
 */
export function TemplateEditor({ item, editable, onReload, reloading }: EditorProps<'artifacts'>) {
  const { project } = useEngineProject()
  const [draft, setDraft] = useState<Draft>({
    key: item?.key ?? '',
    title: item?.title ?? '',
    format: item?.format ?? 'json',
    skeleton: item?.skeleton ?? '',
    approval: item?.approval ?? 'required',
    cascade: item?.cascade ?? 'downstream',
    input: item?.input ?? false,
    scope: item?.scope ?? 'run',
  })
  const [schema, setSchema] = useState<SchemaDraft>(() => schemaDraftOf(item?.schema ?? null))
  const save = useSaveComponent({ kind: 'artifacts', item, itemTo: engineRoutes.template, noun: 'artefact template', fieldIds: ids })
  const readOnly = !editable
  const update = <F extends keyof Draft>(field: F, value: Draft[F]) => {
    setDraft((d) => ({ ...d, [field]: value }))
  }

  const submit = () => {
    const errors: Record<string, string> = {}
    const keyError = item ? null : keyProblem(draft.key, true)
    const titleError = titleProblem(draft.title)
    if (keyError) {
      errors.key = keyError
    }
    if (titleError) {
      errors.title = titleError
    }
    let schemaValue: unknown = null
    if (draft.format === 'json') {
      const result = schemaOfDraft(schema)
      if ('problem' in result) {
        errors.schema = result.problem
      } else {
        schemaValue = result.schema
      }
    }
    const fields = {
      title: draft.title.trim(),
      format: draft.format,
      // Only a json template has a schema and only a markdown one a skeleton (the API refuses either elsewhere).
      schema: schemaValue,
      skeleton: draft.format === 'markdown' && draft.skeleton.trim() !== '' ? draft.skeleton : null,
      approval: draft.approval,
      cascade: draft.cascade,
      input: draft.input,
      scope: draft.scope,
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
        aria-label={item ? `Artefact template ${item.title}` : 'New artefact template'}
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <SaveFeedback
          save={save}
          onReload={onReload}
          reloading={reloading}
          unsavedText={() => (schema.mode === 'json' ? schema.text : JSON.stringify(schemaOfDraft(schema), null, 2))}
        />
        {item ? (
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
          </p>
        ) : (
          <TextField
            id={ids.key}
            label="Key"
            hint="The artefact key pipelines name (lower case, digits and underscores). It can't change later."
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
        <div className="grid gap-4 md:grid-cols-2">
          <SelectField id={ids.format} label="Format" value={draft.format} disabled={readOnly} error={save.errors.format} onChange={(e) => { update('format', e.target.value as TemplateFormat) }}>
            {(Object.keys(formatLabels) as TemplateFormat[]).map((f) => (
              <option key={f} value={f}>
                {formatLabels[f]}
              </option>
            ))}
          </SelectField>
          <SelectField id={ids.approval} label="Approval" value={draft.approval} disabled={readOnly} onChange={(e) => { update('approval', e.target.value as Approval) }}>
            {(Object.keys(approvalLabels) as Approval[]).map((a) => (
              <option key={a} value={a}>
                {approvalLabels[a]}
              </option>
            ))}
          </SelectField>
          <SelectField id={ids.cascade} label="When it changes" value={draft.cascade} disabled={readOnly} onChange={(e) => { update('cascade', e.target.value as Cascade) }}>
            {(Object.keys(cascadeLabels) as Cascade[]).map((c) => (
              <option key={c} value={c}>
                {cascadeLabels[c]}
              </option>
            ))}
          </SelectField>
          <SelectField id={ids.scope} label="Scope" value={draft.scope} disabled={readOnly} onChange={(e) => { update('scope', e.target.value as Scope) }}>
            {(Object.keys(scopeLabels) as Scope[]).map((s) => (
              <option key={s} value={s}>
                {scopeLabels[s]}
              </option>
            ))}
          </SelectField>
        </div>
        <label className="flex min-h-11 items-center gap-2 text-sm">
          <input type="checkbox" className="size-4 accent-primary" checked={draft.input} disabled={readOnly} onChange={(e) => { update('input', e.target.checked) }} />
          A run input (people supply it when they start a run, or later)
        </label>
        {draft.format === 'json' && <SchemaBuilder id={ids.schema} draft={schema} onChange={setSchema} readOnly={readOnly} error={save.errors.schema} />}
        {draft.format === 'markdown' && (
          <TextAreaField
            id={ids.skeleton}
            label="Skeleton (optional)"
            hint="The starting Markdown the producing agent receives, e.g. the headings to fill in."
            rows={8}
            className="[&_textarea]:font-mono [&_textarea]:text-xs"
            value={draft.skeleton}
            readOnly={readOnly}
            error={save.errors.skeleton}
            onChange={(e) => {
              update('skeleton', e.target.value)
            }}
          />
        )}
        {draft.format === 'text' && <p className="text-sm text-muted-foreground">A text artefact is plain text, with no schema or skeleton.</p>}
        {editable ? (
          <EditorActions kind="artifacts" item={item} noun="artefact template" listTo={engineRoutes.templates} pending={save.pending} />
        ) : (
          <BackToList listTo={engineRoutes.templates} />
        )}
      </form>
      {draft.format === 'json' && (
        <Section id="template-sample-check" title="Check a sample">
          <SampleCheck draft={schema} />
        </Section>
      )}
      {item && (
        <Section id="template-used-by" title="Used by">
          <UsedBy projectId={project.id} usedBy={item.usedBy} noun="template" />
        </Section>
      )}
    </div>
  )
}
