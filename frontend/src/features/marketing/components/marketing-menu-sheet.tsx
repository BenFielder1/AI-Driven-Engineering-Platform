import { ChevronDown } from 'lucide-react'
import { useState, type ReactNode, type RefObject } from 'react'

import { Sheet, SheetContent, SheetTitle } from '../../../components/ui/sheet'
import { usePathname } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { headerGroups, pricingLink, type NavGroup } from '../content/site-nav'
import { groupHoldsPath, navLinkClass } from './marketing-nav-menu'
import { SiteLink } from './site-link'

/** FR-585: one group as an accordion section (a disclosure button over its links), open when it holds the current page. */
function MenuGroup({ group, onNavigate }: { group: NavGroup; onNavigate: () => void }) {
  const pathname = usePathname()
  const [open, setOpen] = useState(() => groupHoldsPath(group, pathname))
  const panelId = `menu-panel-${group.id}`
  return (
    <li>
      <button
        type="button"
        aria-expanded={open}
        aria-controls={panelId}
        className={cn(navLinkClass, 'w-full justify-between text-foreground')}
        onClick={() => {
          setOpen(!open)
        }}
      >
        {group.label}
        <ChevronDown aria-hidden className={cn('size-4 transition-transform motion-reduce:transition-none', open && 'rotate-180')} />
      </button>
      <ul id={panelId} hidden={!open} className="mb-2 flex flex-col gap-0.5 pl-2">
        {group.items.map((item) => (
          <li key={item.label}>
            <SiteLink
              link={item}
              onNavigate={onNavigate}
              className="flex min-h-10 w-full items-center rounded-lg px-2.5 text-sm text-muted-foreground hover:text-foreground aria-[current=page]:font-medium aria-[current=page]:text-foreground"
            />
          </li>
        ))}
      </ul>
    </li>
  )
}

/**
 * FR-210, FR-585: the mobile menu sheet (Radix dialog: focus trapped, Escape closes). The header's groups as accordions,
 * then Pricing; Sign in and Get started (`actions`) stay pinned below the scrolling list, so they're always visible.
 * Loaded on first use by the marketing header, so the dialog code isn't part of `/`'s first-load JS (SPEC §8). Its
 * trigger lives in the header, so focus is returned to it explicitly on close.
 */
export default function MarketingMenuSheet({
  open,
  onOpenChange,
  triggerRef,
  actions,
}: {
  open: boolean
  onOpenChange: (open: boolean) => void
  triggerRef: RefObject<HTMLButtonElement | null>
  actions: ReactNode
}) {
  const close = () => {
    onOpenChange(false)
  }
  return (
    <Sheet open={open} onOpenChange={onOpenChange}>
      <SheetContent
        side="right"
        aria-describedby={undefined}
        className="gap-0 p-4 pt-14"
        onCloseAutoFocus={(event) => {
          event.preventDefault()
          triggerRef.current?.focus()
        }}
      >
        <SheetTitle className="sr-only">Menu</SheetTitle>
        <nav aria-label="Menu" className="min-h-0 flex-1 overflow-y-auto">
          <ul className="flex flex-col gap-1">
            {headerGroups.map((group) => (
              <MenuGroup key={group.id} group={group} onNavigate={close} />
            ))}
            <li>
              <SiteLink link={pricingLink} onNavigate={close} className={cn(navLinkClass, 'w-full')} />
            </li>
          </ul>
        </nav>
        <div className="mt-2 flex shrink-0 flex-col gap-2 border-t border-border pt-4">{actions}</div>
      </SheetContent>
    </Sheet>
  )
}
