import { useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { MarkdownView } from '../../../engine/markdown/markdown-view'
import { Section } from '../../../engine/pages/run-states'
import { errorMessages, isApiError, ruleTestErrorMessage } from '../../../lib/errors'
import { renderedDocument, renderFailure, type RenderFormat } from './render-model'
import { diagnosticPlace, MarkedFormula, RuleDiagnostics } from './rule-diagnostics'
import type { ExampleRow, RuleDiagnostic } from './rule-model'
import { useRenderPreview, type RuleTestResult } from './rules-api'

const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)

/** The example's (or the pasted) inputs as a JSON object, or the problem with them. */
function inputsOf(text: string): { value: Record<string, unknown> } | { problem: string } {
  try {
    const value: unknown = JSON.parse(text)
    return isRecord(value) ? { value } : { problem: 'The inputs are a JSON object by input name, such as { "notes": { … } }.' }
  } catch {
    return { problem: 'The inputs aren’t valid JSON. Write a JSON object by input name, such as { "notes": { … } }.' }
  }
}

/** The built document: Markdown rendered (react-markdown, no raw HTML; links keep only safe schemes) or text as written. */
function Document({ text, format }: { text: string; format: RenderFormat }) {
  if (text === '') {
    return <p className="text-sm text-muted-foreground">The template built an empty document.</p>
  }
  return format === 'markdown' ? (
    <div className="flex flex-col gap-2">
      <div className="rounded-md border border-border p-3">
        <MarkdownView content={text} label="Rendered preview" strictLinks />
      </div>
      <details className="rounded-md border border-border p-3 text-sm">
        <summary className="cursor-pointer font-medium">Markdown source</summary>
        <pre tabIndex={0} aria-label="Markdown source" className="mt-2 max-h-80 overflow-auto font-mono text-xs whitespace-pre-wrap">
          {text}
        </pre>
      </details>
    </div>
  ) : (
    <pre tabIndex={0} aria-label="Rendered preview" className="max-h-96 overflow-auto rounded-md border border-border p-3 font-mono text-xs whitespace-pre-wrap">
      {text}
    </pre>
  )
}

/** The one line a screen reader hears when the preview changes. */
function outcome(result: RuleTestResult | undefined, failure: Error | null): string {
  if (failure) return 'The preview couldn’t be built.'
  if (!result) return ''
  if (result.diagnostics.length > 0) return `The template has ${String(result.diagnostics.length)} problem${result.diagnostics.length === 1 ? '' : 's'}.`
  if (renderFailure(result.findings) !== null) return errorMessages.RENDER_FAILED
  return 'Preview updated.'
}

function PreviewResult({
  result,
  format,
  definition,
  template,
  onShow,
}: {
  result: RuleTestResult
  format: RenderFormat
  definition: string
  template: string
  onShow: (d: RuleDiagnostic) => void
}) {
  if (result.diagnostics.length > 0) {
    return <RuleDiagnostics title="The preview can’t be built" diagnostics={result.diagnostics} definition={definition} template={template} onShow={onShow} />
  }
  const failed = renderFailure(result.findings)
  const text = renderedDocument(result.output)
  const error = result.error
  // A template's run-time error positions are offsets in the template (RuleTemplateParser shifts them there).
  const at: RuleDiagnostic | null =
    error && error.position !== null ? { code: error.code, path: 'template', message: error.message, position: Math.min(error.position, template.length) } : null
  return (
    <div className="flex flex-col gap-3">
      {result.limitHit && (
        <Alert tone="warning" title="A limit stopped the template">
          The template went over a size or step limit: at most 1 MB of output, 10,000 items in an each block, and the rule’s step budget. Simplify it or its inputs.
        </Alert>
      )}
      {failed !== null && (
        <Alert tone="error" title={errorMessages.RENDER_FAILED}>
          <div className="flex flex-col gap-1">
            <p>{failed}</p>
            {error && at === null && (
              <p className="font-mono text-xs">
                {error.code}: {error.message}
              </p>
            )}
            {at && (
              <>
                <p>
                  <code className="font-mono text-xs">{diagnosticPlace(at)}</code>: {error?.code}
                </p>
                <MarkedFormula formula={template} position={at.position} />
                <div>
                  <Button
                    variant="secondary"
                    onClick={() => {
                      onShow(at)
                    }}
                  >
                    Show in the template
                    <span className="sr-only"> ({diagnosticPlace(at)})</span>
                  </Button>
                </div>
              </>
            )}
          </div>
        </Alert>
      )}
      {failed === null && text !== null && <Document text={text} format={format} />}
    </div>
  )
}

/**
 * FR-618: a template rule's live preview. The template in the editor (saved or not) is built on an example's inputs (the
 * examples as edited) or on pasted inputs, through the rule tester, as the user types: the key, definition, inputs and
 * any problem settle together (600 ms), a stale request is cancelled, and only settled outcomes are shown and announced.
 * Markdown is shown rendered without raw HTML (links only to https, http and mailto; no images); text as written.
 * Template problems show at their position, and a run-time failure as RENDER_FAILED. Contributors and up.
 */
export function RenderPreview({
  projectId,
  ruleKey,
  keyProblem,
  editable,
  definition,
  definitionText,
  template,
  rows,
  onShow,
}: {
  projectId: string
  ruleKey: string
  /** Why there is no preview yet for a new rule (its key isn't valid), or null. */
  keyProblem: string | null
  editable: boolean
  /** The definition in the editor, joined (or the problem with it). */
  definition: { value: Record<string, unknown> } | { problem: string }
  /** The same as JSON text, to show a problem's formula. */
  definitionText: string
  /** The template as written (its problems are marked in it even while the JSON part doesn't parse). */
  template: string
  rows: readonly ExampleRow[]
  onShow: (d: RuleDiagnostic) => void
}) {
  const [source, setSource] = useState<string>('')
  const [sample, setSample] = useState('{}')
  const row = rows.find((r) => r.id === source) ?? (source === 'sample' ? undefined : rows[0])
  const inputs = inputsOf(row ? row.inputs : sample)
  const problem = !editable ? null : (keyProblem ?? ('problem' in definition ? `Fix the definition first. ${definition.problem}` : 'problem' in inputs ? inputs.problem : null))
  const request = editable && problem === null && 'value' in definition && 'value' in inputs ? { definition: definition.value, inputs: inputs.value } : null
  const { query: preview, settled, waiting } = useRenderPreview(projectId, { key: ruleKey, request, problem })
  const failure = settled.request === null ? null : preview.error
  const format: RenderFormat = settled.request?.definition.format === 'text' ? 'text' : 'markdown'
  const busy = waiting || preview.isFetching

  if (!editable) {
    return (
      <Section id="rule-preview-title" title="Preview">
        <p className="text-sm text-muted-foreground">Contributors and Owners can preview a template.</p>
      </Section>
    )
  }

  return (
    <Section id="rule-preview-title" title="Preview">
      <div className="flex flex-col gap-3">
        <p className="text-sm text-muted-foreground">Builds the template in the editor, saved or not, as you type.</p>
        <SelectField
          label="Preview with"
          value={row ? row.id : 'sample'}
          onChange={(e) => {
            setSource(e.target.value)
          }}
        >
          {rows.map((r, i) => (
            <option key={r.id} value={r.id}>
              {r.name.trim() === '' ? `Example ${String(i + 1)}` : `Example: ${r.name}`}
            </option>
          ))}
          <option value="sample">Inputs written here</option>
        </SelectField>
        {!row && (
          <TextAreaField
            label="Preview inputs"
            hint="JSON, by input name."
            rows={6}
            spellCheck={false}
            className="[&_textarea]:font-mono [&_textarea]:text-xs"
            value={sample}
            onChange={(e) => {
              setSample(e.target.value)
            }}
          />
        )}
        <p role="status" aria-live="polite" aria-label="Preview outcome" className="sr-only">
          {busy ? '' : (settled.problem ?? outcome(preview.data, failure))}
        </p>
        <section aria-label="Preview result" aria-busy={busy} className="flex flex-col gap-2">
          {busy && <p className="text-xs text-muted-foreground">Updating…</p>}
          {settled.problem !== null ? (
            <p className="text-sm text-muted-foreground">{settled.problem}</p>
          ) : failure ? (
            <Alert tone="error" title="The preview couldn’t be built">
              {isApiError(failure, 'VALIDATION') && Object.keys(failure.fieldErrors).length > 0 ? Object.values(failure.fieldErrors).flat().join(' ') : ruleTestErrorMessage(failure)}
            </Alert>
          ) : preview.data ? (
            <PreviewResult result={preview.data} format={format} definition={definitionText} template={template} onShow={onShow} />
          ) : (
            <p className="text-sm text-muted-foreground">Building the preview…</p>
          )}
        </section>
      </div>
    </Section>
  )
}
