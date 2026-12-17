import type { ReactNode } from 'react'

import { BrandLockup } from '../../components/brand'
import { panelClass } from '../../components/shared/panel-class'
import { Link } from '../../lib/navigation'
import { useDocumentTitle } from '../../lib/use-document-title'
import { cn } from '../../lib/utils'

/** The lockup as a link home (FR-223). */
function HomeLogo({ className }: { className?: string }) {
  return (
    <Link to="/" aria-label="Tevrin home" className={cn('inline-flex min-h-10 items-center rounded-lg', className)}>
      <BrandLockup className="scale-125" />
    </Link>
  )
}

/**
 * /login and /register (FR-223, FR-538): a centred card with a hairline border and no shadow (FR-583, §7.2: no glow, no
 * decorative indigo): the logo (→ `/`), the page title (h1) and the content (the redirect status, a sign-in error, or a
 * Git-host link to confirm).
 */
export function AuthCard({ title, description, children }: { title: string; description?: ReactNode; children: ReactNode }) {
  useDocumentTitle(title)
  return (
    <div className="flex min-h-[calc(100dvh-4rem)] items-center justify-center px-4 py-10">
      <div className="w-full max-w-md">
        <div className={cn(panelClass, 'p-6 sm:p-8')}>
          <div className="mb-6 flex flex-col items-center gap-4 text-center">
            <HomeLogo />
            <div>
              <h1 className="text-2xl">{title}</h1>
              {description && <p className="mt-1 text-sm text-muted-foreground">{description}</p>}
            </div>
          </div>
          {children}
        </div>
      </div>
    </div>
  )
}
