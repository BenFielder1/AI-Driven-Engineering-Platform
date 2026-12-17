import { ChevronDown } from 'lucide-react'
import { useEffect, useRef, type KeyboardEvent } from 'react'

import { usePathname } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import type { NavGroup } from '../content/site-nav'
import { SiteLink } from './site-link'

/** FR-555: nav labels use the label style (Geist Mono, uppercase, text-xs, +0.04em). */
export const navLinkClass =
  'label inline-flex min-h-10 items-center rounded-lg px-2.5 text-muted-foreground transition-colors hover:text-foreground aria-[current=page]:text-foreground'

/** True when the current page is one of the group's internal links (its button is then drawn as current). */
export function groupHoldsPath(group: NavGroup, pathname: string): boolean {
  return group.items.some((item) => item.external !== true && item.hash === undefined && item.href === pathname)
}

/**
 * FR-585: one header group as a disclosure (WAI-ARIA disclosure pattern, not `role="menu"`): a button with
 * `aria-expanded` that shows a panel of links, each with a one-line description. Enter or Space toggles it; Escape closes
 * it and returns focus to the button; clicking outside it or tabbing out of it closes it. No Radix, so `/` keeps its
 * first-load budget (SPEC §8).
 */
export function NavDisclosure({
  group,
  open,
  onOpenChange,
}: {
  group: NavGroup
  open: boolean
  onOpenChange: (open: boolean) => void
}) {
  const pathname = usePathname()
  const wrapper = useRef<HTMLDivElement>(null)
  const button = useRef<HTMLButtonElement>(null)
  const panelId = `nav-panel-${group.id}`

  useEffect(() => {
    if (!open) {
      return undefined
    }
    const onPointerDown = (event: PointerEvent) => {
      if (event.target instanceof Node && !wrapper.current?.contains(event.target)) {
        onOpenChange(false)
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
    }
  }, [open, onOpenChange])

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape' && open) {
      event.preventDefault()
      onOpenChange(false)
      button.current?.focus()
    }
  }

  return (
    <div
      ref={wrapper}
      className="relative"
      onKeyDown={onKeyDown}
      onBlur={(event) => {
        // Tabbing out of the group closes it; a click on the panel's padding (no new focus target) doesn't.
        if (open && event.relatedTarget instanceof Node && !event.currentTarget.contains(event.relatedTarget)) {
          onOpenChange(false)
        }
      }}
    >
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-controls={panelId}
        data-current={groupHoldsPath(group, pathname) ? 'true' : undefined}
        className={cn(navLinkClass, 'gap-1 data-[current=true]:text-foreground aria-expanded:text-foreground')}
        onClick={() => {
          onOpenChange(!open)
        }}
      >
        {group.label}
        <ChevronDown aria-hidden className={cn('size-3.5 transition-transform motion-reduce:transition-none', open && 'rotate-180')} />
      </button>
      <div
        id={panelId}
        hidden={!open}
        data-testid={`nav-panel-${group.id}`}
        className="absolute top-full left-0 z-50 mt-2 w-80 rounded-xl border border-border bg-popover p-2 text-popover-foreground shadow-lg"
      >
        <ul className="flex flex-col gap-0.5">
          {group.items.map((item) => {
            const descriptionId = `${panelId}-${item.label.toLowerCase().replace(/[^a-z0-9]+/g, '-')}`
            return (
              <li key={item.label} className="relative rounded-lg px-3 py-2 transition-colors hover:bg-accent">
                <SiteLink
                  link={item}
                  describedBy={descriptionId}
                  onNavigate={() => {
                    onOpenChange(false)
                  }}
                  className="text-sm font-medium text-foreground after:absolute after:inset-0 after:rounded-lg aria-[current=page]:text-primary focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-offset-0 focus-visible:after:outline-ring focus-visible:after:outline-solid"
                />
                <p id={descriptionId} className="mt-0.5 text-sm text-muted-foreground">
                  {item.description}
                </p>
              </li>
            )
          })}
        </ul>
      </div>
    </div>
  )
}
