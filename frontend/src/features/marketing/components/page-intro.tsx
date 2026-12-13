import type { ReactNode } from 'react'

import { Heading } from '../../../components/ui/heading'

/**
 * The top of a marketing page: an eyebrow (FR-555 label style), the page's only `h1` (FR-210) as a two-tone `Heading`
 * (FR-555: `second` is the muted line) and a lead paragraph. `children` after the lead (e.g. buttons) is optional.
 */
export function PageIntro({
  eyebrow,
  title,
  second,
  lead,
  children,
}: {
  eyebrow?: string
  title: string
  second?: string
  lead?: ReactNode
  children?: ReactNode
}) {
  return (
    <section className="mx-auto max-w-6xl px-4 pt-16 pb-12 sm:pt-24">
      {eyebrow && <p className="label text-primary">{eyebrow}</p>}
      <Heading level={1} second={second} className="mt-3 max-w-3xl text-4xl sm:text-5xl">
        {title}
      </Heading>
      {lead && <p className="mt-4 max-w-2xl text-lg text-muted-foreground">{lead}</p>}
      {children && <div className="mt-8">{children}</div>}
    </section>
  )
}
