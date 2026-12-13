import { Check, ChevronDown, Hand } from 'lucide-react'
import { useId, useState } from 'react'

import { panelClass } from '../../../../components/shared/panel-class'
import { buttonClasses } from '../../../../components/ui/button-classes'
import { cn } from '../../../../lib/utils'
import { demoGate, demoSteps, GATE_STEP_INDEX } from '../../content/demo-run'
import type { Decision } from './demo-replay'

const decidedAt = demoSteps[GATE_STEP_INDEX + 1]?.entries[0]?.at ?? ''

/** FR-568's Why panel, collapsed: a disclosure button and its region. */
function WhyPanel() {
  const [open, setOpen] = useState(false)
  const id = useId()
  const rows = [
    [demoGate.why.madeBy.label, [demoGate.why.madeBy.value]],
    [demoGate.why.inputs.label, demoGate.why.inputs.value],
    [demoGate.why.checks.label, demoGate.why.checks.value],
  ] as const
  return (
    <div className="mt-4 border-t border-border pt-3">
      <button
        type="button"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => {
          setOpen((o) => !o)
        }}
        className="inline-flex min-h-8 items-center gap-1 text-sm font-medium"
      >
        <ChevronDown aria-hidden="true" className={cn('size-4', open && 'rotate-180')} />
        {demoGate.why.toggle}
      </button>
      <div id={id} role="region" aria-label={demoGate.why.toggle} hidden={!open}>
        <dl className="mt-2 flex flex-col gap-2 text-sm">
          {rows.map(([label, values]) => (
            <div key={label}>
              <dt className="label text-muted-foreground">{label}</dt>
              {values.map((v) => (
                <dd key={v}>{v}</dd>
              ))}
            </div>
          ))}
        </dl>
      </div>
    </div>
  )
}

/**
 * FR-561, FR-567's layout: the gate card at "Review and send it yourself": what is decided (the application pack, with
 * a button that opens it), what Approve and Reject do (from the definition), the Why panel, and the two actions. Reject
 * shows what the definition does and offers Approve again; once approved, who decided and when.
 */
export function DemoGateCard({
  decision,
  onApprove,
  onReject,
  onOpen,
}: {
  decision: Decision
  onApprove: () => void
  onReject: () => void
  onOpen: () => void
}) {
  const approved = decision === 'approved'
  return (
    <section
      aria-labelledby="demo-gate-title"
      className={cn(panelClass, 'p-5', !approved && 'border-signal ring-1 ring-signal')}
      data-testid="demo-gate-card"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="demo-gate-title" className="text-lg font-semibold">
          {demoGate.title}
        </h2>
        {approved ? (
          <span className="inline-flex items-center gap-1.5 text-sm font-medium">
            <Check aria-hidden="true" className="size-4 text-success" />
            {demoGate.decided} · {decidedAt}
          </span>
        ) : (
          <span className="inline-flex items-center gap-1 rounded-full bg-signal px-2 py-0.5 text-xs font-medium text-primary-foreground">
            <Hand aria-hidden="true" className="size-3.5" />
            Waiting for you
          </span>
        )}
      </div>
      <p className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
        <span>
          <span className="text-muted-foreground">Decides on: </span>
          {demoGate.decidesOn}
        </span>
        <button type="button" onClick={onOpen} className="min-h-6 font-medium text-primary underline-offset-4 hover:underline">
          {demoGate.open}
        </button>
      </p>
      <dl className="mt-4 grid gap-3 text-sm sm:grid-cols-2">
        <div>
          <dt className="label text-muted-foreground">{demoGate.approve}</dt>
          <dd className="mt-1">{demoGate.approveDoes}</dd>
        </div>
        <div>
          <dt className="label text-muted-foreground">{demoGate.reject}</dt>
          <dd className="mt-1">{demoGate.rejectDoes}</dd>
        </div>
      </dl>
      <WhyPanel />
      {decision === 'rejected' && (
        <div className="mt-4 rounded-lg border border-border bg-muted p-4 text-sm" data-testid="demo-rejected">
          <p className="font-medium">{demoGate.rejected.title}</p>
          <p className="mt-1 text-muted-foreground">{demoGate.rejected.body}</p>
          <button type="button" onClick={onApprove} className={buttonClasses('primary', 'mt-3')}>
            {demoGate.rejected.approveAgain}
          </button>
        </div>
      )}
      {!approved && decision !== 'rejected' && (
        <div className="mt-4 flex flex-wrap gap-3">
          <button type="button" onClick={onApprove} className={buttonClasses('primary')}>
            {demoGate.approve}
          </button>
          <button type="button" onClick={onReject} className={buttonClasses('secondary')}>
            {demoGate.reject}
          </button>
        </div>
      )}
    </section>
  )
}
