import { Check } from 'lucide-react'

import { panelClass } from '../../../components/shared/panel-class'
import { Heading } from '../../../components/ui/heading'
import { cn } from '../../../lib/utils'
import { textLinkClass } from '../components/feature-section'
import { PageIntro } from '../components/page-intro'
import { ProductCta } from '../components/product-cta'
import { Section } from '../components/section'
import { SiteLink } from '../components/site-link'
import { pageTitles } from '../content/headings'
import { afterPreview, included, limitGroups, limitsHeading, pricingIntro, youBring } from '../content/pricing'

/**
 * /pricing (FR-562, D-1.0.0-95): "Free while in preview", what's included, what you bring, the limits that exist today
 * (§4.113 and §4.103, with their real values) and what happens after preview (Q17). No billing, prices or plans.
 */
export function PricingPage() {
  return (
    <>
      <PageIntro eyebrow={pricingIntro.eyebrow} title={pageTitles.pricing.title} lead={pricingIntro.lead} />
      <Section id="included" title={included.title} lead={included.lead} className="pt-4 sm:pt-6">
        <ul className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
          {included.links.map((link) => (
            <li key={link.href}>
              <SiteLink link={link} className={textLinkClass} />
            </li>
          ))}
        </ul>
      </Section>
      <Section id="you-bring" title={youBring.title}>
        <ul className="flex max-w-2xl flex-col gap-2">
          {youBring.items.map((item) => (
            <li key={item} className="flex gap-2">
              <Check aria-hidden="true" className="mt-1 size-4 shrink-0 text-success" />
              {item}
            </li>
          ))}
          <li className="flex gap-2">
            <Check aria-hidden="true" className="mt-1 size-4 shrink-0 text-success" />
            <span>
              {youBring.demo.before}
              <SiteLink link={youBring.demo.link} className={textLinkClass} />
              {youBring.demo.after}
            </span>
          </li>
        </ul>
      </Section>
      <Section id="limits" title={limitsHeading.title} lead={limitsHeading.lead}>
        <div className="grid gap-4 lg:grid-cols-3">
          {limitGroups.map((group) => (
            <section key={group.id} id={group.id} aria-labelledby={`${group.id}-heading`} className={cn(panelClass, 'p-6')} data-testid="limit-group">
              <Heading level={3} id={`${group.id}-heading`} className="text-base">
                {group.title}
              </Heading>
              <p className="mt-1 text-sm text-muted-foreground">{group.lead}</p>
              <ul className="mt-4 flex flex-col gap-1.5 text-sm">
                {group.limits.map((limit) => (
                  <li key={limit.id} data-limit={limit.id}>
                    {limit.text}
                  </li>
                ))}
              </ul>
            </section>
          ))}
        </div>
      </Section>
      <Section id="after-preview" title={afterPreview.title} lead={afterPreview.body} />
      <ProductCta />
    </>
  )
}
