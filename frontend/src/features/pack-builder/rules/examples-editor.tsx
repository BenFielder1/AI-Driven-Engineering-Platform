import { useEffect, useRef } from 'react'

import { Button } from '../../../components/ui/button'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { MAX_EXAMPLES, newRowId, type ExampleRow, type RowProblems } from './rule-model'

/** The id of an example's name field (a failing example's "Go to the example" focuses it). */
export const exampleNameId = (idPrefix: string, index: number) => `${idPrefix}-${String(index)}-name`

/**
 * FR-514: a rule's examples, up to 20: each a name, sample inputs (a JSON object by input name) and the findings it
 * should give, one per line (none: the rule should find nothing). Validation runs every example, so a rule that
 * disagrees with one can't run or be published.
 */
export function ExamplesEditor({
  idPrefix,
  rows,
  onChange,
  readOnly,
  problems,
  error,
  failing,
}: {
  idPrefix: string
  rows: readonly ExampleRow[]
  onChange: (rows: ExampleRow[]) => void
  readOnly: boolean
  /** Each row's problems, per field (by row id). */
  problems: ReadonlyMap<string, RowProblems>
  error?: string | undefined
  /** The names of the saved examples the rule fails (`RULE_EXAMPLE_FAILED`). */
  failing: ReadonlySet<string>
}) {
  const addButton = useRef<HTMLButtonElement>(null)
  // After Remove, the removed example's controls are gone: focus the previous example's name, else Add an example (which
  // is enabled again once the list is under the limit).
  const focusAfterRemove = useRef<string | null>(null)
  useEffect(() => {
    const target = focusAfterRemove.current
    if (target === null) return
    focusAfterRemove.current = null
    ;(document.getElementById(target) ?? addButton.current)?.focus()
  }, [rows])
  const set = (id: string, patch: Partial<ExampleRow>) => {
    onChange(rows.map((r) => (r.id === id ? { ...r, ...patch } : r)))
  }
  const full = rows.length >= MAX_EXAMPLES
  return (
    <fieldset id={idPrefix} className="flex flex-col gap-3">
      <legend className="text-sm font-medium">Examples</legend>
      <p className="text-sm text-muted-foreground">
        Sample inputs and the findings the rule should give, one per line (leave it empty when it should find nothing). Every example runs whenever
        the pack is checked. {rows.length} of {MAX_EXAMPLES}.
      </p>
      {error && <p className="text-sm text-destructive">{error}</p>}
      {rows.length === 0 && <p className="text-sm">No examples yet.</p>}
      <ol aria-label="Examples" className="flex flex-col gap-3">
        {rows.map((row, i) => {
          const label = row.name.trim() || `example ${String(i + 1)}`
          return (
            <li key={row.id} className="flex flex-col gap-2 rounded-lg border border-border p-3">
              {failing.has(row.name.trim()) && <p className="text-sm font-medium text-destructive">The rule doesn’t give these findings now.</p>}
              <TextField
                id={exampleNameId(idPrefix, i)}
                label={`Name of example ${String(i + 1)}`}
                autoComplete="off"
                maxLength={80}
                value={row.name}
                readOnly={readOnly}
                error={problems.get(row.id)?.name}
                onChange={(e) => {
                  set(row.id, { name: e.target.value })
                }}
              />
              <TextAreaField
                label={`Inputs of ${label}`}
                hint="JSON, by input name."
                rows={5}
                spellCheck={false}
                className="[&_textarea]:font-mono [&_textarea]:text-xs"
                value={row.inputs}
                readOnly={readOnly}
                error={problems.get(row.id)?.inputs}
                onChange={(e) => {
                  set(row.id, { inputs: e.target.value })
                }}
              />
              <TextAreaField
                label={`Expected findings of ${label}`}
                hint="One finding per line, in the order the rule gives them."
                rows={3}
                value={row.findings}
                readOnly={readOnly}
                onChange={(e) => {
                  set(row.id, { findings: e.target.value })
                }}
              />
              {!readOnly && (
                <div>
                  <Button
                    variant="ghost"
                    onClick={() => {
                      focusAfterRemove.current = i > 0 ? exampleNameId(idPrefix, i - 1) : ''
                      onChange(rows.filter((r) => r.id !== row.id))
                    }}
                  >
                    Remove {label}
                  </Button>
                </div>
              )}
            </li>
          )
        })}
      </ol>
      {!readOnly && (
        <div className="flex flex-wrap items-center gap-2">
          <Button
            ref={addButton}
            variant="secondary"
            disabled={full}
            onClick={() => {
              onChange([...rows, { id: newRowId(), name: '', inputs: '{}', findings: '', extra: {} }])
            }}
          >
            Add an example
          </Button>
          {full && <span className="text-sm text-muted-foreground">A rule holds at most {MAX_EXAMPLES} examples.</span>}
        </div>
      )}
    </fieldset>
  )
}
