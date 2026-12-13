'use client'

import { buttonClasses } from '../../../components/ui/button-classes'
import { Heading } from '../../../components/ui/heading'
import { Link } from '../../../lib/navigation'
import { notFoundCopy } from '../content/headings'
import { docsLink } from '../content/site-nav'
import { SiteLink } from '../components/site-link'

/** The marketing 404 (SPEC §7): inside the marketing shell, linking Home and the docs. FR-555: `Heading` and the label style. */
export function MarketingNotFoundPage() {
  return (
    <section className="mx-auto max-w-6xl px-4 py-24">
      <p className="label text-primary">{notFoundCopy.eyebrow}</p>
      <Heading level={1} className="mt-3 text-4xl sm:text-5xl">
        {notFoundCopy.title}
      </Heading>
      <p className="mt-4 max-w-xl text-lg text-muted-foreground">{notFoundCopy.lead}</p>
      <div className="mt-8 flex flex-wrap gap-3">
        <Link to="/" className={buttonClasses('primary')}>
          {notFoundCopy.home}
        </Link>
        <SiteLink link={docsLink} className={buttonClasses('secondary')}>
          {notFoundCopy.docs}
        </SiteLink>
      </div>
    </section>
  )
}
