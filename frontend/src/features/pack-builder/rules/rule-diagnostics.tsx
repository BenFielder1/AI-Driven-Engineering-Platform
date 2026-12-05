import { Alert } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { ruleDiagnosticMessage } from '../../../lib/errors'
import { formulaAt, type RuleDiagnostic } from './rule-model'

/** A formula with the character at `position` marked (FR-514: a formula error "with its position"). */
export function MarkedFormula({ formula, position }: { formula: string; position: number | null }) {
  if (position === null || position < 0 || position > formula.length) {
    return <code className="font-mono text-xs break-all">{formula}</code>
  }
  const at = formula.slice(position, position + 1)
  return (
    <code className="font-mono text-xs break-all">
      {formula.slice(0, position)}
      <span className="sr-only"> [here, character {position + 1}:] </span>
      <mark className="rounded-sm bg-warning/40 px-px text-foreground">{at === '' ? ' ' : at}</mark>
      {formula.slice(position + 1)}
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
  onShow,
}: {
  title: string
  diagnostics: readonly RuleDiagnostic[]
  /** The definition text, to show each formula. */
  definition: string
  onShow?: (d: RuleDiagnostic) => void
}) {
  if (diagnostics.length === 0) {
    return null
  }
  return (
    <Alert tone="error" title={`${title} (${plural(diagnostics.length, 'problem')})`}>
      <ul aria-label="Rule problems" className="mt-1 flex flex-col gap-2">
        {diagnostics.map((d, i) => {
          const formula = d.path.startsWith('examples') ? null : formulaAt(definition, d.path)
          const copy = ruleDiagnosticMessage(d.code)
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
                    {d.path.startsWith('examples') ? 'Go to the example' : 'Show in the definition'}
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
