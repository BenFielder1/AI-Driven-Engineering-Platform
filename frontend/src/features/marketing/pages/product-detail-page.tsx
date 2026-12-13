import type { ReactNode } from 'react'

import { Heading } from '../../../components/ui/heading'
import { FeatureSection } from '../components/feature-section'
import { PageIntro } from '../components/page-intro'
import { ProductCta } from '../components/product-cta'
import { StageStrip } from '../components/previews/engine-previews'
import { SetupPromptButton } from '../components/setup-prompt-button'
import { developersCopy } from '../content/home'
import type { FeatureSection as FeatureSectionContent, ProductPageContent } from '../content/product'
import { buildPage } from '../content/product-build'
import { enginePage } from '../content/product-engine'
import { developersPage, marketplacePage } from '../content/product-share'
import { packsPage, packSections } from '../content/product-packs'
import { setupPromptSection } from '../content/setup-prompt'

/** "On this page": a jump link per section. */
export function OnThisPage({ sections }: { sections: readonly Pick<FeatureSectionContent, 'id' | 'title'>[] }) {
  return (
    <nav aria-label="On this page" className="mx-auto max-w-6xl px-4 pb-10">
      <ul className="flex flex-wrap gap-2">
        {sections.map((s) => (
          <li key={s.id}>
            <a
              href={`#${s.id}`}
              className="inline-flex min-h-8 items-center rounded-full border border-border px-3 text-sm text-muted-foreground transition-colors hover:text-foreground"
            >
              {s.title}
            </a>
          </li>
        ))}
      </ul>
    </nav>
  )
}

/**
 * FR-543: a product page: one two-tone `h1`, "On this page", an anchored section per §7.1 coverage feature (each with a
 * docs link and, where there is one, a dark preview), and the Get started call to action.
 */
export function ProductDetailPage({
  content,
  visuals,
  beforeCta,
}: {
  content: ProductPageContent
  visuals?: Readonly<Record<string, ReactNode>>
  /** Shown after the sections, before the call to action (the developers page's Copy setup prompt, FR-563). */
  beforeCta?: ReactNode
}) {
  return (
    <>
      <PageIntro eyebrow={content.eyebrow} title={content.title} second={content.second} lead={content.lead} />
      <OnThisPage sections={content.sections} />
      {content.sections.map((section, i) => (
        <FeatureSection key={section.id} section={section} flip={i % 2 === 1} visual={visuals?.[section.id]} />
      ))}
      {beforeCta}
      <ProductCta />
    </>
  )
}

/** /product/engine (FR-543). */
export function EngineProductPage() {
  return <ProductDetailPage content={enginePage} />
}

/** /product/packs (FR-543): a section per official pack, with its stages and the stage where a person decides. */
export function PacksProductPage() {
  const visuals = Object.fromEntries(
    packSections.map(({ section, pack }) => [section.id, <StageStrip key={section.id} stages={pack.stages} caption={`Preview: the ${pack.name} pipeline, stage by stage.`} />]),
  )
  return <ProductDetailPage content={packsPage} visuals={visuals} />
}

/** /product/marketplace (FR-543). */
export function MarketplaceProductPage() {
  return <ProductDetailPage content={marketplacePage} />
}

/** /product/developers (FR-543), with FR-563's Copy setup prompt for a coding agent. */
export function DevelopersProductPage() {
  return (
    <ProductDetailPage
      content={developersPage}
      beforeCta={
        <section aria-labelledby="setup-prompt-heading" className="border-t border-border" data-testid="setup-prompt">
          <div className="mx-auto flex max-w-6xl flex-col gap-4 px-4 py-14 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <Heading id="setup-prompt-heading" className="text-2xl sm:text-3xl">
                {setupPromptSection.title}
              </Heading>
              <p className="mt-2 max-w-2xl text-muted-foreground">{developersCopy.setupPromptLead}</p>
            </div>
            <SetupPromptButton />
          </div>
        </section>
      }
    />
  )
}

/** /product/build (FR-543). */
export function BuildProductPage() {
  return <ProductDetailPage content={buildPage} />
}
