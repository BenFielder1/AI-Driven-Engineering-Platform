import { useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'

import { cn } from '../../../../lib/utils'

export interface HomeTab {
  id: string
  label: string
  panel: ReactNode
}

/**
 * FR-542 §3 (D-1.0.0-99): a small tabs component for the home page, following the WAI-ARIA tabs pattern, so `/` loads
 * no Radix code (SPEC §8 first-load budget). A `tablist` of `tab` buttons with `aria-selected` and `aria-controls`;
 * each `tabpanel` is labelled by its tab and hidden while inactive (all panels are in the server HTML). Roving
 * tabindex: only the selected tab is in the tab order. ArrowLeft/ArrowRight (wrapping), Home and End move focus and
 * select the tab (automatic activation). Focus uses the global `:focus-visible` outline.
 */
export function HomeTabs({ tabs, label, className }: { tabs: readonly HomeTab[]; label: string; className?: string }) {
  const baseId = useId()
  const [selected, setSelected] = useState(0)
  const refs = useRef<(HTMLButtonElement | null)[]>([])

  function select(index: number) {
    const next = (index + tabs.length) % tabs.length
    setSelected(next)
    refs.current[next]?.focus()
  }

  function onKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const keys: Record<string, number> = { ArrowRight: index + 1, ArrowLeft: index - 1, Home: 0, End: tabs.length - 1 }
    const target = keys[event.key]
    if (target === undefined) {
      return
    }
    event.preventDefault()
    select(target)
  }

  return (
    <div className={cn('flex flex-col gap-3', className)}>
      <div role="tablist" aria-label={label} className="inline-flex w-fit max-w-full items-center gap-1 overflow-x-auto rounded-lg bg-muted p-1 text-muted-foreground">
        {tabs.map((tab, i) => (
          <button
            key={tab.id}
            ref={(el) => {
              refs.current[i] = el
            }}
            type="button"
            role="tab"
            id={`${baseId}-tab-${tab.id}`}
            aria-selected={i === selected}
            aria-controls={`${baseId}-panel-${tab.id}`}
            tabIndex={i === selected ? 0 : -1}
            onClick={() => {
              setSelected(i)
            }}
            onKeyDown={(event) => {
              onKeyDown(event, i)
            }}
            className={cn(
              'inline-flex min-h-9 items-center justify-center rounded-sm border border-transparent px-3 text-sm font-medium whitespace-nowrap transition-colors hover:text-foreground',
              // §7.2: the selected tab is marked by a hairline border and the page colour, not a shadow.
              i === selected && 'border-border bg-background text-foreground',
            )}
          >
            {tab.label}
          </button>
        ))}
      </div>
      {tabs.map((tab, i) => (
        <div
          key={tab.id}
          role="tabpanel"
          id={`${baseId}-panel-${tab.id}`}
          aria-labelledby={`${baseId}-tab-${tab.id}`}
          hidden={i !== selected}
        >
          {tab.panel}
        </div>
      ))}
    </div>
  )
}
