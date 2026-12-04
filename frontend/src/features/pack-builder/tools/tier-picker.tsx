import type { ToolTier } from '../pack-api'
import { minimumTier, tierAllowed, tierExplanations, tierLabels, toolTiers } from './tool-model'

/**
 * FR-455, §4.107: a tool's tier, each with what it means. The method sets the minimum (GET read, POST/PUT/PATCH write,
 * DELETE destructive); the author may raise it, not lower it, so the tiers below the minimum are disabled.
 */
export function TierPicker({
  id,
  method,
  value,
  readOnly,
  error,
  onChange,
}: {
  id: string
  method: string
  value: ToolTier
  readOnly: boolean
  error: string | undefined
  onChange: (tier: ToolTier) => void
}) {
  const errorId = `${id}-error`
  return (
    <fieldset className="flex flex-col gap-2" aria-describedby={`${id}-hint${error ? ` ${errorId}` : ''}`}>
      <legend className="mb-1 text-sm font-medium">Tier</legend>
      <p id={`${id}-hint`} className="text-sm text-muted-foreground">
        A {method} tool is at least {tierLabels[minimumTier(method)].toLowerCase()}. You may raise the tier, not lower it.
      </p>
      {toolTiers.map((tier, index) => {
        const inputId = index === 0 ? id : `${id}-${tier}`
        const allowed = tierAllowed(method, tier)
        return (
          <div
            key={tier}
            className="flex items-start gap-3 rounded-lg border border-border bg-background p-3 has-checked:border-primary/60 has-checked:bg-primary/10"
          >
            <input
              type="radio"
              id={inputId}
              name={id}
              value={tier}
              checked={value === tier}
              disabled={readOnly || !allowed}
              aria-describedby={`${inputId}-desc`}
              className="mt-1 size-4 accent-primary"
              onChange={() => {
                onChange(tier)
              }}
            />
            <div>
              <label htmlFor={inputId} className="font-medium">
                {tierLabels[tier]}
              </label>
              <p id={`${inputId}-desc`} className="text-sm text-muted-foreground">
                {tierExplanations[tier]}
                {!allowed && ` Below the minimum for ${method}.`}
              </p>
            </div>
          </div>
        )
      })}
      {error && (
        <p id={errorId} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </fieldset>
  )
}
