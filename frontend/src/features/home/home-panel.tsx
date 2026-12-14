import { useId, type ReactNode } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { cn } from '../../lib/utils'

/** A Home section (FR-207, FR-564): a card with 16 px padding, its h2 and an optional "View all" link. */
export function HomePanel({ title, viewAll, children }: { title: string; viewAll?: ReactNode; children: ReactNode }) {
  const headingId = useId()
  return (
    <section aria-labelledby={headingId} className={cn(panelClass, 'flex flex-col gap-4 p-4')}>
      <div className="flex items-center justify-between gap-3">
        <h2 id={headingId} className="text-lg">
          {title}
        </h2>
        {viewAll}
      </div>
      {children}
    </section>
  )
}

export const viewAllClass = 'inline-flex min-h-6 items-center text-sm font-medium text-primary underline-offset-4 hover:underline'
