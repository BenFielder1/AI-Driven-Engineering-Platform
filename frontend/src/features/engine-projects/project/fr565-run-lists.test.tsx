import { screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it } from 'vitest'

import { installRunControlMocks } from '../../../engine/run-control/pipeline-harness.test-utils'
import { seedFixtureRun } from '../../../mocks/handlers/pipeline-seeds'
import { engineMemberOf, openEngine } from './engine-project.test-utils'

beforeEach(() => {
  installRunControlMocks()
})

/** FR-565, §4.127: the run lists say what the run page says, by the viewer's project-level "can act". */
describe('FR-565: run list words', () => {
  it.each([
    ['owner', 'Waiting for you'],
    ['viewer', 'Waiting for approval'],
  ] as const)('FR565_run_lists: a %s reads "%s" in the overview list', async (role, word) => {
    const { project } = engineMemberOf(role)
    seedFixtureRun(project)

    await openEngine(`/engine/${project.id}`)
    const latest = await screen.findByRole('region', { name: 'Latest runs' })
    expect(await within(latest).findByText(word)).toBeInTheDocument()
  })

  it.each([
    ['owner', 'Waiting for you'],
    ['viewer', 'Waiting for approval'],
  ] as const)('FR565_run_picker: a %s reads "%s" in the run picker', async (role, word) => {
    const { project } = engineMemberOf(role)
    seedFixtureRun(project)
    await openEngine(`/engine/${project.id}/runs`)
    const picker = await screen.findByRole('combobox', { name: 'Run' })
    expect(picker).toHaveDisplayValue(new RegExp(`· ${word}$`))
  })
})
