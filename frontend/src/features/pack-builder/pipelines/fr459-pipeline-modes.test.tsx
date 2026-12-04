import { screen, waitFor, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { userPackDraftHandlers } from '../../../mocks/handlers/user-packs'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

beforeEach(() => {
  installRunControlMocks()
  server.use(...userPackDraftHandlers)
})

const routesYaml = `pipeline: triage\nversion: 1\ntitle: Triage\nstages:\n  - id: draft\n    routes: [{ when: urgent, to: done }]\n`

describe('FR-459: canvas and yaml pipelines', () => {
  it('FR459_yaml_mode_text_and_graph: a yaml pipeline (e.g. with routes) shows its text and a read-only graph beside it', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.pipeline('triage', { title: 'Triage', yaml: routesYaml })] })
    await openEngine(`/engine/${project.id}/pipelines/triage`)
    expect(await screen.findByLabelText('Definition (YAML)')).toHaveValue(routesYaml)
    expect(screen.getByText(/the canvas can't show everything it uses/)).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'Graph' })).toBeInTheDocument()
    expect(await screen.findByTestId('run-graph-canvas', {}, { timeout: 3000 })).toHaveAccessibleName('Triage graph')
    expect(screen.queryByRole('navigation', { name: 'Palette' })).not.toBeInTheDocument()
    expect(await within(screen.getByRole('region', { name: 'Problems' })).findByText('No problems: the pipeline compiles.')).toBeInTheDocument()
  })

  it('FR459_yaml_invalid: a yaml pipeline with errors lists its diagnostics and has no graph yet', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.pipeline('triage')], broken: ['triage'] })
    await openEngine(`/engine/${project.id}/pipelines/triage`)
    const problems = await screen.findByRole('list', { name: 'Problems' })
    expect(within(problems).getByText(/Stage 'draft' uses agent 'writer'/)).toBeInTheDocument()
    expect(await screen.findByText('The graph shows once the saved pipeline compiles.')).toBeInTheDocument()
  })

  it('FR459_new_canvas: New pipeline offers the canvas (default) or YAML; a canvas pipeline is created with an empty document', async () => {
    const { project } = userPackMemberOf('contributor')
    const { user } = await openEngine(`/engine/${project.id}/pipelines?new=1`)
    const canvas = await screen.findByRole('radio', { name: /^Canvas/ })
    expect(canvas).toBeChecked()
    await user.type(screen.getByRole('textbox', { name: 'Key' }), 'intake')
    await user.type(screen.getByRole('textbox', { name: 'Title' }), 'Intake')
    await user.click(screen.getByRole('button', { name: 'Create pipeline' }))
    await waitFor(() => {
      expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/pipelines`)).toHaveLength(1)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/pipelines`)[0]?.body).toEqual({
      key: 'intake',
      title: 'Intake',
      mode: 'canvas',
      yaml: null,
      canvas: { nodes: [], edges: [] },
    })
    expect(await screen.findByRole('group', { name: 'Intake canvas editor' })).toBeInTheDocument()
    expect(await within(screen.getByRole('region', { name: 'Problems' })).findByText(/CANVAS_START/)).toBeInTheDocument()
  })

  it('FR459_new_yaml: choosing YAML shows the definition text; the list names each pipeline’s mode', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.pipeline('triage'), fixtures.canvasPipeline('flow')] })
    const { user } = await openEngine(`/engine/${project.id}/pipelines`)
    const list = await screen.findByRole('list', { name: 'Pipelines' })
    expect(within(list).getByText(/· Canvas/)).toBeInTheDocument()
    expect(within(list).getByText(/· YAML/)).toBeInTheDocument()
    await user.click(screen.getByRole('link', { name: 'New pipeline' }))
    await user.click(await screen.findByRole('radio', { name: /^YAML/ }))
    expect(screen.getByLabelText('Definition (YAML)')).toBeInTheDocument()
  })

  it('FR459_a11y: the new pipeline form and the yaml editor have no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.pipeline('triage')] })
    const { container } = await openEngine(`/engine/${project.id}/pipelines/triage`)
    await screen.findByText('Compiles: Start run offers it')
    await screen.findByTestId('run-graph-canvas', {}, { timeout: 3000 })
    expect(await axeViolations(container)).toEqual([])
  })
})
