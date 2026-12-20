import { fireEvent, screen, within } from '@testing-library/react'
import { readdirSync, readFileSync } from 'node:fs'
import { join, relative } from 'node:path'
import { beforeEach, describe, expect, it } from 'vitest'

import { careersDefinitions, jobApplicationDefinition, jobDigestDefinition, seedJobApplicationRun, seedJobDigestRun } from '../mocks/handlers/careers'
import { runControlDb } from '../mocks/handlers/engine-run-control'
import { renderWithProviders } from '../test/render'
import { ReplayView } from './pages/replay-view'
import { installRunControlMocks, memberOf, renderPipeline } from './run-control/pipeline-harness.test-utils'

const engineDir = import.meta.dirname
const packDir = join(engineDir, '..', '..', '..', 'backend', 'src', 'Tevrin.Packs', 'Packs', 'careers')
const mockSchemas = join(engineDir, '..', 'mocks', 'handlers', 'careers-schemas')

/** The engine's non-test sources (tests and mocks may name a pack; the UI code may not). */
function sources(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name)
    if (entry.isDirectory()) {
      return sources(path)
    }
    return /\.(ts|tsx)$/.test(entry.name) && !/\.test(-utils)?\.tsx?$/.test(entry.name) ? [path] : []
  })
}

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(...careersDefinitions)
})

describe('FR-380: the engine UI renders the careers pack from its definitions (FR-372, FR-375)', () => {
  it('FR380_no_careers_code_in_src_engine: no engine source names the careers pack', () => {
    const files = sources(engineDir)
    expect(files.length).toBeGreaterThan(10)
    const careersWords = /careers|job-application|master_cv/i
    const found = files.filter((file) => careersWords.test(readFileSync(file, 'utf8'))).map((file) => relative(engineDir, file))
    expect(found).toEqual([])
  })

  it('FR380_mock_definitions_match_the_pack: stage order from the YAML, schemas copied verbatim', () => {
    for (const def of [jobApplicationDefinition, jobDigestDefinition]) {
      const yaml = readFileSync(join(packDir, 'pipelines', `${def.pipelineId}.pipeline.yaml`), 'utf8')
      expect([...yaml.matchAll(/^ {2}- id: (\S+)$/gm)].map((m) => m[1])).toEqual(def.stages.map((s) => s.id))
      expect([...yaml.matchAll(/^ {2}(\w+): +\{ title: ([^,]+),/gm)].map((m) => [m[1], m[2]])).toEqual(def.artifacts.map((a) => [a.key, a.title]))
    }
    for (const file of readdirSync(join(packDir, 'artifacts'))) {
      expect(readFileSync(join(mockSchemas, file), 'utf8'), file).toBe(readFileSync(join(packDir, 'artifacts', file), 'utf8'))
    }
  })

  it('FR380_job_application_pipeline_tab: stages, the approval gate, project artifacts, Mark sent and outcomes', async () => {
    const { project, access } = memberOf('owner')
    seedJobApplicationRun(project)
    const { user } = await renderPipeline(project.id, access)

    const summary = await screen.findByTestId('run-summary')
    expect(within(summary).getByRole('heading', { name: 'Job application' })).toBeInTheDocument()

    // All eight stages, the veto stages (scout, score) among them, in definition order.
    const stages = screen.getByRole('region', { name: 'Stages' })
    const rows = (await within(stages).findAllByRole('row')).slice(1)
    expect(rows.map((r) => within(r).getByRole('rowheader').textContent)).toEqual([
      'Scout the posting',
      'Assess the fit',
      'Score the fit',
      'Tailor the CV',
      'Write the cover letter',
      'Render the application',
      'Review and send it yourself',
      'Track the application',
    ])
    expect(rows.map((r) => r.dataset.state)).toEqual(['completed', 'completed', 'completed', 'completed', 'completed', 'completed', 'completed', 'active'])
    const timeline = within(screen.getByRole('region', { name: 'Timeline' }))
    expect(await timeline.findByText('Application approval raised')).toBeInTheDocument()

    // Project artifacts: the three project-scope artifacts, titled from the definition (the registry's other packs
    // add theirs alongside).
    const projectArtifacts = within(await screen.findByRole('region', { name: 'Project artifacts' }))
    const titles = (await projectArtifacts.findAllByRole('heading', { level: 4 })).map((h) => h.textContent)
    expect(titles.filter((t) => ['Master CV', 'Contact details', 'Search profile'].includes(t))).toEqual([
      'Master CV',
      'Contact details',
      'Search profile',
    ])

    // Outcomes: both declared metrics.
    const outcomes = within(await screen.findByRole('region', { name: 'Outcomes' }))
    expect(await outcomes.findByRole('listitem', { name: 'Got an interview' })).toBeInTheDocument()
    expect(outcomes.getByRole('listitem', { name: 'Got an offer' })).toBeInTheDocument()

    // The run waits on `submission`: the control takes its title (FR-389), and the form comes from its schema.
    await user.click(await screen.findByRole('button', { name: 'Mark sent' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Mark sent' }))
    expect(dialog.getByRole('combobox', { name: 'Status' })).toBeInTheDocument()
    expect(dialog.getByRole('option', { name: 'not_sent' })).toBeInTheDocument()
    expect(dialog.getByRole('textbox', { name: 'Sent at (optional)' })).toBeInTheDocument()
    expect(dialog.getByRole('combobox', { name: 'Channel (optional)' })).toBeInTheDocument()
    expect(dialog.getByRole('textbox', { name: 'Notes (optional)' })).toBeInTheDocument()
    expect(dialog.getByRole('button', { name: 'Mark sent' })).toBeInTheDocument()
  })

  it('FR380_job_application_replay: the replay steps through the run to the approval decision', async () => {
    const { project } = memberOf('viewer')
    const stored = seedJobApplicationRun(project)
    renderWithProviders(<ReplayView projectId={project.id} runId={stored.run.id} backLink={null} documentTitle="Replay" />)

    const slider = await screen.findByRole('slider', { name: 'Timeline position' })
    expect(slider).toHaveAttribute('max', String(stored.timeline.length))
    fireEvent.change(slider, { target: { value: '3' } })
    const scout = screen.getByRole('article', { name: 'Timeline entry' })
    expect(within(scout).getByText('job-scout run in Scout the posting')).toBeInTheDocument()
    expect(within(scout).getByRole('group', { name: 'Output' })).toHaveTextContent('Platform engineer')
    fireEvent.change(slider, { target: { value: '8' } })
    expect(within(screen.getByRole('article', { name: 'Timeline entry' })).getByText('Application approval raised')).toBeInTheDocument()
  })

  it('FR380_job_digest_pipeline_tab: its two stages, and no outcomes or project artifacts', async () => {
    const { project, access } = memberOf('owner')
    seedJobDigestRun(project)
    await renderPipeline(project.id, access)
    const summary = await screen.findByTestId('run-summary')
    expect(within(summary).getByRole('heading', { name: 'Job applications digest' })).toBeInTheDocument()
    const rows = (await within(screen.getByRole('region', { name: 'Stages' })).findAllByRole('row')).slice(1)
    expect(rows.map((r) => within(r).getByRole('rowheader').textContent)).toEqual(['Collect the stats', 'Write the digest'])
    expect(screen.queryByRole('region', { name: 'Outcomes' })).not.toBeInTheDocument()
  })
})
