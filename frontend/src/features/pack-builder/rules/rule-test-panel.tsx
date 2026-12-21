import { useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage, isApiError, ruleTestErrorMessage } from '../../../lib/errors'
import type { PackRule, RuleType } from '../pack-api'
import { MarkedFormula, RuleDiagnostics } from './rule-diagnostics'
import { formatJson } from './rule-model'
import { useTestPackRule, type RuleTestResult, type RuleTraceEntry } from './rules-api'

const plural = (n: number, word: string) => `${String(n)} ${word}${n === 1 ? '' : 's'}`

/** A refused test as one line (429 names the wait; VALIDATION lists its field messages). */
function failureText(failure: Error): string {
  if (isApiError(failure, 'VALIDATION') && Object.keys(failure.fieldErrors).length > 0) {
    return Object.values(failure.fieldErrors).flat().join(' ')
  }
  return isApiError(failure) ? ruleTestErrorMessage(failure) : errorMessage(failure)
}

/** The one-line outcome a screen reader hears first. */
function outcome(result: RuleTestResult): string {
  if (result.diagnostics.length > 0) {
    return `The rule has ${plural(result.diagnostics.length, 'problem')}, so it didn’t run.`
  }
  const found = result.findings.length === 0 ? 'No findings' : plural(result.findings.length, 'finding')
  if (result.expected !== null) {
    return result.passed ? `Passed: ${found}, as the example expects.` : `Failed: ${found}; the example expects ${plural(result.expected.length, 'finding')}.`
  }
  return `${found}.`
}

function TraceValue({ entry }: { entry: RuleTraceEntry }) {
  if (entry.error) {
    return (
      <span className="text-destructive">
        {entry.error.code}: {entry.error.message}
        {entry.error.position !== null ? ` (character ${String(entry.error.position + 1)})` : ''}
      </span>
    )
  }
  if (entry.truncated) {
    return <span className="text-muted-foreground">Too large to show (over 16 KB)</span>
  }
  return <code className="font-mono text-xs break-all">{JSON.stringify(entry.value)}</code>
}

/** FR-514: each formula's value (or error, with its position), in evaluation order. */
function Trace({ trace }: { trace: readonly RuleTraceEntry[] }) {
  if (trace.length === 0) {
    return null
  }
  return (
    <details className="rounded-md border border-border p-3" open={trace.some((t) => t.error !== null)}>
      <summary className="cursor-pointer font-medium">Formula trace ({plural(trace.length, 'step')})</summary>
      <div className="mt-2 overflow-x-auto">
        <table className="w-full text-left text-xs">
          <caption className="sr-only">Each formula the rule worked out, with its value or error</caption>
          <thead>
            <tr>
              <th scope="col" className="pr-3 font-medium">Where</th>
              <th scope="col" className="pr-3 font-medium">Item</th>
              <th scope="col" className="pr-3 font-medium">Formula</th>
              <th scope="col" className="font-medium">Value</th>
            </tr>
          </thead>
          <tbody>
            {trace.map((t, i) => (
              <tr key={`${t.path}:${String(i)}`} className="border-t border-border/60 align-top">
                <td className="py-1 pr-3">
                  <code className="font-mono">{t.path}</code>
                </td>
                <td className="py-1 pr-3">{t.item ?? '—'}</td>
                <td className="py-1 pr-3">
                  <MarkedFormula formula={t.formula} position={t.error?.position ?? null} />
                </td>
                <td className="py-1">
                  <TraceValue entry={t} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  )
}

function FindingList({ label, findings }: { label: string; findings: readonly string[] }) {
  return findings.length === 0 ? (
    <p className="text-muted-foreground">None.</p>
  ) : (
    <ol aria-label={label} className="list-decimal pl-5">
      {findings.map((f, i) => (
        <li key={`${f}:${String(i)}`}>{f}</li>
      ))}
    </ol>
  )
}

/** FR-514: what a test came to: pass or fail, the findings (and the expected ones), the output, the error, the trace. */
function TestResult({ result, definition }: { result: RuleTestResult; definition: string }) {
  if (result.diagnostics.length > 0) {
    return <RuleDiagnostics title="The rule didn’t run" diagnostics={result.diagnostics} definition={definition} />
  }
  const tone = result.expected !== null ? (result.passed ? 'success' : 'danger') : result.findings.length === 0 ? 'success' : 'warning'
  const label = result.expected !== null ? (result.passed ? 'Passed' : 'Failed') : result.findings.length === 0 ? 'No findings' : 'Findings'
  return (
    <div className="flex flex-col gap-3 text-sm">
      <p className="flex flex-wrap items-center gap-2">
        <Badge tone={tone}>{label}</Badge>
        <span className="text-muted-foreground">{plural(result.steps, 'step')}</span>
      </p>
      {result.limitHit && (
        <Alert tone="warning" title="A limit stopped the rule">
          The rule went over a size, step or time limit, so its findings may be incomplete. Simplify the rule or its inputs.
        </Alert>
      )}
      {result.error && (
        <Alert tone="error" title="A formula failed">
          {result.error.code}: {result.error.message}
          {result.error.position !== null ? ` (character ${String(result.error.position + 1)})` : ''}
        </Alert>
      )}
      <div className={result.expected !== null ? 'grid gap-3 md:grid-cols-2' : ''}>
        <div>
          <p className="font-medium">Findings</p>
          <FindingList label="Findings" findings={result.findings} />
        </div>
        {result.expected !== null && (
          <div>
            <p className="font-medium">Expected</p>
            <FindingList label="Expected findings" findings={result.expected} />
          </div>
        )}
      </div>
      {result.output !== null && (
        <div>
          <p className="font-medium">Output</p>
          {/* FR-618: a template rule's output is its document, a JSON string: shown as written. */}
          <pre aria-label="Output" tabIndex={0} className="max-h-80 overflow-auto rounded-md border border-border p-3 font-mono text-xs whitespace-pre-wrap">
            {typeof result.output === 'string' ? result.output : formatJson(result.output)}
          </pre>
        </div>
      )}
      <Trace trace={result.trace} />
    </div>
  )
}

/**
 * FR-514: run the rule in the editor (saved or not) on one of its saved examples or on pasted sample inputs, and see
 * the findings, the output, each formula's value and any formula error with its position. Contributors and up.
 */
export function RuleTestPanel({
  projectId,
  rule,
  editable,
  type,
  definition,
}: {
  projectId: string
  rule: PackRule
  editable: boolean
  type: RuleType
  /** The definition as typed, parsed (or its problem). */
  definition: () => { text: string; value: unknown } | { problem: string }
}) {
  const test = useTestPackRule(projectId, rule.key)
  const saved = (Array.isArray(rule.examples) ? rule.examples : []).flatMap((e: unknown) =>
    typeof e === 'object' && e !== null && typeof (e as { name?: unknown }).name === 'string' ? [(e as { name: string }).name] : [],
  )
  const [source, setSource] = useState<'example' | 'inputs'>(saved.length > 0 ? 'example' : 'inputs')
  const [example, setExample] = useState(saved[0] ?? '')
  const [inputs, setInputs] = useState('{}')
  const [problem, setProblem] = useState<string | null>(null)
  const [ranOn, setRanOn] = useState('')

  if (!editable) {
    return (
      <Section id="rule-test-title" title="Test the rule">
        <p className="text-sm text-muted-foreground">Contributors and Owners can test a rule.</p>
      </Section>
    )
  }

  const run = () => {
    setProblem(null)
    const def = definition()
    if ('problem' in def) {
      setProblem(`Fix the definition first. ${def.problem}`)
      return
    }
    let sample: { example: string } | { inputs: unknown }
    if (source === 'example') {
      sample = { example }
    } else {
      try {
        sample = { inputs: JSON.parse(inputs) as unknown }
      } catch {
        setProblem('The sample inputs aren’t valid JSON. Write a JSON object by input name, such as { "doc": "…" }.')
        return
      }
    }
    setRanOn(def.text)
    test.mutate({ sample, type, definition: def.value })
  }

  const failure = test.error
  return (
    <Section id="rule-test-title" title="Test the rule">
      <div className="flex flex-col gap-4">
        <p className="text-sm text-muted-foreground">Runs the definition in the editor, saved or not. Saved examples are the ones last saved.</p>
        <fieldset className="flex flex-col gap-2">
          <legend className="text-sm font-medium">Run it on</legend>
          {(['example', 'inputs'] as const).map((value) => (
            <label key={value} className="flex items-center gap-2 text-sm">
              <input
                type="radio"
                name={`rule-test-source-${rule.key}`}
                className="size-4 accent-primary"
                value={value}
                checked={source === value}
                disabled={value === 'example' && saved.length === 0}
                onChange={() => {
                  setSource(value)
                }}
              />
              {value === 'example' ? (saved.length > 0 ? 'A saved example' : 'A saved example (none saved yet)') : 'Sample inputs'}
            </label>
          ))}
        </fieldset>
        {source === 'example' ? (
          <SelectField label="Example" value={example} onChange={(e) => { setExample(e.target.value) }}>
            {saved.map((name) => (
              <option key={name} value={name}>
                {name}
              </option>
            ))}
          </SelectField>
        ) : (
          <TextAreaField
            label="Sample inputs"
            hint="JSON, by input name."
            rows={8}
            spellCheck={false}
            className="[&_textarea]:font-mono [&_textarea]:text-xs"
            value={inputs}
            onChange={(e) => {
              setInputs(e.target.value)
            }}
          />
        )}
        <div>
          <Button pending={test.isPending} pendingLabel="Testing…" onClick={run}>
            Run test
          </Button>
        </div>
        {/* Only the one-line outcome is announced; the results below it are read at the user's pace. */}
        <p role="status" aria-live="polite" aria-label="Test outcome" className="sr-only">
          {problem ?? (failure ? `The test didn't run. ${failureText(failure)}` : test.isSuccess ? outcome(test.data) : '')}
        </p>
        <section aria-label="Test result" className="flex flex-col gap-2">
          {problem && <Alert tone="error">{problem}</Alert>}
          {!problem && test.isSuccess && <TestResult result={test.data} definition={ranOn} />}
          {!problem && failure && (
            <Alert tone="error" title="The test didn't run">
              {isApiError(failure, 'VALIDATION') && Object.keys(failure.fieldErrors).length > 0 ? (
                <ul className="list-disc pl-5">
                  {Object.values(failure.fieldErrors)
                    .flat()
                    .map((m) => (
                      <li key={m}>{m}</li>
                    ))}
                </ul>
              ) : (
                <p>{failureText(failure)}</p>
              )}
            </Alert>
          )}
        </section>
      </div>
    </Section>
  )
}
