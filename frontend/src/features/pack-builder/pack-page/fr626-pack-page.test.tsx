import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { forecastGraph } from '../../../mocks/handlers/pipeline-graph-fixtures'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { officialPackMemberOf, userPackMemberOf } from '../pack-builder.test-utils'

const part = (name: string) => within(screen.getByRole('region', { name }))

/** A user pack with one of everything the Pack page shows. */
function fullPack(role: 'owner' | 'viewer' = 'viewer') {
  return userPackMemberOf(role, {
    agents: [fixtures.agent('writer', { title: 'Writer', description: 'Drafts the reply from the ticket.', tools: ['crm'] })],
    artifacts: [fixtures.template('ticket', { title: 'Ticket', input: true }), fixtures.template('reply', { title: 'Reply' })],
    tools: [fixtures.tool('crm', { title: 'CRM lookup' })],
    secrets: [fixtures.secret('CRM_TOKEN', { description: 'The CRM API token.' })],
    rules: [fixtures.rule('citations', { title: 'Citations' })],
    pipelines: [fixtures.pipeline('triage', { title: 'Triage a ticket' })],
    page: {
      purpose: 'Answers support tickets.',
      pipelines: [{ key: 'triage', title: 'Triage a ticket', graph: forecastGraph, errors: 0 }],
      agents: [
        {
          key: 'writer',
          title: 'Writer',
          purpose: 'Drafts the reply from the ticket.',
          model: 'claude-opus-5-5',
          provider: 'anthropic',
          tools: ['crm'],
          reads: ['ticket'],
          writes: ['reply'],
        },
      ],
      gates: [
        {
          pipeline: 'triage',
          stageId: 'review',
          stageTitle: 'Review the reply',
          gate: { type: 'reply_approval', modes: ['strict'], approves: 'reply', description: 'Check the tone, then send it.' },
        },
      ],
      rules: [{ key: 'citations', title: 'Citations', type: 'check', words: ['Every claim cites a fact.'], hosts: [] }],
    },
  })
}

describe('FR-626: the Pack page for every pack', () => {
  it('FR626_every_section: purpose, graph, role cards, gates, inputs, artefacts, rules in words, tools and hosts, secrets', async () => {
    const { project } = fullPack()
    await openEngine(`/engine/${project.id}/pack`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Triage desk' })).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Triage desk' })).getByText('Own pack')).toBeInTheDocument()

    expect(part('Purpose').getByText('Answers support tickets.')).toBeInTheDocument()
    expect(await part('Pipelines').findByRole('group', { name: 'Triage a ticket graph' })).toBeInTheDocument()

    const card = part('Agents').getByTestId('role-card')
    expect(card).toHaveTextContent('Drafts the reply from the ticket.')
    expect(card).toHaveTextContent('claude-opus-5-5')
    expect(card).toHaveTextContent('Reads')
    expect(card).toHaveTextContent('Ticket')
    expect(card).toHaveTextContent('Reply')
    expect(within(card).getByTestId('tool-chip')).toHaveTextContent('CRM lookup')

    const gates = part('Gates')
    expect(gates.getByText('Triage a ticket · after Review the reply · approves Reply')).toBeInTheDocument()
    expect(gates.getByTestId('gate-description')).toHaveTextContent('Check the tone, then send it.')
    expect(part('Inputs').getByText('Ticket')).toBeInTheDocument()
    expect(part('Artefacts').getAllByRole('listitem')).toHaveLength(2)
    expect(part('Rules').getByRole('list', { name: 'Citations in words' })).toHaveTextContent('Every claim cites a fact.')
    expect(part('Tools and hosts').getByText('CRM lookup')).toBeInTheDocument()
    expect(part('Tools and hosts').getByText(/Hosts it reaches/).parentElement).toHaveTextContent('api.acme.test')
    expect(part('Secrets needed').getByText('CRM_TOKEN')).toBeInTheDocument()
    expect(part('Secrets needed').getByText(/The publisher provides it · sent to api.acme.test/)).toBeInTheDocument()
    // Read-only: nothing to edit or start here.
    expect(screen.queryByRole('button', { name: /save|edit|delete|start/i })).not.toBeInTheDocument()
  })

  it('FR626_live_update: an agent description saved in another tab shows without a reload (packUpdated)', async () => {
    const { project, pack } = fullPack()
    const { live } = await openEngine(`/engine/${project.id}/pack`)
    await screen.findByText('Answers support tickets.')
    const agents = pack.page.agents ?? []
    pack.page = { ...pack.page, agents: agents.map((a) => ({ ...a, purpose: 'Writes a calm, short reply.' })) }

    live.latest.emitPackUpdated({ projectId: project.id, component: 'agent', key: 'writer', change: 'updated', copied: false })
    await waitFor(() => {
      expect(part('Agents').getByTestId('role-card')).toHaveTextContent('Writes a calm, short reply.')
    })
  })

  it('FR626_live_update_ignores_other_projects: a packUpdated for another project changes nothing', async () => {
    const { project, pack } = fullPack()
    const { live } = await openEngine(`/engine/${project.id}/pack`)
    await screen.findByText('Answers support tickets.')
    pack.page = { ...pack.page, purpose: 'Changed elsewhere.' }
    live.latest.emitPackUpdated({ projectId: 'another-project', component: 'pack', key: null, change: 'updated', copied: false })
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.getByText('Answers support tickets.')).toBeInTheDocument()
  })

  it('FR626_draft_missing: an incomplete draft lists what is missing', async () => {
    const { project } = userPackMemberOf('contributor', {
      page: { draft: { canRun: false, complete: false, missing: ['Add a pipeline.', 'Secret CRM_TOKEN has no value.'] } },
    })
    await openEngine(`/engine/${project.id}/pack`)
    const missing = await screen.findByTestId('draft-missing')
    expect(missing).toHaveTextContent('This draft can’t run yet')
    expect(within(missing).getAllByRole('listitem').map((li) => li.textContent)).toEqual(['Add a pipeline.', 'Secret CRM_TOKEN has no value.'])
  })

  it('FR626_official_pack: a viewer of an official pack sees it with its built-ins and no draft list', async () => {
    userPacksDb.builtIns = [
      {
        packId: 'careers',
        name: 'careers.track',
        kind: 'handler',
        title: 'Track the application',
        description: 'Records where the application went.',
        inputs: ['application_pack'],
        providers: [],
      },
    ]
    const { project } = officialPackMemberOf('viewer', { pipelines: [fixtures.pipeline('job-application', { title: 'Job application' })] })
    await openEngine(`/engine/${project.id}/pack`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Job applications' })).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: 'Job applications' })).getByText('Official pack')).toBeInTheDocument()
    expect(part('Pipelines').getByText('Job application')).toBeInTheDocument()
    expect(part('Pipelines').getByText('The graph shows once the pipeline compiles.')).toBeInTheDocument()
    expect(within(screen.getByTestId('built-ins')).getByTestId('locked-built-in')).toHaveTextContent('Track the application')
    expect(screen.queryByTestId('draft-missing')).not.toBeInTheDocument()
    expect(document.title).toBe('Pack · Morning runs · Tevrin')
  })

  it('FR626_nav: the Pack page is in the nav for an own pack too', async () => {
    const { project } = userPackMemberOf('viewer')
    await openEngine(`/engine/${project.id}`)
    const nav = within(screen.getByRole('navigation', { name: 'Engine project sections' }))
    expect(nav.getByRole('link', { name: 'Pack' })).toHaveAttribute('href', `/engine/${project.id}/pack`)
  })

  it('FR626_a11y: the Pack page has no axe violations', async () => {
    const { project } = fullPack()
    await openEngine(`/engine/${project.id}/pack`)
    await screen.findByText('Answers support tickets.')
    expect(await axeViolations(screen.getByRole('main'))).toEqual([])
  })
})
