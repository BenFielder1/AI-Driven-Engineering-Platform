import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import { signInAs } from '../../mocks/handlers/auth'
import { addPublishApprovalGate, PUBLISH_APPROVAL_DESCRIPTION } from '../../mocks/handlers/engine-constructs'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { seedProject } from '../../mocks/handlers/projects'
import { renderRoute } from '../../test/render'

const REPORT_COPY = 'Check the figures.\nReject with a comment to send it back.'

function seedInbox({ reportCopy = null }: { reportCopy?: string | null } = {}) {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const project = seedProject({ name: 'Inventory tracker', members: [{ userId: me.id, role: 'owner' }] })
  const fixture = seedFixtureRun(project)
  const report = fixture.gates[0]
  if (report) {
    report.description = reportCopy
  }
  return { project, fixture }
}

async function openInbox() {
  await renderRoute('/gates')
  await screen.findByRole('heading', { level: 1, name: 'Gates' })
  return userEvent.setup()
}

const row = async (title: string) => (await screen.findByRole('heading', { level: 2, name: title })).closest('li') as HTMLElement

describe('FR-405, §7: gate copy comes from the definition', () => {
  it('FR405_inbox_shows_the_gate_description_as_plain_text', async () => {
    const { fixture } = seedInbox()
    addPublishApprovalGate(fixture)
    await openInbox()
    const publish = await row('Publish approval')
    expect(within(publish).getByTestId('gate-description')).toHaveTextContent(PUBLISH_APPROVAL_DESCRIPTION)
    expect(within(publish).getByText(/Tevrin publishes nothing/)).toBeInTheDocument()
  })

  it('FR405_decision_dialog_shows_the_gate_description', async () => {
    seedInbox({ reportCopy: REPORT_COPY })
    const user = await openInbox()
    const report = await row('Report approval')
    // Plain text with its line break kept (no markdown or HTML).
    expect(within(report).getByTestId('gate-description').textContent).toBe(REPORT_COPY)
    await user.click(await within(report).findByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).getByTestId('gate-description').textContent).toBe(REPORT_COPY)
  })

  it('FR405_null_description_shows_nothing', async () => {
    seedInbox()
    const user = await openInbox()
    const report = await row('Report approval')
    expect(within(report).queryByTestId('gate-description')).not.toBeInTheDocument()
    await user.click(await within(report).findByRole('button', { name: 'Approve' }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).queryByTestId('gate-description')).not.toBeInTheDocument()
  })
})
