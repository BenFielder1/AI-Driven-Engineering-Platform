import { panelClass } from '../../../components/shared/panel-class'
import { buttonClasses } from '../../../components/ui/button-classes'
import { Heading } from '../../../components/ui/heading'
import { Link } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { productCta } from '../content/product'
import { docsLink } from '../content/site-nav'
import { SiteLink } from './site-link'

/** FR-543: the closing call to action on the product pages and /pricing: Get started (→ /register) and the docs. */
export function ProductCta() {
  return (
    <section aria-labelledby="product-cta" className="mx-auto max-w-6xl px-4 pt-6 pb-20" data-testid="product-cta">
      <div className={cn(panelClass, 'px-6 py-12 text-center sm:px-12')}>
        <Heading id="product-cta" second={productCta.second} className="text-2xl sm:text-3xl">
          {productCta.title}
        </Heading>
        <div className="mt-8 flex flex-wrap justify-center gap-3">
          <Link to="/register" className={buttonClasses('primary', 'px-5')}>
            {productCta.getStarted}
          </Link>
          <SiteLink link={{ ...docsLink, label: productCta.docs }} className={buttonClasses('secondary', 'px-5')} />
        </div>
      </div>
    </section>
  )
}
