import { useEffect, useRef } from 'react'

import { Button } from '../../components/ui/button'
import type { ExecutionAction } from './execution-api'
import { PROGRESS_HEADING_ID } from './progress-summary'

const actionLabels: Record<ExecutionAction, { label: string; pending: string }> = {
  start: { label: 'Start execution', pending: 'Starting…' },
  pause: { label: 'Pause execution', pending: 'Pausing…' },
  resume: { label: 'Resume execution', pending: 'Resuming…' },
}

export interface Control {
  action: ExecutionAction
  /** Why the button is disabled; `null` when it can be used. */
  disabledReason: string | null
}

const buttonId = (action: ExecutionAction) => `execution-${action}`

/**
 * Pressing a control disables it, then often replaces it, and either drops the keyboard focus. Once nothing is pending,
 * focus goes to the same control if it is still there, else to another one, else to the Progress heading. It only moves
 * when it was on a control and nothing else has it now.
 */
function useKeepFocus(controls: readonly Control[], pending: boolean) {
  const focused = useRef<ExecutionAction | null>(null)
  const usable = controls.filter((c) => c.disabledReason === null).map((c) => c.action)
  const key = usable.join()
  useEffect(() => {
    const last = focused.current
    if (last === null || pending) {
      return
    }
    if (document.activeElement !== null && document.activeElement !== document.body) {
      return
    }
    const actions = key.split(',')
    const target = actions.includes(last) ? last : actions[0]
    focused.current = null
    document.getElementById(target ? buttonId(target as ExecutionAction) : PROGRESS_HEADING_ID)?.focus()
  }, [key, pending])
  return focused
}

/** FR-31, FR-37, FR-638: the start, pause and resume buttons, with why one can't be used or what holds execution. */
export function ExecutionControls({
  controls,
  onHold,
  pendingAction,
  onRun,
}: {
  controls: readonly Control[]
  /** Why execution is on hold, which Start or Resume ends. */
  onHold: string | null
  pendingAction: ExecutionAction | null
  onRun: (action: ExecutionAction) => void
}) {
  const focused = useKeepFocus(controls, pendingAction !== null)
  if (controls.length === 0) {
    return null
  }
  const endsHold = ({ action, disabledReason }: Control) => action !== 'pause' && disabledReason === null
  const holdNote = controls.some(endsHold) ? onHold : null
  const disabledReason = controls[0]?.disabledReason ?? null
  return (
    <div className="flex flex-col gap-2">
      <div className="flex flex-wrap gap-2">
        {controls.map((c) => (
          <Button
            key={c.action}
            id={buttonId(c.action)}
            variant={c.action === 'pause' ? 'secondary' : 'primary'}
            disabled={c.disabledReason !== null || pendingAction !== null}
            aria-describedby={c.disabledReason ? 'execution-control-reason' : endsHold(c) && holdNote ? 'execution-on-hold' : undefined}
            pending={pendingAction === c.action}
            pendingLabel={actionLabels[c.action].pending}
            onFocus={() => {
              focused.current = c.action
            }}
            onBlur={(event) => {
              // A browser may blur a button because it was disabled: the user hasn't moved on.
              if (!event.currentTarget.disabled) {
                focused.current = null
              }
            }}
            onClick={() => {
              onRun(c.action)
            }}
          >
            {actionLabels[c.action].label}
          </Button>
        ))}
      </div>
      <div aria-live="polite" className="text-sm">
        {holdNote && <p id="execution-on-hold">{holdNote}</p>}
      </div>
      {disabledReason && (
        <p id="execution-control-reason" className="text-sm text-muted-foreground">
          {disabledReason}
        </p>
      )}
    </div>
  )
}
