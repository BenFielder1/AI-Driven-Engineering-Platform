import { readFileSync } from 'node:fs'
import path from 'node:path'

import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'

import { DOCS_URL } from '../../../lib/site'
import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { faqs } from '../content/faq'
import { limitGroups, type PricingLimit } from '../content/pricing'

/** Vitest runs from frontend/ (package.json), so the repo root is its parent. */
const backend = path.resolve(process.cwd(), '..', 'backend', 'src')

function source(file: string): string {
  return readFileSync(path.join(backend, file), 'utf8')
}

/** Evaluates a C# integer constant expression such as `256 * 1024` or `1_000`. */
function csInt(expression: string): number {
  return expression
    .split('*')
    .map((part) => Number(part.trim().replaceAll('_', '')))
    .reduce((a, b) => a * b, 1)
}

/** The value of `name`'s initialiser in `file` (`const int Name = …;` or `{ get; set; } = …;`). */
function constant(file: string, name: string): number {
  const text = source(file)
  const match =
    new RegExp(`\\b${name}\\s*=\\s*([0-9_ *]+);`).exec(text) ?? new RegExp(`\\b${name}\\s*\\{\\s*get;\\s*set;\\s*\\}\\s*=\\s*([0-9_ *]+);`).exec(text)
  if (!match?.[1]) {
    throw new Error(`no ${name} in ${file}`)
  }
  return csInt(match[1])
}

const KB = 1024
const MB = 1024 * 1024
const PACK_LIMITS = 'Tevrin.Engine.Domain/Packs/PackLimits.cs'
const ARCHIVE = 'Tevrin.Engine.Runtime/Packs/PackArchive.cs'
const CONSUMER = 'Tevrin.ConsumerApi/Configuration/ConsumerApiOptions.cs'

/** Each quoted limit's source in the code (SPEC §4.113 and §4.103 name the same values). */
const CODE: Record<PricingLimit['id'], () => number> = {
  requestsPerMinute: () => constant(CONSUMER, 'RequestsPerMinute'),
  activeRunsPerApp: () => constant(CONSUMER, 'ActiveRunsPerApp'),
  runStartsPerAppPerDay: () => constant(CONSUMER, 'RunStartsPerAppPerDay'),
  idempotencyHours: () => {
    const match = /IdempotencyWindow\s*=\s*TimeSpan\.FromHours\((\d+)\)/.exec(source('Tevrin.Platform.Domain/Runs/AppRunRules.cs'))
    return Number(match?.[1])
  },
  agents: () => constant(PACK_LIMITS, 'MaxAgents'),
  artifactTemplates: () => constant(PACK_LIMITS, 'MaxArtifactTemplates'),
  tools: () => constant(PACK_LIMITS, 'MaxTools'),
  rules: () => constant(PACK_LIMITS, 'MaxRules'),
  ruleChecks: () => constant(PACK_LIMITS, 'MaxRuleChecks'),
  ruleExamples: () => constant(PACK_LIMITS, 'MaxRuleExamples'),
  ruleExamplesKb: () => constant(PACK_LIMITS, 'MaxRuleExamplesBytes') / KB,
  secrets: () => constant(PACK_LIMITS, 'MaxSecrets'),
  flows: () => constant(PACK_LIMITS, 'MaxFlows'),
  pipelines: () => constant(PACK_LIMITS, 'MaxPipelines'),
  nodesPerPipeline: () => constant(PACK_LIMITS, 'MaxNodesPerPipeline'),
  promptCharacters: () => constant(PACK_LIMITS, 'MaxPromptCharacters'),
  schemaKb: () => constant(PACK_LIMITS, 'MaxSchemaBytes') / KB,
  canvasKb: () => constant(PACK_LIMITS, 'MaxCanvasBytes') / KB,
  importZipMb: () => constant(ARCHIVE, 'MaxZipBytes') / MB,
  importEntries: () => constant(ARCHIVE, 'MaxEntries'),
  importEntryMb: () => constant(ARCHIVE, 'MaxEntryBytes') / MB,
  importTotalMb: () => constant(ARCHIVE, 'MaxTotalBytes') / MB,
}

const allLimits = limitGroups.flatMap((g) => g.limits)

afterEach(() => {
  setTheme('light')
})

async function renderPage() {
  const result = await renderRoute('/pricing')
  await screen.findByRole('heading', { level: 1, name: 'Free while in preview' })
  return result
}

describe('FR-562 Pricing', () => {
  it.each(allLimits.map((l) => [l.id, l]))('FR562_limits_equal_code: %s equals the backend constant', (_id, limit) => {
    expect(limit.value).toBe(CODE[limit.id]())
    // The text quotes the same number (1,000 and 60,000 with a thousands separator).
    expect(limit.text.replaceAll(',', '')).toContain(String(limit.value))
  })

  it('FR562_every_limit_quoted_once: the page quotes each §4.113 and §4.103 limit, in its own group', () => {
    expect(new Set(allLimits.map((l) => l.id)).size).toBe(Object.keys(CODE).length)
    expect(limitGroups.map((g) => [g.id, g.source])).toEqual([
      ['consumer-api-limits', '§4.113'],
      ['pack-limits', '§4.103'],
      ['upload-limits', '§4.103'],
    ])
  })

  it('FR562_page: the heading, what is included, what you bring, the limits and the 30 days’ notice (Q17)', async () => {
    await renderPage()

    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    const bring = within(document.getElementById('you-bring') ?? document.body)
    expect(bring.getByText('An LLM provider key.')).toBeInTheDocument()
    // D-1.0.0-98: no Fake provider offer; the keyless way to see a run is the sample run.
    expect(document.getElementById('you-bring')).not.toHaveTextContent(/Fake/)
    expect(bring.getByRole('link', { name: 'play the sample run' })).toHaveAttribute('href', '/demo')
    expect(bring.getByText('LLM calls are billed by your provider, not by Tevrin.')).toBeInTheDocument()
    expect(bring.getByText(/App runs use the app owner’s key/)).toBeInTheDocument()
    for (const href of ['/product/engine', '/product/packs', '/product/marketplace', '/product/developers', '/product/build']) {
      expect(document.querySelector(`#included a[href="${href}"]`), href).not.toBeNull()
    }
    expect(screen.getAllByTestId('limit-group')).toHaveLength(3)
    for (const limit of allLimits) {
      expect(document.querySelector(`[data-limit="${limit.id}"]`)).toHaveTextContent(limit.text)
    }
    expect(screen.getByText('When preview ends, we’ll publish pricing at least 30 days before anything changes.')).toBeInTheDocument()
    expect(screen.getByTestId('product-cta')).toBeInTheDocument()
  })

  it('FR562_no_prices_or_plans: no currency amount, plan or billing period on the page', async () => {
    await renderPage()
    const text = screen.getByRole('main').textContent

    expect(text).not.toMatch(/[$€£]\s?\d|\bper (month|year|seat)\b|\/mo\b|\b(plan|plans|tier pricing|subscription)\b/i)
  })

  it('FR562_faq_links_here: the FAQ’s "Is it free?" links to /pricing and the docs', () => {
    expect(faqs.find((f) => f.id === 'free')?.links?.map((l) => l.href)).toEqual(['/pricing', DOCS_URL])
  })

  it.each(THEMES.map((t) => [t]))('FR562_axe: /pricing has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderPage()

    expect(await axeViolations(container)).toEqual([])
  })
})
