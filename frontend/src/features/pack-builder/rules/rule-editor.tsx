import { useRef, useState } from 'react'

import { Badge } from '../../../components/ui/badge'
import { SelectField } from '../../../components/ui/select-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { isApiError } from '../../../lib/errors'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { keyProblem, TITLE_MAX, titleProblem, UsedBy } from '../builder-common'
import { BackToList, EditorActions, SaveFeedback, useSaveComponent, type EditorProps } from '../editor-kit'
import type { RuleType } from '../pack-api'
import { DefinitionEditor } from './definition-editor'
import { definitionKeysFor } from './definition-keys'
import { exampleNameId, ExamplesEditor } from './examples-editor'
import { RenderFields } from './render-fields'
import { joinRender, renderParts, starterRender, templateProblem, type RenderParts } from './render-model'
import { RenderPreview } from './render-preview'
import { RuleDiagnostics } from './rule-diagnostics'
import {
  diagnosticOfField,
  exampleFieldOf,
  examplesOf,
  exampleRows,
  fieldLine,
  formatJson,
  inputNamesOf,
  locatePath,
  offsetInString,
  orderDefinition,
  orderExample,
  parseDefinition,
  starterDefinition,
  withCheck,
  type CheckKind,
  type ExampleRow,
  type RuleCatalogue,
  type RuleDiagnostic,
  type RowProblems,
} from './rule-model'
import { RuleTestPanel } from './rule-test-panel'

const ids = {
  key: 'rule-key',
  title: 'rule-title',
  type: 'rule-type',
  // FR-618: a template rule's format and template (listed before `definition`, which owns its other fields).
  'definition.format': 'rule-format',
  'definition.template': 'rule-template',
  definition: 'rule-definition',
  examples: 'rule-examples',
} as const

export const ruleTypeLabels: Record<RuleType, string> = { check: 'Check', compute: 'Compute', fetch: 'Data source', render: 'Template' }

/** FR-513, FR-618: the types a new rule can be made as here (computations and data sources come from a rule file). */
const editableTypes: readonly RuleType[] = ['check', 'render']

/**
 * FR-452: what the user had typed, kept below the form after a conflict's reload: the title and type, the definition
 * text as typed (it may not parse), then every example as written (inputs as their text, findings one per line).
 */
export function unsavedRuleText(title: string, type: RuleType, definition: string, rows: readonly ExampleRow[]): string {
  const examples = rows.map((r) => ({ name: r.name, inputs: r.inputs, findings: r.findings.split('\n').filter((f) => f.trim() !== '') }))
  return [`Title: ${title}`, `Type: ${type}`, '', 'Definition:', definition, '', 'Examples:', formatJson(examples)].join('\n')
}

/** The examples' names a rule fails now (`RULE_EXAMPLE_FAILED` at `examples.<name>`). */
const failingExamples = (diagnostics: readonly RuleDiagnostic[]) =>
  new Set(diagnostics.filter((d) => d.code === 'RULE_EXAMPLE_FAILED').map((d) => d.path.replace(/^examples\.?/, '')))

/**
 * FR-513, FR-514, FR-520: a rule's editor: key, title and type; the definition (JSON, with completion and help from the
 * catalogue); the examples with their expected findings; the rule's problems at their path and position; what uses it;
 * and for a saved rule the tester.
 */
export function RuleEditor({
  item,
  editable,
  onReload,
  reloading,
  catalogue,
  onRetryCatalogue,
}: EditorProps<'rules'> & { catalogue: RuleCatalogue | undefined; onRetryCatalogue?: (() => void) | undefined }) {
  const { project } = useEngineProject()
  const definitionRef = useRef<HTMLTextAreaElement>(null)
  const templateRef = useRef<HTMLTextAreaElement>(null)
  const [key, setKey] = useState(item?.key ?? '')
  const [title, setTitle] = useState(item?.title ?? '')
  const [type, setType] = useState<RuleType>(item?.type ?? 'check')
  const [definition, setDefinition] = useState(() => formatJson(item && item.type !== 'render' ? orderDefinition(item.definition, catalogue) : starterDefinition))
  // FR-618: a template rule's parts (kept apart, so switching the type back and forth keeps what was written in each).
  const [render, setRender] = useState<RenderParts>(() => renderParts(item?.type === 'render' ? item.definition : starterRender))
  const [rows, setRows] = useState<ExampleRow[]>(() =>
    exampleRows(Array.isArray(item?.examples) ? (item.examples as unknown[]).map((e) => (typeof e === 'object' && e !== null ? orderExample(e as Record<string, unknown>) : e)) : []),
  )
  const [rowProblems, setRowProblems] = useState<ReadonlyMap<string, RowProblems>>(new Map())
  const [refused, setRefused] = useState<RuleDiagnostic[]>([])
  const save = useSaveComponent({
    kind: 'rules',
    item,
    itemTo: engineRoutes.rule,
    noun: 'rule',
    fieldIds: ids,
    fieldMessage: fieldLine,
    onApiError: (error) => {
      const fields = isApiError(error) ? error.fieldErrors : {}
      const refusedNow = Object.entries(fields).flatMap(([field, messages]) => messages.flatMap((m) => diagnosticOfField(field, m) ?? []))
      setRefused(refusedNow)
      // RuleValidation.ParseExamples: `examples[n]` and `examples[n].name` problems go under that example's fields too.
      const byRow = new Map<string, RowProblems>()
      for (const d of refusedNow) {
        const at = exampleFieldOf(d.path)
        const row = at ? rows[at.index] : undefined
        if (at && row) byRow.set(row.id, { ...byRow.get(row.id), [at.field]: d.message })
      }
      if (byRow.size > 0) setRowProblems(byRow)
    },
  })
  const readOnly = !editable
  const diagnostics = refused.length > 0 ? refused : (item?.diagnostics ?? [])
  const isRender = type === 'render'
  /** The definition as the API takes it (a template rule's parts joined), or the problem with it. */
  const parsedDefinition = (): { value: Record<string, unknown> } | { problem: string } => (isRender ? joinRender(render) : parseDefinition(definition))
  const joined = parsedDefinition()
  /** The definition as JSON text: where a problem's path is looked up and its formula shown. */
  const definitionText = isRender ? ('value' in joined ? formatJson(joined.value) : render.rest) : definition
  const newKeyProblem = item ? null : keyProblem(key, false)
  const previewKeyProblem = newKeyProblem ? `Enter the rule’s key to see the preview. ${newKeyProblem}` : null

  const submit = () => {
    setRefused([])
    const errors: Record<string, string> = {}
    const keyError = item ? null : keyProblem(key, false)
    const titleError = titleProblem(title)
    if (keyError) errors.key = keyError
    if (titleError) errors.title = titleError
    const parsed = parsedDefinition()
    if ('problem' in parsed) errors.definition = parsed.problem
    const templateError = isRender ? templateProblem(render.template) : null
    if (templateError) errors['definition.template'] = templateError
    const examples = examplesOf(rows)
    setRowProblems('problems' in examples ? examples.problems : new Map())
    if ('problems' in examples) errors.examples = 'Fix the highlighted examples.'
    const fields = {
      title: title.trim(),
      type,
      definition: 'value' in parsed ? parsed.value : null,
      examples: 'examples' in examples ? examples.examples : null,
    }
    save.save(errors, {
      create: () => ({ key, ...fields }),
      update: () => ({ ...fields, version: item?.version ?? 0 }),
    })
  }

  /** Put the caret where a problem is (FR-513: diagnostics at their path and position), or focus the failing example. */
  const show = (d: RuleDiagnostic) => {
    if (d.path.startsWith('examples')) {
      const name = d.path.replace(/^examples\.?/, '')
      const at = exampleFieldOf(d.path)
      const index = at ? at.index : rows.findIndex((r) => r.name.trim() === name)
      document.getElementById(index >= 0 ? exampleNameId(ids.examples, index) : ids.examples)?.focus()
      return
    }
    // FR-618: a template problem is at its character in the template; the format is its own field.
    if (isRender && (d.path === 'template' || d.path.startsWith('template.') || d.path.startsWith('template['))) {
      const at = Math.min(Math.max(d.position ?? 0, 0), render.template.length)
      templateRef.current?.focus()
      templateRef.current?.setSelectionRange(at, at)
      return
    }
    if (isRender && d.path === 'format') {
      document.getElementById(ids['definition.format'])?.focus()
      return
    }
    const el = definitionRef.current
    if (!el) return
    const text = isRender ? render.rest : definition
    const span = locatePath(text, d.path)
    const at = span ? (text.charAt(span.start) === '"' && d.position !== null ? offsetInString(text, span, d.position) : span.start) : 0
    el.focus()
    el.setSelectionRange(at, span && d.position === null ? span.end : at)
  }

  const addCheck = (kind: CheckKind) => {
    const next = withCheck(definition, kind)
    if (next !== null) {
      setDefinition(next)
    }
  }

  return (
    <div className="flex flex-col gap-4">
      <form
        noValidate
        aria-label={item ? `Rule ${item.title}` : 'New rule'}
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          submit()
        }}
      >
        <SaveFeedback save={save} onReload={onReload} reloading={reloading} unsavedText={() => unsavedRuleText(title, type, definitionText, rows)} />
        <RuleDiagnostics
          title={refused.length > 0 ? 'The rule wasn’t saved' : 'This rule can’t run yet'}
          diagnostics={diagnostics}
          definition={definitionText}
          template={isRender ? render.template : undefined}
          onShow={show}
        />
        {item ? (
          <p className="flex flex-wrap items-center gap-2 text-sm">
            <span className="text-muted-foreground">Key</span>
            <code className="font-mono text-xs">{item.key}</code>
            <Badge tone="info">{ruleTypeLabels[item.type]}</Badge>
          </p>
        ) : (
          <TextField
            id={ids.key}
            label="Key"
            hint="Pipelines name the rule by its key (rule: key). It can't change later."
            autoComplete="off"
            maxLength={40}
            value={key}
            error={save.errors.key}
            onChange={(e) => {
              setKey(e.target.value)
            }}
          />
        )}
        <TextField id={ids.title} label="Title" maxLength={TITLE_MAX} value={title} readOnly={readOnly} error={save.errors.title} onChange={(e) => { setTitle(e.target.value) }} />
        <SelectField
          id={ids.type}
          label="Type"
          hint="A check finds problems in an output or artefact; a template builds a Markdown or text document from them. Computations and data sources are written in a rule file and uploaded."
          value={type}
          disabled={readOnly}
          error={save.errors.type}
          onChange={(e) => {
            setType(e.target.value as RuleType)
          }}
        >
          {(Object.keys(ruleTypeLabels) as RuleType[]).map((t) => (
            <option key={t} value={t} disabled={!editableTypes.includes(t) && t !== item?.type}>
              {ruleTypeLabels[t]}
            </option>
          ))}
        </SelectField>
        {isRender ? (
          <>
            <RenderFields
              ids={{ format: ids['definition.format'], template: ids['definition.template'], rest: ids.definition }}
              parts={render}
              onChange={setRender}
              catalogue={catalogue}
              onRetryCatalogue={onRetryCatalogue}
              readOnly={readOnly}
              errors={{ format: save.errors['definition.format'], template: save.errors['definition.template'], rest: save.errors.definition }}
              templateRef={templateRef}
              restRef={definitionRef}
            />
            <RenderPreview
              projectId={project.id}
              ruleKey={item?.key ?? key}
              keyProblem={previewKeyProblem}
              editable={editable}
              definition={joined}
              definitionText={definitionText}
              template={render.template}
              rows={rows}
              onShow={show}
            />
          </>
        ) : (
          <DefinitionEditor
            id={ids.definition}
            value={definition}
            onChange={setDefinition}
            catalogue={catalogue}
            onRetryCatalogue={onRetryCatalogue}
            inputNames={inputNamesOf(definition)}
            readOnly={readOnly}
            error={save.errors.definition}
            textareaRef={definitionRef}
            onAddCheck={addCheck}
            keys={definitionKeysFor(type)}
          />
        )}
        <ExamplesEditor
          idPrefix={ids.examples}
          rows={rows}
          onChange={setRows}
          readOnly={readOnly}
          problems={rowProblems}
          error={save.errors.examples}
          failing={failingExamples(item?.diagnostics ?? [])}
        />
        {editable ? <EditorActions kind="rules" item={item} noun="rule" listTo={engineRoutes.rules} pending={save.pending} /> : <BackToList listTo={engineRoutes.rules} />}
      </form>
      {item && (
        <Section id="rule-used-by" title="Used by">
          <UsedBy projectId={project.id} usedBy={item.usedBy} noun="rule" />
        </Section>
      )}
      {item && (
        <RuleTestPanel
          projectId={project.id}
          rule={item}
          editable={editable}
          type={type}
          definition={() => {
            const parsed = parsedDefinition()
            return 'value' in parsed ? { text: definitionText, value: parsed.value } : parsed
          }}
        />
      )}
    </div>
  )
}
