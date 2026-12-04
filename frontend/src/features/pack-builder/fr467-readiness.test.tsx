import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { fixtures } from '../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../test/axe'
import { openEngine } from '../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from './pack-builder.test-utils'

/** A canvas with two errors: `draft` names an agent the pack doesn't have, and `review` has no success edge. */
const twoErrors = () => ({
  nodes: [
    { id: 'draft', type: 'agent', position: { x: 0, y: 0 }, data: { agent: 'ghost', output: 'post_draft' } },
    { id: 'review', type: 'gate', position: { x: 280, y: 0 }, data: { gateType: 'post_approval', approves: 'post_draft', modes: ['strict'] } },
    { id: 'done', type: 'end', position: { x: 560, y: 0 }, data: { status: 'completed' } },
  ],
  edges: [{ id: 'e_draft_review', source: 'draft', target: 'review', kind: 'success' }],
})

async function checklist(projectId: string) {
  await openEngine(`/engine/${projectId}`)
  const pack = await screen.findByRole('region', { name: 'Pack' })
  const list = await within(pack).findByRole('list', { name: 'Readiness checklist' })
  return { pack, list }
}

describe('FR-467: pack readiness on the Overview', () => {
  it('FR467_checklist_acceptance: a valid pipeline, one with two errors, an unused agent and a TOKEN with no value, each linked; the pack can’t be published', async () => {
    const { project } = userPackMemberOf('contributor', {
      agents: [fixtures.agent('writer'), fixtures.agent('editor'), fixtures.agent('critic')],
      artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft')],
      tools: [fixtures.tool('crm', { headers: { Authorization: 'Bearer {{secret.TOKEN}}' }, secretNames: ['TOKEN'] })],
      pipelines: [fixtures.canvasPipeline('review'), fixtures.canvasPipeline('broken', twoErrors(), { title: 'Broken' })],
    })
    const { pack, list } = await checklist(project.id)
    const link = (name: RegExp) => within(list).getByRole('link', { name })
    expect(link(/^Pipeline Review: no problems$/)).toHaveAttribute('href', `/engine/${project.id}/pipelines/review`)
    expect(link(/^Pipeline Broken: 2 errors$/)).toHaveAttribute('href', `/engine/${project.id}/pipelines/broken`)
    expect(link(/^Agent critic isn't used by any pipeline$/)).toHaveAttribute('href', `/engine/${project.id}/agents/critic`)
    expect(link(/^Secret TOKEN has no value$/)).toHaveAttribute('href', `/engine/${project.id}/tools`)
    const status = within(pack).getByRole('list', { name: 'Pack status' })
    expect(within(status).getByText('Can run')).toBeInTheDocument()
    expect(within(status).getByText("Can't be published yet")).toBeInTheDocument()
  })

  it('FR467_ready: every pipeline valid and every secret set → can run and can be published; unconfirmed hosts are listed', async () => {
    const { project } = userPackMemberOf('contributor', {
      agents: [fixtures.agent('writer', { tools: ['crm'] }), fixtures.agent('editor')],
      artifacts: [fixtures.template('brief', { input: true }), fixtures.template('post_draft')],
      tools: [fixtures.tool('crm', { url: 'https://api.other.test/x' })],
      secrets: [fixtures.secret('CRM_TOKEN')],
      pipelines: [fixtures.canvasPipeline('review')],
    })
    const { pack, list } = await checklist(project.id)
    expect(within(list).getByRole('link', { name: "Secret CRM_TOKEN isn't confirmed for api.other.test" })).toHaveAttribute('href', `/engine/${project.id}/tools`)
    const status = within(pack).getByRole('list', { name: 'Pack status' })
    expect(within(status).getByText('Can run')).toBeInTheDocument()
    expect(within(status).getByText('Can be published')).toBeInTheDocument()
  })

  it('FR467_empty: a pack with no pipeline can’t run and links to Pipelines', async () => {
    const { project } = userPackMemberOf('viewer')
    const { pack, list } = await checklist(project.id)
    expect(within(list).getByRole('link', { name: /^Add a pipeline/ })).toHaveAttribute('href', `/engine/${project.id}/pipelines`)
    expect(within(within(pack).getByRole('list', { name: 'Pack status' })).getByText("Can't run yet")).toBeInTheDocument()
  })

  it('FR467_a11y: the readiness checklist has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.canvasPipeline('broken', twoErrors())] })
    await checklist(project.id)
    expect(await axeViolations(screen.getByRole('region', { name: 'Pack' }))).toEqual([])
  })
})
