import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { ruleDiagnosticMessage } from '../../../lib/errors'
import { formulaAt, type RuleDiagnostic } from './rule-model'

/** FR-618: a template can be 60,000 characters, so a long text shows only its line around the problem. */
const EXCERPT = 120

/**
 * A formula with the character at `position` marked (FR-514: a formula error "with its position"). A long one (a
 * template, FR-618) shows the line it is on, at most 120 characters either side, with its line number.
 */
export function MarkedFormula({ formula, position }: { formula: string; position: number | null }) {
  const long = formula.length > EXCERPT * 2
  if (position === null || position < 0 || position > formula.length) {
    return <code className="font-mono text-xs break-all">{long ? `${formula.slice(0, EXCERPT * 2)}…` : formula}</code>
  }
  let from = 0
  let to = formula.length
  let line: number | null = null
  if (long) {
    const lineEnd = formula.indexOf('\n', position)
    from = Math.max(formula.lastIndexOf('\n', position - 1) + 1, position - EXCERPT)
    to = Math.max(position + 1, Math.min(lineEnd < 0 ? formula.length : lineEnd, position + EXCERPT))
    line = formula.slice(0, position).split('\n').length
  }
  const at = formula.slice(position, position + 1)
  return (
    <code className="font-mono text-xs break-all">
      {line !== null && <span className="text-muted-foreground">{`Line ${String(line)}: `}</span>}
      {from > 0 && '…'}
      {formula.slice(from, position)}
      <span className="sr-only"> [here, character {position + 1}:] </span>
      <mark className="rounded-sm bg-warning/40 px-px text-foreground">{at === '' || at === '\n' ? ' ' : at}</mark>
      {formula.slice(position + 1, to)}
      {to < formula.length && '…'}
    </code>
  )
}

const plural = (n: number, word: string) => `${String(n)} ${word}${n === 1 ? '' : 's'}`

/** Where a diagnostic is, as people read it: "checks[0].that, character 5". */
export function diagnosticPlace(d: RuleDiagnostic): string {
  const path = d.path === '$' || d.path === '' ? 'the definition' : d.path
  return d.position !== null ? `${path}, character ${String(d.position + 1)}` : path
}

/**
 * FR-513, FR-514: a rule's problems, each at its path and position: the code's copy, the API's message, the formula with
 * the position marked, and a button that puts the caret there (or, for a failing example, focuses that example).
 */
export function RuleDiagnostics({
  title,
  diagnostics,
  definition,
  template,
  onShow,
}: {
  title: string
  diagnostics: readonly RuleDiagnostic[]
  /** The definition text, to show each formula. */
  definition: string
  /** FR-618: a template rule's template, where its `template` problems are marked (even while its JSON part doesn't parse). */
  template?: string | undefined
  onShow?: (d: RuleDiagnostic) => void
}) {
  if (diagnostics.length === 0) {
    return null
  }
  return (
    <Alert tone="error" title={`${title} (${plural(diagnostics.length, 'problem')})`}>
      <ul aria-label="Rule problems" className="mt-1 flex flex-col gap-2">
        {diagnostics.map((d, i) => {
          const formula = d.path.startsWith('examples') ? null : d.path === 'template' && template !== undefined ? template : formulaAt(definition, d.path)
          const copy = ruleDiagnosticMessage(d.code, d.path)
          return (
            <li key={`${d.path}:${String(i)}`} className="flex flex-col gap-1">
              <p>
                <code className="font-mono text-xs">{diagnosticPlace(d)}</code>: {d.message}
              </p>
              {copy && <p className="text-muted-foreground">{copy}</p>}
              {formula !== null && <MarkedFormula formula={formula} position={d.position} />}
              {onShow && (
                <div>
                  <Button
                    variant="secondary"
                    onClick={() => {
                      onShow(d)
                    }}
                  >
                    {d.path.startsWith('examples') ? 'Go to the example' : d.path === 'template' ? 'Show in the template' : 'Show in the definition'}
                    <span className="sr-only"> ({diagnosticPlace(d)})</span>
                  </Button>
                </div>
              )}
            </li>
          )
        })}
      </ul>
    </Alert>
  )
}
