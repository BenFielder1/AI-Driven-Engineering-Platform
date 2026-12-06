import { useId } from 'react'

import { SelectField } from '../../../components/ui/select-field'
import { Link } from '../../../lib/navigation'
import { checkRules, withChecks, type CanvasDiagnostic, type CanvasNodeData, type CheckEntry, type RuleEntry } from './canvas-document'
import type { CatalogItem, CatalogRule, CatalogRuleType } from './palette'

/**
 * FR-461, FR-513 (M95, D-1.0.0-57): the inspector's shared fields: checkbox lists and selects of pack components, the
 * check-rule pickers (validation, requirements, veto), and the problems the API reports at a field's path.
 */

type Option = CatalogItem & { link?: CatalogRule['link'] }

/**
 * The diagnostics at `data.<field>` (or inside it: `data.validators[1].rule`). With `rules`, only those about a rule
 * entry (`….rule`) or the list's shape (`DEF_PARSE`); with `rules: false`, the others (an agent entry).
 */
export function fieldDiagnostics(diagnostics: readonly CanvasDiagnostic[], field: string, rules?: boolean): CanvasDiagnostic[] {
  const at = new RegExp(`\\.data\\.${field}(\\[|\\.|$)`)
  return diagnostics.filter((d) => {
    if (!at.test(d.path)) {
      return false
    }
    if (rules === undefined) {
      return true
    }
    const aboutRule = d.path.endsWith('.rule') || d.code === 'DEF_PARSE'
    return rules ? aboutRule : !aboutRule
  })
}

/** Problems shown under a field, named by `id` for its `aria-describedby`. */
function FieldProblems({ id, diagnostics }: { id: string; diagnostics: readonly CanvasDiagnostic[] }) {
  if (diagnostics.length === 0) {
    return null
  }
  return (
    <ul id={id} className="flex flex-col gap-0.5 text-sm text-destructive">
      {diagnostics.map((d, i) => (
        <li key={`${d.code}-${d.path}-${String(i)}`}>
          <span className="sr-only">{d.code}: </span>
          {d.message}
        </li>
      ))}
    </ul>
  )
}

/**
 * A fieldset of checkboxes (inputs, validators, veto, approval modes, rules). A chosen key the options lack (a rule of
 * another pack version, an agent since deleted) stays listed, checked, so it can be cleared. An option with a link (a
 * rule) links to its page after its checkbox.
 */
export function CheckList({
  legend,
  hint,
  options,
  value,
  onChange,
  diagnostics = [],
  missing = 'not in this pack',
  empty = 'None in this pack yet.',
}: {
  legend: string
  hint?: string
  options: readonly Option[]
  value: readonly string[]
  onChange: (next: string[]) => void
  diagnostics?: readonly CanvasDiagnostic[]
  missing?: string
  empty?: string
}) {
  const id = useId()
  const unknown = value.filter((k) => !options.some((o) => o.key === k))
  const rows: (Option & { unknown?: true })[] = [...options, ...unknown.map((k) => ({ key: k, title: k, unknown: true as const }))]
  const described = [hint ? `${id}-hint` : null, diagnostics.length > 0 ? `${id}-problems` : null].filter(Boolean).join(' ') || undefined
  return (
    <fieldset className="flex flex-col gap-1" aria-describedby={described}>
      <legend className="text-sm font-medium">{legend}</legend>
      {hint && (
        <p id={`${id}-hint`} className="text-sm text-muted-foreground">
          {hint}
        </p>
      )}
      {rows.length === 0 ? (
        <p className="text-sm text-muted-foreground">{empty}</p>
      ) : (
        rows.map((o) => (
          <div key={o.key} className="flex flex-wrap items-center gap-x-2 text-sm">
            <label htmlFor={`${id}-${o.key}`} className="flex items-center gap-2">
              <input
                id={`${id}-${o.key}`}
                type="checkbox"
                className="h-4 w-4"
                checked={value.includes(o.key)}
                onChange={(e) => {
                  onChange(e.target.checked ? [...value, o.key] : value.filter((k) => k !== o.key))
                }}
              />
              {o.unknown ? (
                <>
                  <code className="font-mono text-xs">{o.key}</code> ({missing})
                </>
              ) : (
                <>
                  {o.title} <code className="font-mono text-xs text-muted-foreground">{o.key}</code>
                </>
              )}
            </label>
            {o.link && (
              <Link to={o.link.to} params={o.link.params} className="text-xs underline underline-offset-4" aria-label={`Open rule ${o.title}`}>
                Open
              </Link>
            )}
          </div>
        ))
      )}
      <FieldProblems id={`${id}-problems`} diagnostics={diagnostics} />
    </fieldset>
  )
}

/** A select of pack components, with "none" first and any unknown current key kept as an option. */
export function KeySelect({
  label,
  options,
  value,
  onChange,
  hint,
  diagnostics = [],
  missing = 'not in this pack',
}: {
  label: string
  options: readonly CatalogItem[]
  value: string
  onChange: (key: string) => void
  hint?: string
  diagnostics?: readonly CanvasDiagnostic[]
  missing?: string
}) {
  const known = value === '' || options.some((o) => o.key === value)
  return (
    <SelectField
      label={label}
      hint={hint}
      value={value}
      error={diagnostics.length > 0 ? diagnostics.map((d) => d.message).join(' ') : undefined}
      onChange={(e) => {
        onChange(e.target.value)
      }}
    >
      <option value="">None</option>
      {options.map((o) => (
        <option key={o.key} value={o.key}>
          {o.title} ({o.key})
        </option>
      ))}
      {!known && (
        <option value={value}>
          {value} ({missing})
        </option>
      )}
    </SelectField>
  )
}

/** The pack's rules of one type (as picker options, each linked to its page). */
export const rulesOfType = (rules: readonly CatalogRule[] | undefined, type: CatalogRuleType): CatalogRule[] => (rules ?? []).filter((r) => r.type === type)

type Patch = <K extends keyof CanvasNodeData>(field: K, value: CanvasNodeData[K]) => void

/**
 * FR-513 (D-1.0.0-57): a node's check rules for one place: `validators`, `veto` (beside their agents) or `requires`
 * (rules only). Choosing one adds `{ rule: <key> }` at the end of the list; clearing it removes that entry only.
 */
export function RulePicker({
  legend,
  hint,
  field,
  data,
  rules,
  diagnostics,
  patch,
}: {
  legend: string
  hint: string
  field: 'validators' | 'veto' | 'requires'
  data: CanvasNodeData
  rules: readonly CatalogRule[] | undefined
  diagnostics: readonly CanvasDiagnostic[]
  patch: Patch
}) {
  const list: CheckEntry[] = data[field] ?? []
  return (
    <CheckList
      legend={legend}
      hint={hint}
      options={rulesOfType(rules, 'check')}
      value={checkRules(list)}
      missing="not a check rule of this pack"
      empty="This pack has no check rules yet."
      diagnostics={fieldDiagnostics(diagnostics, field, true)}
      onChange={(keys) => {
        if (field === 'requires') {
          patch('requires', withChecks<RuleEntry>(data.requires, 'rule', keys))
        } else {
          patch(field, withChecks(list, 'rule', keys))
        }
      }}
    />
  )
}
