import { ChevronRight } from 'lucide-react'
import { useId, useState, type ReactNode } from 'react'

import { cn } from '../../lib/utils'
import { StatusBadge } from './status-badge'

/** FR-568 row 1: who or what made it. */
export type WhyMadeBy =
  | { kind: 'agent'; role: string; model?: string | null; provider?: string | null; promptVersion?: string | null }
  | { kind: 'person'; name: string }
  | { kind: 'code'; stage: string }

/** FR-568 row 3: one rule, guard or check that ran. `flagged` is a non-blocking finding (it didn't stop anything). */
export interface WhyCheck {
  id: string
  name: string
  result: 'passed' | 'failed' | 'flagged'
  findings: readonly string[]
}

/**
 * FR-568: the Why panel's rows, in the spec's order. Each is optional: a row shows only when the API returned its data
 * (a missing row is a gap logged for 1.1.0, never a guess).
 */
export interface WhyRows {
  madeBy?: WhyMadeBy
  /** Run inputs and upstream artefacts with their versions; each item is a link where the host has one. */
  inputs?: readonly { id: string; node: ReactNode }[]
  checks?: readonly WhyCheck[]
  /** Attempts (more than one) and why each earlier attempt didn't stand. */
  retries?: { attempts: number; reasons: readonly string[] }
  /** Only when the artefact marks them. */
  assumptions?: readonly string[]
}

const checkTone = { passed: 'success', failed: 'destructive', flagged: 'warning' } as const
const checkWord = { passed: 'Passed', failed: 'Failed', flagged: 'Flagged' } as const

function MadeBy({ madeBy }: { madeBy: WhyMadeBy }) {
  if (madeBy.kind === 'person') {
    return <>{madeBy.name}</>
  }
  if (madeBy.kind === 'code') {
    return <>The pack’s code in {madeBy.stage} (no model)</>
  }
  const model = [madeBy.model, madeBy.provider && `(${madeBy.provider})`].filter(Boolean).join(' ')
  return (
    <>
      <span className="font-medium">{madeBy.role}</span>
      {model && <span className="block text-muted-foreground">Model {model}</span>}
      {madeBy.promptVersion && <span className="block text-muted-foreground">Prompt {madeBy.promptVersion}</span>}
    </>
  )
}

function Row({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid gap-1 sm:grid-cols-[8rem_1fr] sm:gap-3">
      <dt className="text-muted-foreground">{term}</dt>
      <dd className="min-w-0 break-words">{children}</dd>
    </div>
  )
}

/** Whether the rows hold anything to show. */
export const hasWhyRows = (rows: WhyRows): boolean =>
  [
    rows.madeBy !== undefined,
    (rows.inputs?.length ?? 0) > 0,
    (rows.checks?.length ?? 0) > 0,
    (rows.retries?.attempts ?? 0) > 1,
    (rows.assumptions?.length ?? 0) > 0,
  ].some(Boolean)

/**
 * FR-568: the rows, in order (Made by, Inputs used, Checks, Retries, Assumptions), only those present. It shows recorded
 * facts only: never model reasoning or prompts (a consumer's view keeps §4.111's rules, which the API applies).
 */
export function WhyRowsView({ rows, empty = 'Nothing is recorded about how this was made.' }: { rows: WhyRows; empty?: string }) {
  if (!hasWhyRows(rows)) {
    return <p className="text-sm text-muted-foreground">{empty}</p>
  }
  return (
    <dl className="flex flex-col gap-3 text-sm" data-testid="why-rows">
      {rows.madeBy && (
        <Row term="Made by">
          <MadeBy madeBy={rows.madeBy} />
        </Row>
      )}
      {rows.inputs && rows.inputs.length > 0 && (
        <Row term="Inputs used">
          <ul className="flex flex-wrap gap-x-3 gap-y-1">
            {rows.inputs.map((input) => (
              <li key={input.id}>{input.node}</li>
            ))}
          </ul>
        </Row>
      )}
      {rows.checks && rows.checks.length > 0 && (
        <Row term="Checks">
          <ul className="flex flex-col gap-2" aria-label="Checks">
            {rows.checks.map((check) => (
              <li key={check.id} className="flex flex-col gap-1" data-result={check.result}>
                <span className="flex flex-wrap items-center gap-2">
                  <StatusBadge tone={checkTone[check.result]}>{checkWord[check.result]}</StatusBadge>
                  <span>{check.name}</span>
                </span>
                {check.findings.length > 0 && (
                  <ul className="ml-4 list-disc text-muted-foreground">
                    {check.findings.map((f, i) => (
                      // Findings can repeat; their order is the record's, so the index keys them.
                      <li key={i} className="whitespace-pre-wrap">
                        {f}
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            ))}
          </ul>
        </Row>
      )}
      {rows.retries !== undefined && rows.retries.attempts > 1 && (
        <Row term="Retries">
          <span>{String(rows.retries.attempts)} attempts</span>
          {rows.retries.reasons.length > 0 && (
            <ul className="ml-4 list-disc text-muted-foreground">
              {rows.retries.reasons.map((r, i) => (
                <li key={i} className="whitespace-pre-wrap">
                  {r}
                </li>
              ))}
            </ul>
          )}
        </Row>
      )}
      {rows.assumptions && rows.assumptions.length > 0 && (
        <Row term="Assumptions">
          <ul className="ml-4 list-disc">
            {rows.assumptions.map((a, i) => (
              <li key={i}>{a}</li>
            ))}
          </ul>
        </Row>
      )}
    </dl>
  )
}

/**
 * FR-568: the Why panel, a disclosure (a button with `aria-expanded` and the region it controls), collapsed by default.
 * Its content renders only while open, so a closed panel costs no requests. `label` names what it explains ("Why: Plan
 * draft v2").
 */
export function WhyPanel({ label, children, className }: { label: string; children: ReactNode; className?: string }) {
  const [open, setOpen] = useState(false)
  const id = useId()
  const regionId = `${id}-why`
  const buttonId = `${id}-why-button`
  return (
    <div className={cn('flex flex-col gap-2', className)} data-slot="why-panel">
      <button
        id={buttonId}
        type="button"
        aria-expanded={open}
        aria-controls={regionId}
        onClick={() => {
          setOpen((o) => !o)
        }}
        className="inline-flex min-h-8 w-fit items-center gap-1 rounded-md text-sm font-medium text-primary hover:underline"
      >
        <ChevronRight aria-hidden className={cn('size-4 transition-transform', open && 'rotate-90')} />
        Why
        <span className="sr-only">: {label}</span>
      </button>
      <div id={regionId} role="region" aria-labelledby={buttonId} hidden={!open} className="rounded-md border border-border/60 p-3">
        {open && children}
      </div>
    </div>
  )
}
