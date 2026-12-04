import { useState } from 'react'

import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextField } from '../../../components/ui/text-field'
import { headerProblems, secretPlaceholder, type HeaderRow } from './tool-model'

function HeaderRowFields({
  row,
  index,
  problem,
  secretNames,
  readOnly,
  onChange,
  onRemove,
}: {
  row: HeaderRow
  index: number
  problem: string | undefined
  secretNames: readonly string[]
  readOnly: boolean
  onChange: (row: HeaderRow) => void
  onRemove: () => void
}) {
  const label = row.name.trim() || `header ${String(index + 1)}`
  const [picked, setPicked] = useState('')
  // The secrets load after the form; until one is picked, the first is.
  const secret = secretNames.includes(picked) ? picked : (secretNames[0] ?? '')
  return (
    <li className="grid gap-2 rounded-lg border border-border p-3 md:grid-cols-[14rem_1fr_auto] md:items-end">
      <TextField
        label={`Name of header ${String(index + 1)}`}
        autoComplete="off"
        value={row.name}
        error={problem}
        readOnly={readOnly}
        onChange={(e) => {
          onChange({ ...row, name: e.target.value })
        }}
      />
      <TextField
        label={`Value of ${label}`}
        autoComplete="off"
        spellCheck={false}
        className="[&_input]:font-mono"
        value={row.value}
        readOnly={readOnly}
        onChange={(e) => {
          onChange({ ...row, value: e.target.value })
        }}
      />
      {!readOnly && (
        <Button variant="secondary" onClick={onRemove} aria-label={`Remove ${label}`}>
          Remove
        </Button>
      )}
      {!readOnly && secretNames.length > 0 && (
        <div className="flex flex-wrap items-end gap-2 md:col-span-3">
          <SelectField
            label={`Secret for ${label}`}
            value={secret}
            onChange={(e) => {
              setPicked(e.target.value)
            }}
          >
            {secretNames.map((n) => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </SelectField>
          <Button
            variant="secondary"
            aria-label={`Insert ${secret} into ${label}`}
            onClick={() => {
              onChange({ ...row, value: `${row.value}${secretPlaceholder(secret)}` })
            }}
          >
            Insert secret
          </Button>
        </div>
      )}
    </li>
  )
}

/**
 * FR-455, §4.107: a tool's static headers. A value may send a pack secret as `{{secret.NAME}}`: pick one of the pack's
 * secrets to insert it, or type a new name (an Owner then sets its value). Host, Content-Length, Transfer-Encoding,
 * Connection, Cookie and Proxy-* are refused.
 */
export function HeadersEditor({
  id,
  rows,
  secretNames,
  readOnly,
  error,
  onChange,
}: {
  id: string
  rows: readonly HeaderRow[]
  secretNames: readonly string[]
  readOnly: boolean
  error: string | undefined
  onChange: (rows: HeaderRow[]) => void
}) {
  const problems = headerProblems(rows)
  return (
    <fieldset id={id} className="flex flex-col gap-3" aria-describedby={`${id}-hint${error ? ` ${id}-error` : ''}`}>
      <legend className="text-sm font-medium">Headers</legend>
      <p id={`${id}-hint`} className="text-sm text-muted-foreground">
        Static values sent with every call. Use {'{{secret.NAME}}'} for a credential: the value is filled in at call time and
        redacted from every record.
      </p>
      {rows.length === 0 ? (
        <p className="text-sm text-muted-foreground">No headers.</p>
      ) : (
        <ol aria-label="Headers" className="flex flex-col gap-2">
          {rows.map((row, i) => (
            <HeaderRowFields
              key={i}
              row={row}
              index={i}
              problem={problems.get(i)}
              secretNames={secretNames}
              readOnly={readOnly}
              onChange={(next) => {
                onChange(rows.map((r, j) => (j === i ? next : r)))
              }}
              onRemove={() => {
                onChange(rows.filter((_, j) => j !== i))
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
              onChange([...rows, { name: '', value: '' }])
            }}
          >
            Add a header
          </Button>
        </div>
      )}
      {error && (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </fieldset>
  )
}
