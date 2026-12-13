import { ArrowRight, GitCompare, Lock, ScrollText, ShieldCheck, Undo2, Wrench, type LucideIcon } from 'lucide-react'
import { Fragment } from 'react'

import { panelClass } from '../../../../components/shared/panel-class'
import { Heading } from '../../../../components/ui/heading'
import { Link } from '../../../../lib/navigation'
import { cn } from '../../../../lib/utils'
import { changelog } from '../../content/changelog'
import { homeFaqs } from '../../content/faq'
import {
  buildIntegrations,
  controlCards,
  developerRequests,
  developersCopy,
  FREE_WHILE_IN_PREVIEW,
  homeHeadings,
  homeLinks,
  type ControlCard,
} from '../../content/home'
import { phaseGates } from '../../content/how-it-works'
import { lifecyclePhases } from '../../content/lifecycle'
import { ChangelogEntryCard } from '../changelog-entry'
import { CommandBlock } from '../command-block'
import { FaqAccordion } from '../faq-accordion'
import { Section } from '../section'
import { SetupPromptButton } from '../setup-prompt-button'
import { HeroButtons, textLinkClass } from './home-hero'

const controlIcons: Record<ControlCard['icon'], LucideIcon> = {
  gate: ShieldCheck,
  versions: GitCompare,
  undo: Undo2,
  audit: ScrollText,
  isolation: Lock,
  tools: Wrench,
}

/** FR-542 §5: governed by design: gates and modes, versions, rollback, audit, isolation and tool approvals. */
export function ControlSection() {
  return (
    <Section id="control" {...homeHeadings.control} testId="home-control">
      <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        {controlCards.map((card) => {
          const Icon = controlIcons[card.icon]
          return (
            <li key={card.title} className={cn(panelClass, 'p-6')}>
              <Icon aria-hidden="true" className="size-6 text-primary" />
              <h3 className="mt-4 text-lg font-semibold">{card.title}</h3>
              <p className="mt-2 text-sm text-muted-foreground">{card.body}</p>
            </li>
          )
        })}
      </ul>
      <p className="mt-6 flex flex-wrap gap-x-6 gap-y-2">
        <Link to="/product/engine" hash="gates" className={textLinkClass}>
          {homeLinks.gates} <ArrowRight aria-hidden="true" className="size-4" />
        </Link>
        <Link to="/security" className={textLinkClass}>
          {homeLinks.security} <ArrowRight aria-hidden="true" className="size-4" />
        </Link>
      </p>
    </Section>
  )
}

/** FR-542 §6, FR-563: the marketplace and developer apps, a token request and a run start side by side, Copy setup prompt. */
export function DevelopersSection() {
  const blocks = [developersCopy.marketplace, developersCopy.apps]
  return (
    <Section id="developers" {...homeHeadings.developers} testId="home-developers">
      <div className="grid gap-4 md:grid-cols-2">
        {blocks.map((block) => (
          <div key={block.title} className={cn(panelClass, 'flex flex-col p-6')}>
            <h3 className="text-lg font-semibold">{block.title}</h3>
            <p className="mt-2 flex-1 text-sm text-muted-foreground">{block.body}</p>
            <Link to={block.href} className={cn(textLinkClass, 'mt-4')}>
              {block.href === '/product/marketplace' ? homeLinks.marketplace : homeLinks.developers} <ArrowRight aria-hidden="true" className="size-4" />
            </Link>
          </div>
        ))}
      </div>
      <div className="mt-6 grid gap-4 lg:grid-cols-2">
        <CommandBlock title={developerRequests.token.title} commands={developerRequests.token.commands} />
        <CommandBlock title={developerRequests.run.title} commands={developerRequests.run.commands} />
      </div>
      <div className="mt-6 flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
        <p className="max-w-xl text-sm text-muted-foreground">{developersCopy.setupPromptLead}</p>
        <SetupPromptButton />
      </div>
    </Section>
  )
}

/** FR-542 §7: Tevrin Build's six phases as a strip with the gates as gaps, its integrations, and a link to /product/build. */
export function BuildSection() {
  return (
    <Section id="build" {...homeHeadings.build} testId="home-build">
      <ol className="flex flex-wrap items-center gap-y-3" data-testid="build-phases">
        {lifecyclePhases.map((phase, i) => (
          <Fragment key={phase}>
            <li className="rounded-lg border border-border bg-card px-3 py-2 text-sm font-medium">{phase}</li>
            {i < phaseGates.length && (
              <li className="flex items-center px-1" data-testid="build-gate">
                <span aria-hidden="true" className="h-px w-2 bg-border" />
                <span aria-hidden="true" className="mx-1 size-2 rotate-45 border border-signal" />
                <span aria-hidden="true" className="h-px w-2 bg-border" />
                <span className="sr-only">Gate: {phaseGates[i]}</span>
              </li>
            )}
          </Fragment>
        ))}
      </ol>
      <dl className="mt-8 grid gap-4 text-sm sm:grid-cols-3">
        {buildIntegrations.map((group) => (
          <div key={group.label}>
            <dt className="label text-muted-foreground">{group.label}</dt>
            <dd className="mt-1">{group.names.join(', ')}</dd>
          </div>
        ))}
      </dl>
      <p className="mt-6">
        <Link to="/product/build" className={textLinkClass}>
          {homeLinks.build} <ArrowRight aria-hidden="true" className="size-4" />
        </Link>
      </p>
    </Section>
  )
}

/** FR-542 §8: the three newest changelog entries. */
export function LatestChanges() {
  return (
    <Section id="changes" {...homeHeadings.changes} testId="home-changes">
      <div className="grid gap-4 lg:grid-cols-3">
        {changelog.slice(0, 3).map((entry) => (
          <ChangelogEntryCard key={entry.version} entry={entry} headingLevel="h3" compact />
        ))}
      </div>
      <Link to="/changelog" className={cn(textLinkClass, 'mt-6')}>
        {homeLinks.changelog} <ArrowRight aria-hidden="true" className="size-4" />
      </Link>
    </Section>
  )
}

/** FR-542 §9: the first five FAQ questions (with "Is it free?"), then Build your first workflow and the hero buttons. */
export function ClosingSection() {
  return (
    <section id="closing" aria-labelledby="closing-faq" className="mx-auto max-w-6xl scroll-mt-20 px-4 py-14 sm:py-20" data-testid="home-closing">
      <div className="mx-auto max-w-3xl">
        <p className="label text-primary">{homeHeadings.faq.eyebrow}</p>
        <Heading id="closing-faq" className="mt-2 text-2xl sm:text-3xl">
          {homeHeadings.faq.title}
        </Heading>
        <div className="mt-8">
          <FaqAccordion items={homeFaqs} headingLevel="h3" />
        </div>
        <Link to="/faq" className={cn(textLinkClass, 'mt-6')}>
          {homeLinks.faq} <ArrowRight aria-hidden="true" className="size-4" />
        </Link>
      </div>
      <div className={cn(panelClass, 'mt-16 px-6 py-12 text-center sm:px-12')} data-testid="home-cta">
        <Heading className="text-2xl sm:text-3xl">{homeHeadings.closing.title}</Heading>
        <p className="mt-3 text-muted-foreground">{FREE_WHILE_IN_PREVIEW}.</p>
        <div className="mt-8 flex justify-center">
          <HeroButtons />
        </div>
      </div>
    </section>
  )
}
