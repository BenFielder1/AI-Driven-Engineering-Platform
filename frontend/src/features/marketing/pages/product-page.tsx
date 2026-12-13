import { ArrowRight } from 'lucide-react'

import { panelClass } from '../../../components/shared/panel-class'
import { Link } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { FeatureSection } from '../components/feature-section'
import { PageIntro } from '../components/page-intro'
import { ProductCta } from '../components/product-cta'
import { Section } from '../components/section'
import { platformSection, productAreas, productOverview, type ProductArea } from '../content/product'

function AreaCard({ area }: { area: ProductArea }) {
  return (
    <li className={cn(panelClass, 'relative flex flex-col p-6 transition-colors hover:border-primary/50')} data-testid="product-area">
      <h3 className="text-lg font-semibold">
        <Link to={area.href} className="after:absolute after:inset-0 after:rounded-xl">
          {area.title}
        </Link>
      </h3>
      <p className="mt-2 text-sm text-muted-foreground">{area.body}</p>
      <ul className="mt-4 flex flex-wrap gap-1.5">
        {area.highlights.map((h) => (
          <li key={h} className="rounded-full border border-border px-2.5 py-0.5 text-xs text-muted-foreground">
            {h}
          </li>
        ))}
      </ul>
      <span aria-hidden="true" className="mt-auto inline-flex items-center gap-1 pt-5 text-sm font-medium text-primary">
        <ArrowRight className="size-4" />
      </span>
    </li>
  )
}

/**
 * /product (FR-543): an overview of the two parts, Tevrin Engine first (D-1.0.0-79), with a card per area linking to its
 * page, then the platform features both parts share (§7.1 coverage → `/product#platform`) and the Get started CTA.
 */
export function ProductPage() {
  const engine = productAreas.filter((a) => a.part === 'Tevrin Engine')
  const build = productAreas.filter((a) => a.part === 'Tevrin Build')
  return (
    <>
      <PageIntro eyebrow={productOverview.eyebrow} title={productOverview.title} second={productOverview.second} lead={productOverview.lead} />
      <Section id="engine" title={productOverview.engineTitle} lead={productOverview.engineLead} className="pt-4 sm:pt-6">
        <ul className="grid gap-4 sm:grid-cols-2">
          {engine.map((area) => (
            <AreaCard key={area.href} area={area} />
          ))}
        </ul>
      </Section>
      <Section id="build" title={productOverview.buildTitle} lead={productOverview.buildLead} className="pt-4 sm:pt-6">
        <ul className="grid gap-4 sm:grid-cols-2">
          {build.map((area) => (
            <AreaCard key={area.href} area={area} />
          ))}
        </ul>
      </Section>
      <FeatureSection section={platformSection} />
      <ProductCta />
    </>
  )
}
