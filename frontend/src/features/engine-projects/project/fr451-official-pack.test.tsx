import { screen, within } from '@testing-library/react'
import { http } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'

import type { PipelineSummary } from '../../../engine/api/types'
import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { jobApplicationDefinition, jobDigestDefinition } from '../../../mocks/handlers/careers'
import { runControlDb } from '../../../mocks/handlers/engine-run-control'
import { server } from '../../../mocks/server'
import type { Project } from '../../projects/projects-api'
import { packScope } from './engine-project-access'
import { engineMemberOf, officialPack, openEngine } from './engine-project.test-utils'

/** The careers pipelines, with §7 reviewer copy on the application's approval gate. */
const APPROVAL_COPY = 'Check the CV and letter, then send the application yourself.'

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(
    {
      ...jobApplicationDefinition,
      stages: jobApplicationDefinition.stages.map((s) => (s.gate ? { ...s, gate: { ...s.gate, description: APPROVAL_COPY } } : s)),
    },
    jobDigestDefinition,
  )
})

const careers = () => officialPack('careers', 'Job applications')
const navLinks = () => within(screen.getByRole('navigation', { name: 'Engine project sections' })).getAllByRole('link').map((l) => l.textContent)

describe('FR-451: official packs in engine projects', () => {
  it('FR451_start_run_offers_the_pack_pipelines: a careers project offers job-application and job-digest only', async () => {
    const { project } = engineMemberOf('owner', careers())
    const { user } = await openEngine(`/engine/${project.id}/runs`)
    await user.click(await screen.findByRole('button', { name: 'Start run' }))
    const dialog = await screen.findByRole('dialog', { name: 'Start a run' })
    const picker = within(dialog).getByRole('combobox', { name: 'Pipeline' })
    expect(within(picker).getAllByRole('option').map((o) => o.textContent)).toEqual(['Job application', 'Job applications digest'])
  })

  it('FR451_no_builder_pages: the nav has a Pack page and no Agents, Tools, Flows or Pipelines items', async () => {
    const { project } = engineMemberOf('owner', careers())
    await openEngine(`/engine/${project.id}`)
    const links = navLinks()
    expect(links).toContain('Pack')
    for (const builder of ['Agents', 'Tools', 'Flows', 'Pipelines', 'Rules']) {
      expect(links).not.toContain(builder)
    }
  })

  it('FR451_pack_page: the catalogue pack, each pipeline with its stages, gate descriptions and artifact schemas, read-only', async () => {
    const { project } = engineMemberOf('viewer', careers())
    await openEngine(`/engine/${project.id}/pack`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Job applications' })).toBeInTheDocument()

    const application = await screen.findByRole('region', { name: 'Job application' })
    expect(within(application).getByRole('region', { name: 'Stages' })).toHaveTextContent('Scout the posting')
    const gates = within(application).getByRole('region', { name: 'Gates' })
    expect(gates).toHaveTextContent('Application approval')
    expect(gates).toHaveTextContent('After Review and send it yourself · approves Application pack')
    expect(within(gates).getByTestId('gate-description')).toHaveTextContent(APPROVAL_COPY)
    const schemas = within(application).getByRole('region', { name: 'Artifact schemas' })
    expect(within(schemas).getByRole('group', { name: 'Master CV schema' })).toBeInTheDocument()
    expect(await screen.findByRole('region', { name: 'Job applications digest' })).toBeInTheDocument()
    // In the catalogue's order (GET /api/packs).
    expect(screen.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Job application', 'Job applications digest'])
    expect(within(screen.getByRole('region', { name: 'Job applications' })).queryByRole('button', { name: /start|edit|save|upload|delete/i })).not.toBeInTheDocument()
    expect(document.title).toBe('Pack · Morning runs · Tevrin')
  })

  it('FR450_FR451_pack_page_graph: each pipeline draws its read-only graph from its current hash, with no run state', async () => {
    const seen: string[] = []
    server.use(
      http.get('*/api/pipelines/:pipelineId/definitions/:hash/graph', ({ params }) => {
        seen.push(`${String(params.pipelineId)}@${String(params.hash)}`)
        return undefined
      }),
    )
    const { project } = engineMemberOf('viewer', careers())
    const { user } = await openEngine(`/engine/${project.id}/pack`)

    for (const [definition, title] of [[jobApplicationDefinition, 'Job application'], [jobDigestDefinition, 'Job applications digest']] as const) {
      const card = await screen.findByRole('region', { name: title })
      expect(await within(card).findByRole('group', { name: `${title} graph` })).toBeInTheDocument()
      expect(seen).toContain(`${definition.pipelineId}@${definition.hash}`)
    }
    const application = screen.getByRole('region', { name: 'Job application' })
    await user.click(within(application).getByRole('button', { name: 'List' }))
    const list = await within(application).findByRole('list', { name: 'Job application graph, in order' })
    expect(within(list).getByText('Scout the posting')).toBeInTheDocument()
    // Definition only: no run states, and nothing to pick. FR-565 (§4.127): the state words are now Not started, Running
    // and Done (the old words stay in the pattern).
    expect(within(list).queryByText(/^(Pending|Waiting|Active|Completed|Not started|Running|Done)$/)).not.toBeInTheDocument()
    expect(within(list).queryAllByRole('button')).toEqual([])
  })

  it('FR451_pack_scope: an official pack scopes pipelines by its slug; no pack scopes none', () => {
    const summary = (packId: string) => ({ id: packId, packId }) as PipelineSummary
    const withPack = { pack: { id: 'p', kind: 'official', slug: 'careers', title: 'Careers' } } as Project
    expect(packScope(withPack)(summary('careers'))).toBe(true)
    expect(packScope(withPack)(summary('coach'))).toBe(false)
    expect(packScope({ pack: null } as Project)(summary('careers'))).toBe(false)
  })
})
