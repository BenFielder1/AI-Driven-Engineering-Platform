import { screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import type { PipelineSummary } from '../../../engine/api/types'
import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { jobApplicationDefinition, jobDigestDefinition } from '../../../mocks/handlers/careers'
import { runControlDb } from '../../../mocks/handlers/engine-run-control'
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

describe('FR-451: official packs in engine projects', () => {
  it('FR451_start_run_offers_the_pack_pipelines: a careers project offers job-application and job-digest only', async () => {
    const { project } = engineMemberOf('owner', careers())
    const { user } = await openEngine(`/engine/${project.id}/runs`)
    await user.click(await screen.findByRole('button', { name: 'Start run' }))
    const dialog = await screen.findByRole('dialog', { name: 'Start a run' })
    const picker = within(dialog).getByRole('combobox', { name: 'Pipeline' })
    expect(within(picker).getAllByRole('option').map((o) => o.textContent)).toEqual(['Job application', 'Job applications digest'])
  })

  // 1.1.0 amends FR-451 (SPEC §2 table of amendments): an official pack's project has the builder pages (FR-624) and its
  // Pack page is the FR-626 summary, so FR451_no_builder_pages, FR451_pack_page and FR450_FR451_pack_page_graph moved to
  // pack-builder/pack-page/fr624-project-copies.test.tsx and fr626-pack-page.test.tsx.

  it('FR451_pack_scope: an official pack scopes pipelines by its slug; no pack scopes none', () => {
    const summary = (packId: string) => ({ id: packId, packId }) as PipelineSummary
    const withPack = { pack: { id: 'p', kind: 'official', slug: 'careers', title: 'Careers' } } as Project
    expect(packScope(withPack)(summary('careers'))).toBe(true)
    expect(packScope(withPack)(summary('coach'))).toBe(false)
    expect(packScope({ pack: null } as Project)(summary('careers'))).toBe(false)
  })
})
