import { Check, Minus } from 'lucide-react'

import { panelClass } from '../../../components/shared/panel-class'
import { StatusBadge } from '../../../components/shared/status-badge'
import { cn } from '../../../lib/utils'
import { AnimatedLifecycleDiagram } from '../components/animated-lifecycle-diagram'
import { textLinkClass } from '../components/feature-section'
import { PageIntro } from '../components/page-intro'
import { ProductCta } from '../components/product-cta'
import { Section } from '../components/section'
import { SiteLink } from '../components/site-link'
import { howItWorksHeadings, pageTitles } from '../content/headings'
import {
  approvalModes,
  approvalModesNote,
  engineSteps,
  phaseDetails,
  reviewRules,
  rollbackCopy,
  versionsCopy,
  type PhaseDetail,
} from '../content/how-it-works'
import { marketingPages } from '../content/pages'

const page = marketingPages['/how-it-works']

function PhaseCard({ phase, index }: { phase: PhaseDetail; index: number }) {
  const rows: [string, string][] = [
    ['Input', phase.input],
    ['Agent', phase.agent],
    ['Artifact', phase.artifact],
    ['Gate', phase.gate],
  ]
  return (
    <li id={phase.id} className={cn(panelClass, 'scroll-mt-20 p-6')} data-testid="phase-card">
      <h3 className="flex flex-wrap items-center gap-3 text-lg font-semibold">
        <span className="font-mono text-sm text-primary">{phase.optional ? '0' : String(index)}</span>
        {phase.name}
        {phase.optional && <StatusBadge tone="neutral">Optional</StatusBadge>}
      </h3>
      <dl className="mt-4 grid gap-3 text-sm sm:grid-cols-[7rem_1fr]">
        {rows.map(([term, value]) => (
          <div key={term} className="contents">
            <dt className="label pt-0.5 text-muted-foreground">{term}</dt>
            <dd className="text-foreground">{value}</dd>
          </div>
        ))}
      </dl>
    </li>
  )
}

function ModesTable() {
  const yes = (
    <>
      <Check aria-hidden="true" className="mx-auto size-4 text-success" />
      <span className="sr-only">Gate</span>
    </>
  )
  const no = (
    <>
      <Minus aria-hidden="true" className="mx-auto size-4 text-muted-foreground" />
      <span className="sr-only">No gate</span>
    </>
  )
  return (
    // §8: at 375 px the table scrolls inside this focusable, labelled region. `relative` keeps the sr-only cell text
    // (absolutely positioned) inside the scroller; without it, it widened the page.
    <div
      className={cn(panelClass, 'relative overflow-x-auto')}
      tabIndex={0}
      role="region"
      aria-label={howItWorksHeadings.modesCaption}
      data-testid="modes-table-scroller"
    >
      <table className="w-full min-w-[32rem] text-left text-sm">
        <caption className="sr-only">{howItWorksHeadings.modesCaption}</caption>
        <thead className="border-b border-border text-muted-foreground">
          <tr>
            <th scope="col" className="px-4 py-3 font-medium">Mode</th>
            <th scope="col" className="px-4 py-3 text-center font-medium">Spec approval</th>
            <th scope="col" className="px-4 py-3 text-center font-medium">Plan approval</th>
            <th scope="col" className="px-4 py-3 text-center font-medium">Pre-release</th>
          </tr>
        </thead>
        <tbody>
          {approvalModes.map((mode) => (
            <tr key={mode.id} className="border-b border-border last:border-b-0">
              <th scope="row" className="px-4 py-3 align-top font-medium">
                {mode.name}
                <p className="mt-1 font-normal text-muted-foreground">{mode.summary}</p>
              </th>
              <td className="px-4 py-3 text-center">{mode.spec ? yes : no}</td>
              <td className="px-4 py-3 text-center">{mode.plan ? yes : no}</td>
              <td className="px-4 py-3 text-center">{yes}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function Paragraphs({ items }: { items: readonly string[] }) {
  return (
    <div className="flex max-w-3xl flex-col gap-3 text-muted-foreground">
      {items.map((p) => (
        <p key={p}>{p}</p>
      ))}
    </div>
  )
}

/** FR-544 `#engine`: the six Tevrin Engine steps, each with its docs guide. */
function EngineSteps() {
  return (
    <ol className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
      {engineSteps.map((step, i) => (
        <li key={step.id} id={step.id} className={cn(panelClass, 'flex scroll-mt-20 flex-col p-6')} data-testid="engine-step">
          <h3 className="flex items-center gap-3 text-lg font-semibold">
            <span className="font-mono text-sm text-primary">{String(i + 1)}</span>
            {step.title}
          </h3>
          <p className="mt-2 flex-1 text-sm text-muted-foreground">{step.body}</p>
          <p className="mt-4 text-sm">
            <SiteLink link={step.link} className={textLinkClass} />
          </p>
        </li>
      ))}
    </ol>
  )
}

/**
 * /how-it-works (FR-544, FR-214): two walk-throughs with anchors. `#engine`: create an engine project, build the pack,
 * add rules, run it and decide gates, publish it and call it from an app. `#build`: idea to release, as before: phases
 * (input, agent, artifact, gate), approval modes, review cycles, versions and rollback.
 */
export function HowItWorksPage() {
  return (
    <>
      <PageIntro eyebrow={page.name} title={pageTitles.howItWorks.title} second={pageTitles.howItWorks.second} lead={page.description} />
      <Section id="engine" {...howItWorksHeadings.engine} className="pt-4 sm:pt-6">
        <EngineSteps />
      </Section>
      <Section id="build" {...howItWorksHeadings.build}>
        <AnimatedLifecycleDiagram />
      </Section>
      <Section id="phases" {...howItWorksHeadings.phases}>
        <ol className="flex flex-col gap-4">
          {phaseDetails.map((phase, i) => (
            <PhaseCard key={phase.id} phase={phase} index={phase.optional ? 0 : i} />
          ))}
        </ol>
      </Section>
      <Section id="approval-modes" {...howItWorksHeadings.approvalModes} lead={approvalModesNote}>
        <ModesTable />
      </Section>
      <Section id="review-cycles" {...howItWorksHeadings.reviewCycles}>
        <ol className="flex max-w-3xl list-decimal flex-col gap-2 pl-5 text-muted-foreground marker:text-primary">
          {reviewRules.map((r) => (
            <li key={r}>{r}</li>
          ))}
        </ol>
      </Section>
      <Section id="versions" {...howItWorksHeadings.versions}>
        <Paragraphs items={versionsCopy} />
      </Section>
      <Section id="rollback" {...howItWorksHeadings.rollback}>
        <Paragraphs items={rollbackCopy} />
      </Section>
      <ProductCta />
    </>
  )
}
