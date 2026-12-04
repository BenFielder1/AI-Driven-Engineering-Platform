import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { fixtures, nextVersion } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref } from '../../../test/render'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { agentsOf, configOf, flowGraph, settingsOf } from './flow-model'

const agents = () => ['writer', 'editor', 'judge'].map((k) => fixtures.agent(k))
const panel = () => fixtures.flow('panel', { title: 'Panel', kind: 'ensemble', config: { agents: ['writer', 'editor'], aggregator: 'judge' } })
const speaks = () => within(screen.getByRole('list', { name: 'Who speaks to whom' })).getAllByRole('listitem').map((li) => li.textContent)

describe('FR-458: communication flows', () => {
  it('FR458_list_and_diagram: lists flows by kind; the editor says who speaks to whom', async () => {
    const { project } = userPackMemberOf('contributor', { agents: agents(), flows: [panel()] })
    await openEngine(`/engine/${project.id}/flows`)
    const list = await screen.findByRole('list', { name: 'Flows' })
    expect(within(list).getByRole('link', { name: 'Panel' })).toHaveAttribute('href', `/engine/${project.id}/flows/panel`)
    expect(list).toHaveTextContent('Ensemble')

    cleanup()
    await openEngine(`/engine/${project.id}/flows/panel`)
    await screen.findByRole('region', { name: 'Who speaks to whom' })
    expect(speaks()).toEqual(['Input → writer', 'Input → editor', 'writer → judge', 'editor → judge'])
  })

  it('FR458_edit_conversation: switching to a conversation edits participants and roles, and saves its config', async () => {
    const { project } = userPackMemberOf('contributor', { agents: agents(), flows: [panel()] })
    const { user } = await openEngine(`/engine/${project.id}/flows/panel`)
    await user.selectOptions(await screen.findByLabelText('Kind'), 'conversation')
    await user.selectOptions(screen.getByLabelText('Participant 1'), 'writer')
    await user.type(screen.getByLabelText('Role of participant 1'), 'author')
    await user.selectOptions(screen.getByLabelText('Participant 2'), 'editor')
    await user.type(screen.getByLabelText('Role of participant 2'), 'critic')
    await user.selectOptions(screen.getByLabelText('Opens the conversation'), 'author')
    await user.type(screen.getByLabelText('Stop phrase (optional)'), 'DONE')
    expect(speaks()).toEqual(['writer (author) → editor (critic)', 'editor (critic) → writer (author)'])
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/flows/panel`)).toHaveLength(1)
    })
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/flows/panel`)[0]?.body).toMatchObject({
      kind: 'conversation',
      config: { participants: [{ agent: 'writer', role: 'author' }, { agent: 'editor', role: 'critic' }], opener: 'author', max_turns: 20, stop: { phrase: 'DONE' } },
    })
  })

  it('FR458_create: a new ensemble flow is created and opened', async () => {
    const { project } = userPackMemberOf('owner', { agents: agents() })
    const { user, router } = await openEngine(`/engine/${project.id}/flows?new=1`)
    await user.type(await screen.findByLabelText('Key'), 'review-panel')
    await user.type(screen.getByLabelText('Title'), 'Review panel')
    await user.selectOptions(screen.getByLabelText('Kind'), 'ensemble')
    const answering = screen.getByRole('group', { name: /Agents that answer/ })
    await user.click(within(answering).getByRole('checkbox', { name: 'Writer (writer)' }))
    await user.click(within(answering).getByRole('checkbox', { name: 'Editor (editor)' }))
    await user.selectOptions(screen.getByLabelText('Aggregating agent'), 'judge')
    await user.click(screen.getByRole('button', { name: 'Create flow' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/flows/review-panel`)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/flows`)[0]?.body).toEqual({
      key: 'review-panel',
      title: 'Review panel',
      kind: 'ensemble',
      config: { agents: ['writer', 'editor'], aggregator: 'judge' },
    })
  })

  it('FR458_viewer_and_conflict: a Viewer reads the settings; a stale save offers Reload', async () => {
    const viewer = userPackMemberOf('viewer', { agents: agents(), flows: [panel()] })
    await openEngine(`/engine/${viewer.project.id}/flows/panel`)
    expect(await screen.findByLabelText('Kind')).toBeDisabled()
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()

    cleanup()
    const writer = userPackMemberOf('contributor', { agents: agents(), flows: [panel()] })
    const { user } = await openEngine(`/engine/${writer.project.id}/flows/panel`)
    await screen.findByLabelText('Kind')
    writer.pack.flows = [{ ...panel(), version: nextVersion() }]
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this flow')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Reload' })).toBeInTheDocument()
  })

  it('FR458_a11y: the flow editor has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { agents: agents(), flows: [panel()] })
    const { container } = await openEngine(`/engine/${project.id}/flows/panel`)
    await screen.findByRole('list', { name: 'Who speaks to whom' })
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-458: flow settings and graph', () => {
  it('FR458_config_round_trip: every kind reads and writes the shape the API stores', () => {
    const map = { agent: 'writer', over: 'items', reducer: 'judge', max_items: 50, max_parallel: 4 }
    expect(configOf('map', settingsOf('map', map))).toEqual(map)
    const variants = { agent: 'writer', count: 3, select: { agent: 'judge' } }
    expect(configOf('variants', settingsOf('variants', variants))).toEqual(variants)
    expect(configOf('variants', settingsOf('variants', { agent: 'writer', count: 2, select: 'gate' }))).toEqual({ agent: 'writer', count: 2, select: 'gate' })
    const debate = { branches: [{ name: 'pro', agents: ['writer'] }, { name: 'con', agents: ['editor', 'judge'] }] }
    expect(configOf('debate', settingsOf('debate', debate))).toEqual(debate)
    expect(agentsOf('debate', settingsOf('debate', debate))).toEqual(['writer', 'editor', 'judge'])
  })

  it('FR458_graph: a debate joins its sides; a map hands each item to its agent, then the reducer; variants go to the picker', () => {
    const debate = flowGraph('debate', settingsOf('debate', { branches: [{ name: 'pro', agents: ['writer'] }, { name: 'con', agents: ['editor', 'judge'] }] }))
    expect(debate.edges).toEqual([
      { from: 'writer · pro', to: 'Join' },
      { from: 'editor · con', to: 'judge · con' },
      { from: 'judge · con', to: 'Join' },
    ])
    expect(flowGraph('map', settingsOf('map', { agent: 'writer', over: 'items', reducer: 'judge' })).edges).toEqual([
      { from: 'Each item of items', to: 'writer' },
      { from: 'writer', to: 'judge' },
    ])
    expect(flowGraph('variants', settingsOf('variants', { agent: 'writer', count: 2, select: 'gate' })).edges.map((e) => e.to)).toEqual([
      'A person picks (gate)',
      'A person picks (gate)',
    ])
  })
})
