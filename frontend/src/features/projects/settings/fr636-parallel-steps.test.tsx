import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../../mocks/handlers/auth'
import { problem } from '../../../mocks/handlers/problem'
import { projectsDb, seedProject } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { openOwnerSettings, openSettings, requestsTo } from '../../../test/project-settings'

const label = 'Steps at the same time'

async function openAndType(value: string) {
  const { user, project } = await openOwnerSettings('execution')
  const field = await screen.findByLabelText(label)
  await user.clear(field)
  if (value) {
    await user.type(field, value)
  }
  return { user, field, project, save: () => user.click(screen.getByRole('button', { name: 'Save changes' })) }
}

describe('Settings → Execution: steps at the same time (FR-636)', () => {
  it('FR636_owner_sees_the_default_the_range_and_what_it_costs_and_gives', async () => {
    await openOwnerSettings('execution')

    const field = await screen.findByLabelText(label)
    expect(field).toHaveValue(1)
    expect(field).toHaveAttribute('min', '1')
    expect(field).toHaveAttribute('max', '3')
    expect(field).toHaveAccessibleDescription('1–3. The default is 1.')
    expect(screen.getByText(/finish a plan sooner, but it may cost more/)).toHaveTextContent(
      'only works for plans that say what their steps read and share',
    )
  })

  it.each(['2', '3'])('FR636_%s_is_saved_as_the_only_change', async (value) => {
    const { project, save } = await openAndType(value)
    await save()

    expect(await screen.findByText('Settings saved.')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/api/projects/${project.id}`).map((r) => r.body)).toEqual([{ maxParallelSteps: Number(value) }])
    expect(projectsDb.projects.find((p) => p.id === project.id)?.maxParallelSteps).toBe(Number(value))
  })

  it('FR636_both_settings_save_together_and_nothing_is_sent_when_nothing_changed', async () => {
    const { user, project, save } = await openAndType('2')
    const calls = screen.getByLabelText('Tool calls per step')
    await user.clear(calls)
    await user.type(calls, '120')
    await save()
    await screen.findByText('Settings saved.')
    await save()

    expect(requestsTo('PATCH', `/api/projects/${project.id}`).map((r) => r.body)).toEqual([{ maxStepToolCalls: 120, maxParallelSteps: 2 }])
  })

  it.each(['0', '4', '1.5', ''])('FR636_"%s"_is_rejected_on_the_client', async (value) => {
    const { field, project, save } = await openAndType(value)
    await save()

    const message = 'Enter a whole number from 1 to 3 for steps at the same time.'
    expect(within(await screen.findByRole('alert')).getByRole('link', { name: message })).toHaveAttribute('href', '#settings-max-parallel-steps')
    expect(field).toHaveAttribute('aria-invalid', 'true')
    expect(requestsTo('PATCH', `/api/projects/${project.id}`)).toHaveLength(0)
  })

  it('FR636_server_VALIDATION_for_the_field_shows_on_it', async () => {
    server.use(
      http.patch('*/api/projects/:id', () =>
        problem(400, 'VALIDATION', 'One or more validation errors occurred.', { errors: { maxParallelSteps: ['Choose 1 to 3 steps.'] } }),
      ),
    )
    const { field, save } = await openAndType('3')
    await save()

    await waitFor(() => {
      expect(field).toHaveAccessibleDescription(expect.stringContaining('Choose 1 to 3 steps.'))
    })
  })

  it.each(['contributor', 'viewer'] as const)('FR636_a_%s_reads_the_setting_but_cannot_change_it', async (role) => {
    const owner = signInAs({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedProject({
      maxParallelSteps: 3,
      members: [
        { userId: owner.id, role: 'owner' },
        { userId: me.id, role },
      ],
    })
    await openSettings('execution', project)

    expect((await screen.findByText(label)).nextElementSibling).toHaveTextContent('3')
    expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument()
  })
})
