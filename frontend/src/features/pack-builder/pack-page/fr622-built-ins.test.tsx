import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { forecastGraph } from '../../../mocks/handlers/pipeline-graph-fixtures'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { officialPackMemberOf, userPackMemberOf } from '../pack-builder.test-utils'
import { builtInsIn, type PackBuiltIn } from './pack-page-api'

const resolve: PackBuiltIn = {
  packId: 'forecasting',
  name: 'forecasting.resolve',
  kind: 'handler',
  title: 'Check the resolution',
  description: 'Checks once a day whether the market has resolved, then records the Brier scores.',
  inputs: ['market', 'consensus', 'forecast_request'],
  providers: ['Polymarket'],
}
const velocity: PackBuiltIn = {
  packId: 'coach',
  name: 'coach.velocity-load-rules',
  kind: 'guard',
  title: 'Velocity and load rules',
  description: 'Checks the week’s load against the athlete’s recent weeks.',
  inputs: ['plan'],
  providers: [],
}

const forecastYaml = `pipeline: forecast
version: 1
title: Forecast
stages:
  - id: resolve
    title: Resolve
    handler: forecasting.resolve
    guards: [coach.velocity-load-rules]
`

describe('FR-622: built-ins as locked parts', () => {
  it('FR622_locked_part_in_builder: a copy’s pipeline shows its built-in locked, with its description and inputs, and keeps it editable around it', async () => {
    userPacksDb.builtIns = [resolve, velocity]
    const { project } = officialPackMemberOf(
      'contributor',
      { pipelines: [fixtures.pipeline('forecast', { title: 'Forecast', yaml: forecastYaml })] },
      { copy: true },
    )
    await openEngine(`/engine/${project.id}/pipelines/forecast`)
    const parts = await screen.findByRole('list', { name: 'Built-in parts of this pipeline' })
    const cards = within(parts).getAllByTestId('locked-built-in')
    expect(cards.map((c) => c.getAttribute('data-built-in'))).toEqual(['forecasting.resolve', 'coach.velocity-load-rules'])
    const first = within(cards[0] ?? document.body)
    expect(first.getByRole('heading', { name: 'Check the resolution' })).toBeInTheDocument()
    expect(first.getByText('Built into Tevrin')).toBeInTheDocument()
    expect(first.getByText(/Checks once a day whether the market has resolved/)).toBeInTheDocument()
    expect(first.getByText('market, consensus, forecast_request')).toBeInTheDocument()
    expect(first.getByText('Polymarket')).toBeInTheDocument()
    expect(first.getByText("You can keep it in your pipeline, but you can't change it.")).toBeInTheDocument()
    // Locked: no control on the part itself, while the pipeline still saves.
    expect(first.queryByRole('button')).not.toBeInTheDocument()
    expect(first.queryByRole('textbox')).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Save' })).toBeInTheDocument()
  })

  it('FR622_none_in_a_user_pack: a pipeline that names no built-in shows no locked parts', async () => {
    userPacksDb.builtIns = [resolve]
    const { project } = userPackMemberOf('contributor', { pipelines: [fixtures.pipeline('triage')] })
    await openEngine(`/engine/${project.id}/pipelines/triage`)
    await screen.findByLabelText('Definition (YAML)')
    expect(screen.queryByTestId('locked-built-in')).not.toBeInTheDocument()
  })

  it('FR622_locked_node_in_graph: a graph stage bound to a built-in shows a lock and "Built into Tevrin"; other handlers don’t', async () => {
    userPacksDb.builtIns = [resolve]
    const { project } = officialPackMemberOf(
      'viewer',
      { page: { pipelines: [{ key: 'forecast', title: 'Forecast', graph: forecastGraph, errors: 0 }] } },
      { copy: true },
    )
    const { user } = await openEngine(`/engine/${project.id}/pack`)
    const pipelines = await screen.findByRole('region', { name: 'Pipelines' })
    await user.click(within(pipelines).getByRole('button', { name: 'List' }))
    const list = await within(pipelines).findByRole('list', { name: 'Forecast graph, in order' })
    expect(await within(list).findByText(/^Built into Tevrin · forecasting\.resolve/)).toBeInTheDocument()
    expect(list.querySelector('[data-built-in="forecasting.resolve"] svg')).not.toBeNull()
    expect(within(list).getByText('Handler · forecasting.combine')).toBeInTheDocument()
  })

  it('FR622_names_match_whole: a built-in is found by its whole name only', () => {
    expect(builtInsIn('handler: forecasting.resolve\n', [resolve, velocity])).toEqual([resolve])
    expect(builtInsIn('guards: [coach.velocity-load-rules, other]', [resolve, velocity])).toEqual([velocity])
    expect(builtInsIn('handler: forecasting.resolve-later', [resolve])).toEqual([])
    expect(builtInsIn('# no built-ins here', [resolve, velocity])).toEqual([])
  })
})
