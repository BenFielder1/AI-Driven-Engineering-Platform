import { describe, expect, it } from 'vitest'

import * as changelog from './changelog'
import * as demoRun from './demo-run'
import * as enginePreviews from './engine-previews'
import * as faq from './faq'
import * as headings from './headings'
import * as heroRun from './hero-run'
import * as home from './home'
import * as howItWorks from './how-it-works'
import * as integrations from './integrations'
import * as lifecycle from './lifecycle'
import * as packs from './packs'
import * as pages from './pages'
import * as previews from './previews'
import * as pricing from './pricing'
import * as product from './product'
import * as productBuild from './product-build'
import * as productEngine from './product-engine'
import * as productPacks from './product-packs'
import * as productShare from './product-share'
import * as security from './security'
import * as setupPrompt from './setup-prompt'
import * as siteNav from './site-nav'

/** Every string reachable from a module's exports (functions skipped). */
function strings(value: unknown, path: string, out: { path: string; text: string }[] = []): { path: string; text: string }[] {
  if (typeof value === 'string') {
    out.push({ path, text: value })
  } else if (Array.isArray(value)) {
    value.forEach((v: unknown, i) => strings(v, `${path}[${String(i)}]`, out))
  } else if (value !== null && typeof value === 'object') {
    for (const [k, v] of Object.entries(value)) {
      strings(v, `${path}.${k}`, out)
    }
  }
  return out
}

const modules = {
  changelog,
  demoRun,
  enginePreviews,
  faq,
  headings,
  heroRun,
  home,
  howItWorks,
  integrations,
  lifecycle,
  packs,
  pages,
  previews,
  pricing,
  product,
  productBuild,
  productEngine,
  productPacks,
  productShare,
  security,
  setupPrompt,
  siteNav,
}
const copy = Object.entries(modules).flatMap(([name, mod]) => strings(mod, name))

describe('FR-222 content truthfulness', () => {
  it('FR222_FR545_no_open_source: no copy says "open source" (SPEC Q3, D-V6-21; FR-545)', () => {
    expect(copy.filter((c) => /open[\s-]?source/i.test(c.text))).toEqual([])
  })

  it('FR222_no_testimonials_or_metrics: no testimonials, customer claims or invented metrics', () => {
    const banned = /testimonial|trusted by|our customers|loved by|\d+\s?%|\d+x faster|\bteams? ship\b/i
    expect(copy.filter((c) => banned.test(c.text))).toEqual([])
  })

  it('FR197_FR218_FR219_old_name_only_in_history: "AIDE" appears only in the FAQ answer about the name and the Changelog note', () => {
    const aide = faq.faqs.findIndex((f) => f.id === 'aide')
    const allowed = new Set([`faq.faqs[${String(aide)}].question`, `faq.faqs[${String(aide)}].answer[0]`, 'headings.changelogNote', 'changelog.AS_AIDE'])
    const withOldName = copy.filter((c) => c.text.includes('AIDE')).map((c) => c.path)

    expect(aide).toBeGreaterThanOrEqual(0)
    expect(withOldName.filter((p) => !allowed.has(p))).toEqual([])
  })

  it('FR212_FR215_works_with_subset: every "Works with" name is listed on Integrations', () => {
    const listed = new Set(integrations.integrationGroups.flatMap((g) => g.items.map((i) => i.name)))
    for (const item of integrations.worksWith) {
      expect(listed.has(item.name), item.name).toBe(true)
    }
  })
})

describe('FR-596 no Ollama on the marketing site', () => {
  it('FR596_no_ollama_copy: no marketing copy (Integrations, FAQ, product pages, changelog, home) names Ollama', () => {
    expect(copy.filter((c) => /ollama/i.test(c.text))).toEqual([])
  })

  it('FR596_no_ollama_mark: no integration or Works with entry uses the Ollama mark', () => {
    const icons = [...integrations.integrationGroups.flatMap((g) => g.items), ...integrations.worksWith].map((i) => i.icon)
    expect(icons.filter((icon) => 'brand' in icon && icon.brand === 'ollama')).toEqual([])
  })
})

describe('FR-545 no repository links or self-hosting copy', () => {
  it('FR545_no_self_host_copy: no marketing copy says "self-host", "self-hosting" or "run it on your own infrastructure"', () => {
    expect(copy.filter((c) => /self[\s-]?host|your own infrastructure/i.test(c.text))).toEqual([])
  })

  it('FR545_no_repository_links: no marketing copy links to the GitHub repository', () => {
    expect(copy.filter((c) => /github\.com\/BenFielder1/i.test(c.text))).toEqual([])
  })

  it('FR545_no_install_targets: Docker and Kubernetes are not presented as install targets', () => {
    expect(copy.filter((c) => /\bdocker\b|kubernetes/i.test(c.text))).toEqual([])
  })

  it('FR545_free_while_in_preview: "Is it free?" says it is free while in preview, with no billing, and links only to /pricing and the docs', () => {
    const free = faq.faqs.find((f) => f.id === 'free')

    expect(free?.question).toBe('Is it free?')
    expect(free?.answer.join(' ')).toBe('Yes. Tevrin is free to use while it’s in preview. There’s no billing.')
    expect(free?.links?.map((l) => l.href)).toEqual(['/pricing', siteNav.docsUrl()])
    // FR-542 §9: Home shows the first five questions, including "Is it free?".
    expect(faq.homeFaqs.map((f) => f.id)).toContain('free')
  })

  it('FR545_Q16_still_have_questions: the FAQ help links go to the docs only', () => {
    expect(faq.faqHelpLinks.map((l) => l.href)).toEqual([siteNav.docsUrl()])
    expect(faq.faqs.some((f) => /self-host/i.test(f.question))).toBe(false)
  })
})

describe('D-1.0.0-98 no Fake provider offer', () => {
  it('D_1_0_0_98_FR562_no_fake_offer: no copy pairs "Fake" with free, no cost or try (the hosted service has no Fake provider, FR-157)', () => {
    const offer = /Fake[^.]*\b(free|no cost|no key|try|trying)\b|\b(free|no cost|no key|try|trying)\b[^.]*\bFake\b/i
    expect(copy.filter((c) => offer.test(c.text))).toEqual([])
  })
})

describe('FR-541 names', () => {
  it('FR541_engine_and_build: page metadata and the changelog’s 1.0.0 entry name Tevrin Engine and Tevrin Build', () => {
    const entry = changelog.changelog.find((e) => e.version === '1.0.0')
    const text = [entry?.title, ...(entry?.highlights ?? [])].join(' ')

    expect(entry?.version).toBe('1.0.0')
    expect(entry?.date).toBe('2026-12-15')
    expect(text).toContain('Tevrin Engine')
    expect(text).toContain('Tevrin Build')
    expect(pages.marketingPages['/product'].description).toMatch(/Tevrin Engine.*Tevrin Build/)
    expect(pages.marketingPages['/product/engine'].name).toBe('Tevrin Engine')
    expect(pages.marketingPages['/product/build'].name).toBe('Tevrin Build')
  })

  it('FR541_no_sdlc: "SDLC" never appears in marketing copy (Tevrin Build "runs the software development lifecycle")', () => {
    expect(copy.filter((c) => /\bSDLC\b/.test(c.text))).toEqual([])
    expect(productBuild.buildPage.lead).toContain('Tevrin Build runs the software development lifecycle')
  })
})

describe('FR-547 FAQ and Integrations content', () => {
  it('FR547_faq_questions: the FAQ adds the 1.0.0 questions', () => {
    const questions = faq.faqs.map((f) => f.question)
    for (const q of [
      'What’s the difference between Tevrin Engine and Tevrin Build?',
      'Can my own app run a workflow?',
      'Can I keep a workflow private?',
      'Do I need a repository?',
      'Which LLM providers work?',
      'Who pays for an app’s LLM calls?',
    ]) {
      expect(questions).toContain(q)
    }
  })

  it('FR547_integrations: market data (Polymarket, Alpaca) and the consumer API are listed', () => {
    const names = integrations.integrationGroups.flatMap((g) => g.items.map((i) => i.name))
    expect(names).toEqual(expect.arrayContaining(['Polymarket', 'Alpaca', 'Consumer API']))
  })

  it('FR547_FR548_pack_docs: each official pack links to its docs/packs guide (FR-548 names)', () => {
    expect(packs.officialPacks.map((p) => p.docsHref)).toEqual(
      ['job-applications', 'impulse-coaching', 'content-studio', 'forecasting-desk', 'market-research-desk'].map((slug) => siteNav.docsUrl(`packs/${slug}/`)),
    )
  })
})

/** SPEC §7.1's coverage table: each row's page and anchor. Rows without an anchor are whole pages. */
const COVERAGE: readonly (readonly [page: string, anchors: readonly string[]])[] = [
  ['/product/engine', ['projects', 'builder', 'tools', 'rules', 'runs', 'gates', 'triggers']],
  ['/product/packs', ['impulse-coaching', 'job-applications', 'content-studio', 'forecasting-desk', 'market-research-desk']],
  ['/product/build', ['lifecycle', 'integrations']],
  ['/product', ['platform']],
]

describe('FR-543 §7.1 coverage', () => {
  const sectionsByPage: Record<string, readonly product.FeatureSection[]> = {
    '/product/engine': productEngine.enginePage.sections,
    '/product/packs': productPacks.packsPage.sections,
    '/product/marketplace': productShare.marketplacePage.sections,
    '/product/developers': productShare.developersPage.sections,
    '/product/build': productBuild.buildPage.sections,
    '/product': [product.platformSection],
  }

  it.each(COVERAGE.map(([page, anchors]) => [page, anchors]))('FR543_coverage_anchors: %s has the anchored sections %j', (page, anchors) => {
    const ids = (sectionsByPage[page] ?? []).map((s) => s.id)
    for (const anchor of anchors) {
      expect(ids, `${page}#${anchor}`).toContain(anchor)
    }
  })

  it('FR543_docs_link_per_section: every product section links to a page on the docs site, in a new tab', () => {
    for (const [page, sections] of Object.entries(sectionsByPage)) {
      expect(sections.length, page).toBeGreaterThan(0)
      for (const section of sections) {
        expect(section.docs.href, `${page}#${section.id}`).toMatch(new RegExp(`^${siteNav.docsUrl()}`))
        expect(section.docs.external, `${page}#${section.id}`).toBe(true)
      }
    }
  })

  it('FR543_developers_and_marketplace_features: the coverage features are named on their pages', () => {
    const text = (sections: readonly product.FeatureSection[]) =>
      sections.map((s) => [s.title, ...s.body, ...s.bullets].join(' ')).join(' ').toLowerCase()
    const marketplace = text(productShare.marketplacePage.sections)
    for (const word of ['version', 'public', 'private', 'invite', 'withdraw', 'block']) {
      expect(marketplace, word).toContain(word)
    }
    const developers = text(productShare.developersPage.sections)
    for (const word of ['developer app', 'client credentials', 'registration', 'scope', 'consumer api', 'idempotency', 'subject', 'webhook', 'llm binding', 'secret']) {
      expect(developers, word).toContain(word)
    }
  })
})

describe('FR-560 proof strip', () => {
  const texts = home.proofItems.map((p) => p.text)

  it('FR560_packs: "5 official packs" is the packs content’s count', () => {
    expect(packs.officialPacks).toHaveLength(5)
    expect(texts).toContain(`${String(packs.officialPacks.length)} official packs`)
  })

  it('FR560_FR576_releases: the release count and the first release’s month come from changelog.ts (an undated version in preview is not a release)', () => {
    const dated = changelog.changelog.filter((e) => e.date !== null)
    const first = dated.map((e) => e.date ?? '').sort()[0] ?? ''
    const month = new Date(`${first}T00:00:00Z`).toLocaleDateString('en-GB', { month: 'long', year: 'numeric', timeZone: 'UTC' })

    // FR-576: while 1.1.0 is being built its entry is undated and not counted; the release PR dates it.
    expect(changelog.changelog.filter((e) => e.date === null).map((e) => e.version)).toEqual(['1.1.0'])
    expect(texts).toContain(`${String(dated.length)} releases since ${month}`)
  })

  it('FR560_providers: the LLM provider count is the integrations content’s LLM providers without the Fake provider', () => {
    // The Fake provider is listed on Integrations as a test and development provider; the hosted service turns it off
    // (FR-157, D-1.0.0-98), so it isn't a provider a visitor can use and isn't counted.
    const group = integrations.integrationGroups.find((g) => g.id === 'llm-providers')
    const usable = (group?.items ?? []).filter((i) => i.name !== 'Fake provider')

    // FR-598: the six hosted providers.
    expect(usable.map((i) => i.name)).toEqual(['Anthropic', 'OpenAI', 'Google Gemini', 'xAI Grok', 'Mistral', 'OpenRouter'])
    expect(texts).toContain('6 LLM providers')
  })

  it('FR560_fixed_facts: the sample run and free-in-preview facts link to /demo and /pricing, and nothing else is claimed', () => {
    expect(home.proofItems.map((p) => [p.text, p.href])).toEqual([
      [texts[0], '/product/packs'],
      [texts[1], '/changelog'],
      [texts[2], '/integrations'],
      ['A sample run you can play without an account', '/demo'],
      ['Free while in preview', '/pricing'],
    ])
  })
})

describe('FR-542 home content', () => {
  it('FR542_works_with_listed: every Works with name is on Integrations, and the Fake provider is not among them', () => {
    const listed = new Set(integrations.integrationGroups.flatMap((g) => g.items.map((i) => i.name)))
    const names = home.worksWithGroups.flatMap((g) => g.names)
    expect(names.filter((n) => !listed.has(n))).toEqual([])
    expect(names).not.toContain('Fake provider')
    expect(names).toEqual(expect.arrayContaining(['Polymarket', 'Alpaca']))
  })

  it('FR542_FR559_hero_stages: the hero run’s stages are the careers job-application pack’s, as on the packs page', () => {
    const careers = packs.officialPacks.find((p) => p.pack === 'careers')
    expect(heroRun.jobApplicationStages.map((s) => s.title)).toEqual(careers?.stages.map((s) => s.title))
    expect(heroRun.jobApplicationStages[heroRun.GATE_STEP - 1]?.title).toBe('Review and send it yourself')
  })
})
