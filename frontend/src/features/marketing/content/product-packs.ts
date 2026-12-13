import { officialPacks, type OfficialPack } from './packs'
import type { FeatureSection, ProductPageContent } from './product'

/**
 * FR-543, §7.1 coverage (Packs → `/product/packs#<pack>`): a section per official pack (packs.ts), each with its job as
 * an outcome, its agents as roles, where a person decides, and its docs guide (FR-548 URLs).
 */
export const packSections: readonly { pack: OfficialPack; section: FeatureSection }[] = officialPacks.map((pack) => ({
  pack,
  section: {
    id: pack.anchor,
    eyebrow: pack.name,
    title: pack.outcome,
    body: pack.body,
    bullets: [`Agents: ${pack.roles.join(', ')}`, `Where you decide: ${pack.decision}`],
    docs: { label: `${pack.name} guide`, href: pack.docsHref, external: true },
  },
}))

export const packsPage: ProductPageContent = {
  path: '/product/packs',
  eyebrow: 'Official packs',
  title: 'Five ready-made workflows.',
  second: 'Each one stops where a person decides.',
  lead: 'Create an engine project from an official pack and run it at once, or call it from your own app through the consumer API.',
  sections: packSections.map((p) => p.section),
}
