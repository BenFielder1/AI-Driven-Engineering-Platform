import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'

import { axeViolations, setTheme, THEMES } from '../../../test/axe'
import { renderRoute } from '../../../test/render'
import { changelog } from '../content/changelog'
import { homeFaqs } from '../content/faq'
import { hero, homeSectionIds, proofItems, worksWithGroups } from '../content/home'
import { jobApplicationStages } from '../content/hero-run'
import { officialPacks } from '../content/packs'
import { TAGLINE } from '../content/pages'
import { setupPrompt } from '../content/setup-prompt'
import { DOCS_URL } from '../../../lib/site'

afterEach(() => {
  setTheme('light')
})

async function renderHome() {
  const result = await renderRoute('/')
  await screen.findByRole('heading', { level: 1 })
  return result
}

const section = (id: string) => {
  const el = document.getElementById(id)
  if (!el) {
    throw new Error(`no #${id}`)
  }
  return el
}

describe('FR-542 Home', () => {
  it('FR542_FR545_nine_sections: the section ids are hero, proof, workflow, packs, control, developers, build, changes, closing, in order', async () => {
    const { container } = await renderHome()

    expect([...container.querySelectorAll('section[id]')].map((s) => s.id)).toEqual([...homeSectionIds])
    expect(screen.getAllByRole('heading', { level: 1 })).toHaveLength(1)
    expect(screen.queryByText(/self-host/i)).not.toBeInTheDocument()
  })

  it('FR542_hero: the two-tone h1, the subhead, Get started, Run a sample and Read the docs', async () => {
    await renderHome()
    const heroEl = within(section('hero'))

    expect(heroEl.getByRole('heading', { level: 1, name: `${TAGLINE} Agents do the work. You decide at the gates.` })).toBeInTheDocument()
    expect(heroEl.getByText(hero.subhead)).toBeInTheDocument()
    expect(hero.subhead).toMatch(/Free while in preview\.$/)
    expect(heroEl.getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
    expect(heroEl.getByRole('link', { name: 'Run a sample' })).toHaveAttribute('href', '/demo')
    const docs = heroEl.getByRole('link', { name: /^Read the docs.*opens in a new tab/ })
    expect(docs).toHaveAttribute('href', DOCS_URL)
    expect(docs).toHaveAttribute('target', '_blank')
  })

  it('FR542_FR545_free_in_hero_and_closing: "Free while in preview" shows in the hero and the closing section', async () => {
    await renderHome()

    expect(section('hero')).toHaveTextContent('Free while in preview')
    expect(section('closing')).toHaveTextContent('Free while in preview')
  })

  it('FR559_hero_run: one image named for the waiting run, with the pack’s stages in order and no link or control', async () => {
    await renderHome()
    const run = within(section('hero')).getByRole('img', { name: 'A sample job-application run, waiting for your approval' })
    const drawing = run.querySelector('.hero-run')

    expect(drawing).toHaveAttribute('aria-hidden', 'true')
    expect(drawing).toHaveAttribute('inert')
    expect(run.querySelectorAll('a, button, input, [tabindex]')).toHaveLength(0)
    expect([...run.querySelectorAll('[data-hero-stage]')].map((s) => s.querySelector('.font-medium')?.textContent)).toEqual(
      jobApplicationStages.map((s) => s.title),
    )
    // The static frame (reduced motion, and before the run starts) is the run waiting at the gate.
    const gate = run.querySelector('[data-hero-stage="review"]')
    expect(gate).toHaveTextContent('Review and send it yourself')
    expect(gate).toHaveTextContent('Waiting for you')
    expect(gate).toHaveTextContent('Approve')
    expect(drawing?.getAttribute('style')).toContain('--gate: 7')
  })

  it('FR559_pause_hidden_tab: the run pauses while the tab is hidden and resumes when it shows', async () => {
    await renderHome()
    const drawing = section('hero').querySelector('.hero-run')
    const visibility = vi.spyOn(document, 'visibilityState', 'get')

    visibility.mockReturnValue('hidden')
    act(() => {
      document.dispatchEvent(new Event('visibilitychange'))
    })
    expect(drawing).toHaveAttribute('data-paused')

    visibility.mockReturnValue('visible')
    act(() => {
      document.dispatchEvent(new Event('visibilitychange'))
    })
    expect(drawing).not.toHaveAttribute('data-paused')
  })

  it('FR542_works_with: text marks for models, Git hosts, trackers, deploy platforms and market data (no Fake provider)', async () => {
    await renderHome()
    const strip = within(screen.getByTestId('works-with'))

    expect(strip.getByRole('heading', { name: 'Works with' })).toBeInTheDocument()
    expect(worksWithGroups.map((g) => g.label)).toEqual(['Models', 'Git hosts', 'Trackers', 'Deploy', 'Market data'])
    for (const name of ['Anthropic', 'GitHub', 'Jira', 'Vercel', 'Polymarket', 'Alpaca']) {
      expect(strip.getByText(name)).toBeInTheDocument()
    }
    expect(strip.queryByText('Fake provider')).not.toBeInTheDocument()
    expect(screen.getByTestId('works-with').querySelector('svg, img')).toBeNull()
  })

  it('FR560_proof: the five computed facts, each linking to its source; no logos or quotes', async () => {
    await renderHome()
    const proof = within(section('proof'))

    expect(proof.getAllByTestId('proof-item').map((a) => [a.textContent, a.getAttribute('href')])).toEqual(proofItems.map((p) => [p.text, p.href]))
    expect(proof.getByRole('link', { name: 'A sample run you can play without an account' })).toHaveAttribute('href', '/demo')
    expect(section('proof').querySelector('img, blockquote')).toBeNull()
  })

  it('FR542_workflow_tabs: Design, Rules and Run are keyboard-operable tabs, each with a dark preview', async () => {
    const user = userEvent.setup()
    await renderHome()
    const workflow = within(section('workflow'))
    const tabs = workflow.getAllByRole('tab')

    expect(tabs.map((t) => t.textContent)).toEqual(['Design', 'Rules', 'Run'])
    expect(workflow.getByRole('tabpanel')).toHaveTextContent('Draw the pipeline on a canvas')
    expect(within(workflow.getByRole('tabpanel')).getByTestId('product-preview')).toBeInTheDocument()

    await user.click(tabs[0] ?? document.body)
    await user.keyboard('{ArrowRight}')
    expect(tabs[1]).toHaveAttribute('aria-selected', 'true')
    expect(workflow.getByRole('tabpanel')).toHaveTextContent('Check the work with rules')
    await user.keyboard('{ArrowRight}')
    expect(workflow.getByRole('tabpanel')).toHaveTextContent('Watch the run and decide')
  })

  it('FR542_packs: five use-case cards with the outcome, the roles, where a person decides, and a link to the pack', async () => {
    await renderHome()
    const cards = within(section('packs')).getAllByTestId('pack-card')

    expect(cards).toHaveLength(5)
    cards.forEach((card, i) => {
      const pack = officialPacks[i]
      expect(within(card).getByRole('heading', { level: 3 })).toHaveTextContent(pack?.outcome ?? '')
      expect(card).toHaveTextContent(pack?.roles.join(', ') ?? '')
      expect(card).toHaveTextContent('Where you decide')
      expect(within(card).getByRole('link')).toHaveAttribute('href', `/product/packs#${pack?.anchor ?? ''}`)
    })
    expect(cards[0]).toHaveTextContent('Review and send it yourself')
  })

  it('FR542_control: gates and modes, versions, rollback, audit, isolation and HTTP tool approvals', async () => {
    await renderHome()

    expect(within(section('control')).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual([
      'Gates and approval modes',
      'Versioned artefacts',
      'Rollback',
      'Audit',
      'Isolation',
      'HTTP tool approvals',
    ])
    expect(section('control')).toHaveTextContent(/strict, advisory or autonomous/i)
  })

  it('FR542_developers: a token request and a run start side by side, the marketplace and developer apps', async () => {
    await renderHome()
    const dev = within(section('developers'))

    expect(dev.getAllByTestId('command-block')).toHaveLength(2)
    expect(dev.getByRole('region', { name: 'Get a token commands' })).toHaveTextContent('/connect/token')
    expect(dev.getByRole('region', { name: 'Start a run commands' })).toHaveTextContent('/v1/workflows/acme-triage/runs')
    expect(dev.getByRole('link', { name: /The marketplace/ })).toHaveAttribute('href', '/product/marketplace')
    expect(dev.getByRole('link', { name: /Developer apps/ })).toHaveAttribute('href', '/product/developers')
  })

  it('FR563_copy_setup_prompt: copies the prompt, says "Copied" in a polite live region, and holds no github.com or self-host copy', async () => {
    const user = userEvent.setup()
    await renderHome()
    const writeText = vi.fn(() => Promise.resolve())
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    const dev = within(section('developers'))

    await user.click(dev.getByRole('button', { name: 'Copy setup prompt' }))

    expect(writeText).toHaveBeenCalledWith(setupPrompt)
    const status = await dev.findByText('Copied')
    expect(status).toHaveAttribute('role', 'status')
    expect(status).toHaveAttribute('aria-live', 'polite')
    expect(setupPrompt).not.toMatch(/github\.com/i)
    expect(setupPrompt).not.toMatch(/self[\s-]?host|your own infrastructure|docker|kubernetes/i)
    for (const path of ['guides/integrate-a-workflow/', 'reference/oauth/', 'reference/consumer-api/']) {
      expect(setupPrompt).toContain(`${DOCS_URL}${path}`)
    }
  })

  it('FR542_build: six phases with a gate between each, and a link to /product/build', async () => {
    await renderHome()
    const build = within(section('build'))

    expect(within(build.getByTestId('build-phases')).getAllByTestId('build-gate')).toHaveLength(5)
    for (const phase of ['Refinement', 'Specification', 'Planning', 'Execution', 'Review', 'Release']) {
      expect(build.getByText(phase)).toBeInTheDocument()
    }
    expect(build.getByRole('link', { name: /Explore Tevrin Build/ })).toHaveAttribute('href', '/product/build')
  })

  it('FR542_changes: the three newest changelog entries', async () => {
    await renderHome()
    const changes = within(section('changes'))

    expect(changes.getAllByTestId('changelog-entry')).toHaveLength(3)
    expect(changes.getAllByRole('heading', { level: 3 }).map((h) => h.id)).toEqual(changelog.slice(0, 3).map((e) => `changelog-${e.version}`))
    expect(changes.getByRole('link', { name: /Full changelog/ })).toHaveAttribute('href', '/changelog')
  })

  it('FR542_closing: the first five questions with "Is it free?", then Build your first workflow with the hero buttons', async () => {
    await renderHome()
    const closing = within(section('closing'))

    expect(closing.getAllByRole('button').map((b) => b.textContent)).toEqual(homeFaqs.map((f) => f.question))
    expect(homeFaqs.map((f) => f.question)).toContain('Is it free?')
    const cta = within(screen.getByTestId('home-cta'))
    expect(cta.getByRole('heading', { level: 2, name: 'Build your first workflow' })).toBeInTheDocument()
    expect(cta.getByRole('link', { name: 'Get started' })).toHaveAttribute('href', '/register')
    expect(cta.getByRole('link', { name: 'Run a sample' })).toHaveAttribute('href', '/demo')
  })

  it.each(THEMES.map((t) => [t]))('FR542_axe: / has no axe violations (%s)', async (theme) => {
    setTheme(theme)
    const { container } = await renderHome()

    expect(await axeViolations(container)).toEqual([])
  })
})
