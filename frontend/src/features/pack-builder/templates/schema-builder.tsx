import { useId, useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { describeError, validateJson, type JsonSchema } from '../../../engine/schema-form/json-schema'
import { fieldProblems, fieldTypeLabels, fieldTypes, fieldsFromSchema, schemaFromFields, type FieldType, type SchemaField } from './schema-fields'

/** The schema being edited: as fields (with the root keywords kept aside) or as raw JSON text. */
export type SchemaDraft =
  | { mode: 'fields'; fields: SchemaField[]; extras: Record<string, unknown> }
  | { mode: 'json'; text: string }

/** A loaded schema's draft: the field list when it can show it exactly, else raw JSON. */
export function schemaDraftOf(schema: unknown): SchemaDraft {
  const asFields = schema === null || schema === undefined ? { fields: [], extras: undefined } : fieldsFromSchema(schema)
  if (asFields) {
    return { mode: 'fields', fields: asFields.fields, extras: asFields.extras ?? { $schema: 'https://json-schema.org/draft/2020-12/schema' } }
  }
  return { mode: 'json', text: JSON.stringify(schema, null, 2) }
}

/** The draft's schema, or the problem that stops it being one (invalid JSON, a bad field name). */
export function schemaOfDraft(draft: SchemaDraft): { schema: unknown } | { problem: string } {
  if (draft.mode === 'fields') {
    const problems = fieldProblems(draft.fields)
    return problems.size > 0 ? { problem: 'Fix the highlighted fields.' } : { schema: schemaFromFields(draft.fields, draft.extras) }
  }
  try {
    const parsed: unknown = JSON.parse(draft.text)
    return typeof parsed === 'object' && parsed !== null && !Array.isArray(parsed)
      ? { schema: parsed }
      : { problem: 'A schema is a JSON object.' }
  } catch {
    return { problem: "The schema isn't valid JSON." }
  }
}

function FieldRow({
  field,
  index,
  problem,
  readOnly,
  onChange,
  onRemove,
}: {
  field: SchemaField
  index: number
  problem: string | undefined
  readOnly: boolean
  onChange: (field: SchemaField) => void
  onRemove: () => void
}) {
  const label = field.name || `Field ${String(index + 1)}`
  return (
    <li className="grid gap-2 rounded-lg border border-border p-3 md:grid-cols-[1fr_10rem_auto] md:items-end">
      <TextField label={`Name of field ${String(index + 1)}`} value={field.name} error={problem} readOnly={readOnly} onChange={(e) => { onChange({ ...field, name: e.target.value }) }} />
      <SelectField label={`Type of ${label}`} value={field.type} disabled={readOnly} onChange={(e) => { onChange({ ...field, type: e.target.value as FieldType }) }}>
        {fieldTypes.map((t) => (
          <option key={t} value={t}>
            {fieldTypeLabels[t]}
          </option>
        ))}
      </SelectField>
      <label className="flex min-h-11 items-center gap-2 text-sm">
        <input type="checkbox" aria-label={`Required: ${label}`} className="size-4 accent-primary" checked={field.required} disabled={readOnly} onChange={(e) => { onChange({ ...field, required: e.target.checked }) }} />
        Required
      </label>
      <TextField
        label={`Description of ${label} (optional)`}
        className="md:col-span-2"
        value={field.description}
        readOnly={readOnly}
        onChange={(e) => {
          onChange({ ...field, description: e.target.value })
        }}
      />
      {!readOnly && (
        <Button variant="secondary" onClick={onRemove} aria-label={`Remove ${label}`}>
          Remove
        </Button>
      )}
    </li>
  )
}

/**
 * FR-454: a `json` template's schema as a field list, with a toggle to raw JSON (and back, when the field list can
 * show the JSON exactly). `error` is the schema's save error (e.g. the API's 400 VALIDATION for an invalid schema).
 */
export function SchemaBuilder({
  id,
  draft,
  onChange,
  readOnly,
  error,
  legend = 'Schema (JSON Schema, draft 2020-12)',
}: {
  id: string
  draft: SchemaDraft
  onChange: (draft: SchemaDraft) => void
  readOnly: boolean
  error: string | undefined
  /** The fieldset's legend (FR-455: a tool's input schema). */
  legend?: string
}) {
  const [toggleProblem, setToggleProblem] = useState<string | null>(null)
  const problems = draft.mode === 'fields' ? fieldProblems(draft.fields) : new Map<number, string>()

  const toJson = () => {
    setToggleProblem(null)
    const result = schemaOfDraft(draft)
    onChange({ mode: 'json', text: JSON.stringify('schema' in result ? result.schema : schemaFromFields([]), null, 2) })
  }
  const toFields = () => {
    const result = schemaOfDraft(draft)
    const asFields = 'schema' in result ? fieldsFromSchema(result.schema) : null
    if (!asFields) {
      setToggleProblem('problem' in result ? result.problem : 'This schema uses more than the field list can show, so it stays as JSON.')
      return
    }
    setToggleProblem(null)
    onChange({ mode: 'fields', fields: asFields.fields, extras: asFields.extras })
  }

  return (
    <fieldset id={id} className="flex flex-col gap-3" aria-describedby={error ? `${id}-error` : undefined}>
      <legend className="text-sm font-medium">{legend}</legend>
      <div className="flex flex-wrap gap-2">
        <Button variant={draft.mode === 'fields' ? 'primary' : 'secondary'} aria-pressed={draft.mode === 'fields'} onClick={toFields}>
          Field list
        </Button>
        <Button variant={draft.mode === 'json' ? 'primary' : 'secondary'} aria-pressed={draft.mode === 'json'} onClick={toJson}>
          Raw JSON
        </Button>
      </div>
      {toggleProblem && (
        <Alert tone="warning" role="status">
          {toggleProblem}
        </Alert>
      )}
      {draft.mode === 'fields' ? (
        <>
          {draft.fields.length === 0 ? (
            <p className="text-sm text-muted-foreground">No fields yet: any JSON object passes.</p>
          ) : (
            <ol aria-label="Schema fields" className="flex flex-col gap-2">
              {draft.fields.map((field, i) => (
                <FieldRow
                  key={i}
                  field={field}
                  index={i}
                  problem={problems.get(i)}
                  readOnly={readOnly}
                  onChange={(next) => {
                    onChange({ ...draft, fields: draft.fields.map((f, j) => (j === i ? next : f)) })
                  }}
                  onRemove={() => {
                    onChange({ ...draft, fields: draft.fields.filter((_, j) => j !== i) })
                  }}
                />
              ))}
            </ol>
          )}
          {!readOnly && (
            <div>
              <Button
                variant="secondary"
                onClick={() => {
                  onChange({ ...draft, fields: [...draft.fields, { name: '', type: 'string', required: false, description: '' }] })
                }}
              >
                Add a field
              </Button>
            </div>
          )}
        </>
      ) : (
        <TextAreaField
          label="Schema JSON"
          rows={14}
          className="[&_textarea]:font-mono [&_textarea]:text-xs"
          value={draft.text}
          readOnly={readOnly}
          onChange={(e) => {
            onChange({ mode: 'json', text: e.target.value })
          }}
        />
      )}
      {error && (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </fieldset>
  )
}

/**
 * FR-454: check a pasted sample against the schema being edited, in the browser (the engine's JSON Schema subset in
 * engine/schema-form; the engine checks the full draft 2020-12 at run time). Each failure names its property.
 */
export function SampleCheck({ draft }: { draft: SchemaDraft }) {
  const sampleId = useId()
  const [sample, setSample] = useState('')
  const [result, setResult] = useState<{ ok: boolean; messages: string[] } | null>(null)
  const check = () => {
    const schema = schemaOfDraft(draft)
    if ('problem' in schema) {
      setResult({ ok: false, messages: [schema.problem] })
      return
    }
    let value: unknown
    try {
      value = JSON.parse(sample)
    } catch {
      setResult({ ok: false, messages: ["The sample isn't valid JSON."] })
      return
    }
    const errors = validateJson(schema.schema as JsonSchema, value)
    setResult(errors.length === 0 ? { ok: true, messages: [] } : { ok: false, messages: errors.map(describeError) })
  }
  return (
    <div className="flex flex-col gap-3">
      <TextAreaField
        id={sampleId}
        label="Sample (JSON)"
        hint="Paste an example of what the producing agent should write."
        rows={6}
        className="[&_textarea]:font-mono [&_textarea]:text-xs"
        value={sample}
        onChange={(e) => {
          setSample(e.target.value)
          setResult(null)
        }}
      />
      <div>
        <Button variant="secondary" onClick={check}>
          Check the sample
        </Button>
      </div>
      <div role="status" aria-live="polite">
        {result &&
          (result.ok ? (
            <Alert tone="success">The sample matches the schema.</Alert>
          ) : (
            <Alert tone="error" title="The sample doesn't match the schema">
              <ul aria-label="Sample problems" className="mt-1 list-disc pl-5">
                {result.messages.map((m) => (
                  <li key={m}>{m}</li>
                ))}
              </ul>
            </Alert>
          ))}
      </div>
    </div>
  )
}
