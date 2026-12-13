import { buttonClasses } from '../../../../components/ui/button-classes'
import { Heading } from '../../../../components/ui/heading'
import { Link } from '../../../../lib/navigation'
import { hero, worksWithCopy, worksWithGroups } from '../../content/home'
import { TAGLINE } from '../../content/pages'
import { docsUrl } from '../../content/site-nav'
import { SiteLink } from '../site-link'
import { HeroRun } from './hero-run'

export const textLinkClass = 'inline-flex min-h-6 items-center gap-1 text-sm font-medium text-primary underline-offset-4 hover:underline'

/** FR-542: Get started (primary, → /register) and Run a sample (secondary, → /demo), in the hero and the closing CTA. */
export function HeroButtons() {
  return (
    <div className="flex flex-wrap gap-3">
      <Link to="/register" className={buttonClasses('primary', 'px-5')}>
        {hero.getStarted}
      </Link>
      <Link to="/demo" className={buttonClasses('secondary', 'px-5')}>
        {hero.runSample}
      </Link>
    </div>
  )
}

/** FR-542 §1: "Works with" (not customers), as text marks grouped by kind, from the integrations content. */
function WorksWithStrip() {
  return (
    <div className="border-t border-border bg-muted/40" data-testid="works-with">
      <div className="mx-auto flex max-w-6xl flex-col gap-4 px-4 py-6 lg:flex-row lg:items-baseline lg:gap-8">
        <h2 className="label shrink-0 text-muted-foreground">{worksWithCopy.title}</h2>
        <dl className="flex flex-wrap gap-x-8 gap-y-3 text-sm">
          {worksWithGroups.map((group) => (
            <div key={group.label} className="flex flex-wrap items-baseline gap-x-2">
              <dt className="label text-muted-foreground">{group.label}</dt>
              {group.names.map((name) => (
                <dd key={name} className="font-medium">
                  {name}
                </dd>
              ))}
            </div>
          ))}
        </dl>
        <SiteLink link={{ label: worksWithCopy.all, href: '/integrations' }} className={textLinkClass} />
      </div>
    </div>
  )
}

/**
 * FR-542 §1, §7.1: the two-tone h1 (server-rendered text, the LCP element), the subhead ending "Free while in preview.",
 * Get started, Run a sample and a docs link, the FR-559 sample run (CSS only, it starts after the h1 paints), and the
 * Works with strip under it.
 */
export function HomeHero() {
  return (
    <section id="hero" aria-labelledby="hero-heading" className="relative isolate overflow-hidden" data-testid="home-hero">
      <div className="mx-auto grid max-w-6xl items-center gap-12 px-4 pt-14 pb-14 sm:pt-20 lg:grid-cols-[1.05fr_1fr]">
        <div>
          <Heading level={1} id="hero-heading" second={hero.second} className="max-w-3xl text-4xl sm:text-5xl lg:text-6xl">
            {TAGLINE}
          </Heading>
          <p className="mt-6 max-w-2xl text-lg text-muted-foreground">{hero.subhead}</p>
          <div className="mt-8 flex flex-wrap items-center gap-x-6 gap-y-4">
            <HeroButtons />
            <SiteLink link={{ label: hero.docs, href: docsUrl(), external: true }} className={textLinkClass} />
          </div>
        </div>
        <HeroRun />
      </div>
      <WorksWithStrip />
    </section>
  )
}
