import { ArrowRight, Check, Hand } from 'lucide-react'
import type { ReactNode } from 'react'

import { panelClass } from '../../../../components/shared/panel-class'
import { Link } from '../../../../lib/navigation'
import { cn } from '../../../../lib/utils'
import { homeHeadings, packCardLabels, proofHeading, proofItems, workflowTabs, type WorkflowTab } from '../../content/home'
import { officialPacks } from '../../content/packs'
import { CanvasPreview, RulesPreview, RunPreview } from '../previews/engine-previews'
import { Section } from '../section'
import { SiteLink } from '../site-link'
import { textLinkClass } from './home-hero'
import { HomeTabs } from './home-tabs'

/** FR-560: the proof strip, facts computed from committed content (content/home.ts). No logos, quotes or made-up numbers. */
export function ProofStrip() {
  return (
    <section id="proof" aria-labelledby="proof-heading" className="border-b border-border" data-testid="home-proof">
      <div className="mx-auto max-w-6xl px-4 py-8">
        <h2 id="proof-heading" className="sr-only">
          {proofHeading}
        </h2>
        <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          {proofItems.map((item) => (
            <li key={item.text}>
              <Link
                to={item.href}
                className="flex h-full min-h-12 items-center gap-2 rounded-lg border border-border px-4 py-3 text-sm font-medium transition-colors hover:border-primary/50"
                data-testid="proof-item"
              >
                <Check aria-hidden="true" className="size-4 shrink-0 text-success" />
                {item.text}
              </Link>
            </li>
          ))}
        </ul>
      </div>
    </section>
  )
}

const tabPreview: Record<WorkflowTab['preview'], () => ReactNode> = {
  canvas: () => <CanvasPreview />,
  rules: () => <RulesPreview />,
  run: () => <RunPreview />,
}

/** FR-542 §3 (D-1.0.0-99): Design, Rules and Run as WAI-ARIA tabs (home-tabs.tsx, no Radix), one dark preview per tab. */
export function WorkflowSection() {
  return (
    <Section id="workflow" {...homeHeadings.workflow} testId="home-workflow">
      <HomeTabs
        label={homeHeadings.workflow.title}
        tabs={workflowTabs.map((tab) => ({
          id: tab.id,
          label: tab.label,
          panel: (
            <div className="grid items-center gap-10 pt-6 lg:grid-cols-2">
              <div>
                <h3 className="text-xl font-semibold">{tab.title}</h3>
                <p className="mt-3 text-muted-foreground">{tab.body}</p>
                <ul className="mt-5 flex flex-col gap-2 text-sm">
                  {tab.bullets.map((b) => (
                    <li key={b} className="flex gap-2">
                      <Check aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-success" />
                      {b}
                    </li>
                  ))}
                </ul>
                <p className="mt-6">
                  <SiteLink link={tab.link} className={textLinkClass}>
                    {tab.link.label} <ArrowRight aria-hidden="true" className="size-4" />
                  </SiteLink>
                </p>
              </div>
              {tabPreview[tab.preview]()}
            </div>
          ),
        }))}
      />
    </Section>
  )
}

/** FR-542 §4: a card per official pack: the job as an outcome, its agents as roles, where a person decides, and a link. */
export function PacksSection() {
  return (
    <Section id="packs" {...homeHeadings.packs} testId="home-packs">
      <ul className="grid gap-4 md:grid-cols-2 lg:grid-cols-3">
        {officialPacks.map((pack) => {
          const gate = pack.stages.find((s) => s.gate)
          return (
            <li key={pack.pack} className={cn(panelClass, 'flex flex-col p-6')} data-testid="pack-card">
              <p className="label text-muted-foreground">{pack.name}</p>
              <h3 className="mt-2 text-lg font-semibold">{pack.outcome}</h3>
              <dl className="mt-4 flex flex-1 flex-col gap-3 text-sm">
                <div>
                  <dt className="label text-muted-foreground">{packCardLabels.agents}</dt>
                  <dd className="mt-1">{pack.roles.join(', ')}</dd>
                </div>
                <div>
                  <dt className="label text-muted-foreground">{packCardLabels.decides}</dt>
                  <dd className="mt-1">
                    <span className="flex items-center gap-1.5 font-medium">
                      <Hand aria-hidden="true" className="size-4 shrink-0 text-signal" />
                      {gate ? gate.title : packCardLabels.noGate}
                    </span>
                    <span className="mt-1 block text-muted-foreground">{pack.decision}</span>
                  </dd>
                </div>
              </dl>
              <Link to="/product/packs" hash={pack.anchor} className={cn(textLinkClass, 'mt-5')}>
                {packCardLabels.link(pack.name)} <ArrowRight aria-hidden="true" className="size-4" />
              </Link>
            </li>
          )
        })}
      </ul>
    </Section>
  )
}
