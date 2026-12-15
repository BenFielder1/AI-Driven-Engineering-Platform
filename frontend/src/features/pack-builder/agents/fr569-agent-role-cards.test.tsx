import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { ROUTE_TESTS } from '../../../engine/engine-routes.test-utils'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

const writer = () =>
  fixtures.agent('writer', { title: 'Writer', description: 'Drafts the post from the brief.', model: 'claude-opus-5-5', promptVersion: 2, tools: ['lookup', 'purge'] })
const tools = () => [fixtures.tool('lookup', { title: 'Customer lookup', tier: 'read' }), fixtures.tool('purge', { title: 'Purge records', method: 'DELETE', tier: 'destructive' })]

describe('FR-569: role cards in the pack builder', ROUTE_TESTS, () => {
  it('FR569_agents_page: each agent is a role card linking to its editor, with purpose, model, prompt version and tool tiers', async () => {
    const { project } = userPackMemberOf('viewer', { agents: [writer()], tools: tools() })
    const { container } = await openEngine(`/engine/${project.id}/agents`)
    const list = await screen.findByRole('list', { name: 'Agents' })
    const card = within(list).getByRole('article', { name: 'Writer' })
    expect(within(card).getByRole('link', { name: 'Writer' })).toHaveAttribute('href', `/engine/${project.id}/agents/writer`)
    expect(card).toHaveTextContent('Drafts the post from the brief.')
    expect(card).toHaveTextContent(/Model\s*claude-opus-5-5/)
    expect(card).toHaveTextContent(/Prompt version\s*v2/)
    const chips = await within(card).findAllByTestId('tool-chip')
    await within(card).findByText('Customer lookup')
    expect(chips.map((c) => c.getAttribute('data-tier'))).toEqual(['read', 'destructive'])
    expect(card).toHaveTextContent('Purge records·Destructive')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR569_inspector: an agent node shows its agent’s role card in the canvas inspector', async () => {
    const { project } = userPackMemberOf('viewer', {
      agents: [writer(), fixtures.agent('editor')],
      tools: tools(),
      artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft')],
      pipelines: [fixtures.canvasPipeline('flow')],
    })
    const { user } = await openEngine(`/engine/${project.id}/pipelines/flow`)
    await screen.findByRole('group', { name: /canvas editor$/ })
    const draft = within(screen.getByRole('list', { name: 'Nodes' })).getByRole('button', { name: /^Draft,/ })
    draft.focus()
    await user.keyboard('{Enter}')
    const inspector = screen.getByRole('region', { name: 'Agent node: Draft' })
    const card = await within(inspector).findByRole('article', { name: 'Writer' })
    expect(card).toHaveTextContent('Drafts the post from the brief.')
    expect(await within(card).findByText('Customer lookup')).toBeInTheDocument()
  })
})
