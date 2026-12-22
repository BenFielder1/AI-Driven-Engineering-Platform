import { screen, waitFor, within } from '@testing-library/react'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../../mocks/handlers/auth'
import { problem } from '../../../mocks/handlers/problem'
import { projectsDb, seedProject } from '../../../mocks/handlers/projects'
import { server } from '../../../mocks/server'
import { openOwnerSettings, openSettings, requestsTo } from '../../../test/project-settings'

const label = 'Tool calls per step'

async function openAndType(value: string) {
  const { user, project } = await openOwnerSettings('execution')
  const field = await screen.findByLabelText(label)
  await user.clear(field)
  await user.type(field, value)
  await user.click(screen.getByRole('button', { name: 'Save changes' }))
  return { field, project }
}

describe('Settings → Execution: tool calls per step (FR-631)', () => {
  it('FR631_owner_sees_the_default_the_range_and_what_the_limit_means', async () => {
    await openOwnerSettings('execution')

    const field = await screen.findByLabelText(label)
    expect(field).toHaveValue(80)
    expect(field).toHaveAttribute('min', '40')
    expect(field).toHaveAttribute('max', '200')
    expect(field).toHaveAccessibleDescription('40–200. The default is 80.')
    expect(screen.getByText(/use more tokens and cost more/)).toHaveTextContent('carries on in a new conversation')
    expect(screen.getByRole('link', { name: 'Execution', current: true })).toBeInTheDocument()
  })

  it.each(['40', '200'])('FR631_%s_is_saved_as_the_only_change', async (value) => {
    const { project } = await openAndType(value)

    expect(await screen.findByText('Settings saved.')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/api/projects/${project.id}`).map((r) => r.body)).toEqual([{ maxStepToolCalls: Number(value) }])
    expect(projectsDb.projects.find((p) => p.id === project.id)?.maxStepToolCalls).toBe(Number(value))
  })

  it.each(['39', '201', '80.5', ''])('FR631_"%s"_is_rejected_on_the_client', async (value) => {
    const { user, project } = await openOwnerSettings('execution')
    const field = await screen.findByLabelText(label)
    await user.clear(field)
    if (value) {
      await user.type(field, value)
    }
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    const message = 'Enter a whole number from 40 to 200 for tool calls per step.'
    expect(within(await screen.findByRole('alert')).getByRole('link', { name: message })).toHaveAttribute(
      'href',
      '#settings-max-step-tool-calls',
    )
    expect(field).toHaveAttribute('aria-invalid', 'true')
    expect(requestsTo('PATCH', `/api/projects/${project.id}`)).toHaveLength(0)
  })

  it('FR631_server_VALIDATION_for_the_field_shows_on_it', async () => {
    server.use(
      http.patch('*/api/projects/:id', () =>
        problem(400, 'VALIDATION', 'One or more validation errors occurred.', {
          errors: { maxStepToolCalls: ['Choose 40 to 200 tool calls.'] },
        }),
      ),
    )
    const { field } = await openAndType('120')

    await waitFor(() => {
      expect(field).toHaveAccessibleDescription(expect.stringContaining('Choose 40 to 200 tool calls.'))
    })
  })

  it('FR631_FORBIDDEN_is_shown_and_the_entry_is_kept', async () => {
    server.use(http.patch('*/api/projects/:id', () => problem(403, 'FORBIDDEN', 'Only Owners can do this.')))
    const { field } = await openAndType('120')

    expect(await screen.findByText("We couldn't save the settings")).toBeInTheDocument()
    expect(field).toHaveValue(120)
  })

  it.each(['contributor', 'viewer'] as const)('FR631_a_%s_reads_the_limit_but_cannot_change_it', async (role) => {
    const owner = signInAs({ email: 'grace@example.com', name: 'Grace Hopper', systemRole: 'user' })
    const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
    const project = seedProject({
      maxStepToolCalls: 120,
      members: [
        { userId: owner.id, role: 'owner' },
        { userId: me.id, role },
      ],
    })
    await openSettings('execution', project)

    expect(await screen.findByText('Only project Owners can change these settings.')).toBeInTheDocument()
    expect(screen.getByText(label).nextElementSibling).toHaveTextContent('120')
    expect(screen.queryByRole('spinbutton')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save changes' })).not.toBeInTheDocument()
  })
})
