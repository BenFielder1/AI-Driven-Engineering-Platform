import { useState } from 'react'

import { Button } from '../../../components/ui/button'
import { TextField } from '../../../components/ui/text-field'
import type { CheckKind, FormulaFunction, RuleCatalogue, Suggestion } from './rule-model'

const writtenAs: Record<string, string> = { formula: 'formula', name: 'name', unit: 'characters, words or items', flag: 'true or false' }

/** FR-520: a function or list macro: signature, what it returns, its parameters and an example with its result. */
function FunctionHelp({ fn, macro }: { fn: FormulaFunction; macro: boolean }) {
  return (
    <div className="flex flex-col gap-2 text-sm">
      <p>
        <code className="font-mono text-xs">{fn.signature}</code> returns {fn.returns}.{macro ? ' A list macro.' : ''}
      </p>
      <p>{fn.description}</p>
      {fn.parameters.length > 0 && (
        <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
          {fn.parameters.map((p) => (
            <div key={p.name} className="contents">
              <dt>
                <code className="font-mono text-xs">{p.name}</code>
              </dt>
              <dd className="text-muted-foreground">
                {p.type}
                {p.optional ? ', optional' : ''}: {p.description}
              </dd>
            </div>
          ))}
        </dl>
      )}
      <p>
        Example: <code className="font-mono text-xs">{fn.example}</code> gives <code className="font-mono text-xs">{fn.exampleResult}</code>
      </p>
    </div>
  )
}

/** FR-520: a check kind: when it finds something, its parameters, its message values and an example check. */
function CheckKindHelp({ kind, onAdd }: { kind: CheckKind; onAdd?: (kind: CheckKind) => void }) {
  return (
    <div className="flex flex-col gap-2 text-sm">
      <p>Finds something when {kind.findingWhen}.</p>
      <table className="w-full text-left text-xs">
        <caption className="sr-only">Parameters of {kind.name}</caption>
        <thead>
          <tr>
            <th scope="col" className="pr-2 font-medium">Parameter</th>
            <th scope="col" className="pr-2 font-medium">Written as</th>
            <th scope="col" className="font-medium">What it is</th>
          </tr>
        </thead>
        <tbody>
          {kind.parameters.map((p) => (
            <tr key={p.name} className="align-top">
              <td className="pr-2">
                <code className="font-mono">{p.name}</code>
                {p.required ? '' : ' (optional)'}
              </td>
              <td className="pr-2">
                {writtenAs[p.type] ?? p.type}
                {p.perItem ? ', per item' : ''}
              </td>
              <td>{p.description}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {kind.messageValues.length > 0 && <p>Its message may insert {kind.messageValues.map((v) => `{${v}}`).join(', ')}.</p>}
      <p>Example (as written in a rule file):</p>
      <pre className="overflow-auto rounded-md border border-border p-2 font-mono text-xs break-words whitespace-pre-wrap">{kind.example}</pre>
      <p>
        finds <code className="font-mono text-xs">{kind.exampleFinding}</code>
      </p>
      {onAdd && (
        <div>
          <Button variant="secondary" onClick={() => { onAdd(kind) }}>
            Add a {kind.name} check
          </Button>
        </div>
      )}
    </div>
  )
}

/** The help for one completion or catalogue entry. */
export function EntryHelp({ entry, onAddCheck }: { entry: Suggestion; onAddCheck?: (kind: CheckKind) => void }) {
  return (
    <div className="flex flex-col gap-1">
      <p className="font-medium">
        <code className="font-mono">{entry.name}</code> <span className="text-sm font-normal text-muted-foreground">({entry.kind})</span>
      </p>
      {entry.kind === 'check kind' ? (
        <CheckKindHelp kind={entry.entry} onAdd={onAddCheck} />
      ) : 'detail' in entry ? (
        <p className="text-sm">{entry.detail}</p>
      ) : (
        <FunctionHelp fn={entry.entry} macro={entry.kind === 'macro'} />
      )}
    </div>
  )
}

/**
 * FR-520: the whole catalogue to browse: the check kinds, then the functions by group, then the list macros, with a
 * filter. Choosing one shows its help (and for a check kind, "Add a … check").
 */
export function CatalogueBrowser({ catalogue, onChoose }: { catalogue: RuleCatalogue; onChoose: (entry: Suggestion) => void }) {
  const [filter, setFilter] = useState('')
  const match = (name: string) => name.toLowerCase().includes(filter.trim().toLowerCase())
  const groups = new Map<string, FormulaFunction[]>()
  for (const f of catalogue.functions.filter((x) => match(x.name))) {
    groups.set(f.group, [...(groups.get(f.group) ?? []), f])
  }
  const button = (entry: Suggestion) => (
    <li key={`${entry.kind}-${entry.name}`}>
      <button
        type="button"
        className="rounded-sm px-1 font-mono text-xs underline-offset-4 hover:underline focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none"
        aria-label={`${entry.name}, ${entry.kind}`}
        onClick={() => {
          onChoose(entry)
        }}
      >
        {entry.name}
      </button>
    </li>
  )
  const kinds = catalogue.checkKinds.filter((k) => match(k.name))
  const macros = catalogue.macros.filter((m) => match(m.name))
  return (
    <details className="rounded-md border border-border p-3 text-sm">
      <summary className="cursor-pointer font-medium">Catalogue: check kinds and functions</summary>
      <div className="mt-2 flex flex-col gap-3">
        <TextField label="Filter the catalogue" autoComplete="off" value={filter} onChange={(e) => { setFilter(e.target.value) }} />
        <div>
          <h4 className="font-medium">Check kinds</h4>
          <ul aria-label="Check kinds" className="flex flex-wrap gap-2">
            {kinds.map((k) => button({ name: k.name, kind: 'check kind', insert: k.name, entry: k }))}
          </ul>
        </div>
        {[...groups].map(([group, fns]) => (
          <div key={group}>
            <h4 className="font-medium">{group}</h4>
            <ul aria-label={`${group} functions`} className="flex flex-wrap gap-2">
              {fns.map((f) => button({ name: f.name, kind: 'function', insert: `${f.name}(`, entry: f }))}
            </ul>
          </div>
        ))}
        {macros.length > 0 && (
          <div>
            <h4 className="font-medium">List macros</h4>
            <ul aria-label="List macros" className="flex flex-wrap gap-2">
              {macros.map((m) => button({ name: m.name, kind: 'macro', insert: `${m.name}(`, entry: m }))}
            </ul>
          </div>
        )}
        {kinds.length === 0 && groups.size === 0 && macros.length === 0 && <p className="text-muted-foreground">Nothing matches.</p>}
      </div>
    </details>
  )
}
