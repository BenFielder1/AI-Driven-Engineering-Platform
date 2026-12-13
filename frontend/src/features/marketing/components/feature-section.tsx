import { Check } from 'lucide-react'
import type { ReactNode } from 'react'

import { Heading } from '../../../components/ui/heading'
import { cn } from '../../../lib/utils'
import type { FeatureSection as FeatureSectionContent } from '../content/product'
import { ProductPreview } from './previews/product-preview'
import { SiteLink } from './site-link'

export const textLinkClass = 'inline-flex min-h-6 items-center font-medium text-primary underline-offset-4 hover:underline'

/**
 * FR-543: one anchored feature section on a product page: an eyebrow (FR-555 label), a two-tone `h2`, the body, the
 * bullets, the docs link (opens in a new tab) and, where there is one, the dark product preview. `flip` alternates
 * the preview's side on wide screens; `visual` replaces the keyed preview (the packs page's stage strips).
 */
export function FeatureSection({ section, flip = false, visual }: { section: FeatureSectionContent; flip?: boolean; visual?: ReactNode }) {
  const headingId = `${section.id}-heading`
  const drawing = visual ?? (section.preview ? <ProductPreview preview={section.preview} /> : null)
  return (
    <section id={section.id} aria-labelledby={headingId} className="scroll-mt-20 border-t border-border" data-testid="feature-section">
      <div className={cn('mx-auto grid max-w-6xl items-center gap-10 px-4 py-14 sm:py-20', drawing && 'lg:grid-cols-2')}>
        <div className={cn(flip && 'lg:order-2')}>
          {section.eyebrow && <p className="label text-primary">{section.eyebrow}</p>}
          <Heading id={headingId} second={section.second} className="mt-2 text-2xl sm:text-3xl">
            {section.title}
          </Heading>
          {section.body.map((p) => (
            <p key={p} className="mt-3 max-w-2xl text-muted-foreground">
              {p}
            </p>
          ))}
          <ul className="mt-5 flex flex-col gap-2 text-sm">
            {section.bullets.map((b) => (
              <li key={b} className="flex gap-2">
                <Check aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-success" />
                {b}
              </li>
            ))}
          </ul>
          <p className="mt-6 text-sm">
            <SiteLink link={section.docs} className={textLinkClass} />
          </p>
        </div>
        {drawing}
      </div>
    </section>
  )
}
