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
 * /login and /register (FR-223, FR-538): a centred card on a subtle brand glow (decorative, behind the card): the logo
 * (→ `/`), the page title (h1) and the content (the redirect status, a sign-in error, or a Git-host link to confirm).
 */
export function AuthCard({ title, description, children }: { title: string; description?: ReactNode; children: ReactNode }) {
  useDocumentTitle(title)
  return (
    <div className="relative isolate flex min-h-[calc(100dvh-4rem)] items-center justify-center overflow-hidden px-4 py-10">
      <div
        aria-hidden="true"
        data-testid="auth-glow"
        className="bg-brand-gradient pointer-events-none absolute top-1/2 left-1/2 -z-10 size-[32rem] -translate-x-1/2 -translate-y-1/2 rounded-full opacity-15 blur-3xl"
      />
      <div className="relative w-full max-w-md">
        <div className={cn(panelClass, 'p-6 shadow-lg sm:p-8')}>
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
