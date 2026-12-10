import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { beforeAll, describe, expect, it } from 'vitest'

import { messageFor } from '../../lib/errors'
import { seedAppWebhook, seedAppWebhookDelivery } from '../../mocks/handlers/app-webhooks'
import { appsDb, seedApp } from '../../mocks/handlers/apps'
import { seedUser, signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'
import { webhookUrlProblem } from './webhook-model'
import { APP_WEBHOOK_DELIVERIES_PAGE_SIZE } from './webhooks-api'

function ownerWithApp() {
  signInAs({ systemRole: 'user' })
  return seedApp({ name: 'Acme bot' })
}

const hookRegion = (url: string) => screen.findByRole('region', { name: url })

describe('FR-498: an app’s webhooks', () => {
  // Pay renderRoute's cold route load once (see fr500-app-runs.test.tsx).
  beforeAll(async () => {
    const { unmount } = await renderRoute('/login')
    unmount()
  }, 60_000)

  it('FR498_url_rules: https only, port 443, no user name or fragment', () => {
    expect(webhookUrlProblem('http://example.com/h')).toBe('Use an https:// URL.')
    expect(webhookUrlProblem('https://u:p@example.com/h')).toBe("A URL can't contain a user name or password.")
    expect(webhookUrlProblem('https://example.com:8443/h')).toBe('Only port 443 is allowed.')
    expect(webhookUrlProblem('https://example.com/h#x')).toBe("A URL can't have a fragment (#).")
    expect(webhookUrlProblem('https://example.com:443/h?a=1')).toBeNull()
  })

  it('FR498_create_checks: an http URL and no events are refused before sending', async () => {
    const app = ownerWithApp()
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const form = await screen.findByRole('form', { name: 'Add a webhook' })
    expect(await screen.findByText(/No webhooks yet/)).toBeInTheDocument()
    fireEvent.change(within(form).getByLabelText('URL'), { target: { value: 'http://example.com/hook' } })
    await user.click(within(form).getByRole('button', { name: 'Add webhook' }))
    expect(within(form).getByLabelText('URL')).toHaveAccessibleDescription(/Use an https:\/\/ URL\./)
    expect(screen.getByText('Choose at least one event.')).toBeInTheDocument()
    expect(appsDb.webhooks).toHaveLength(0)
  })

  it('FR498_create: adds the webhook and shows its signing secret once with focus on it', async () => {
    const app = ownerWithApp()
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const form = await screen.findByRole('form', { name: 'Add a webhook' })
    fireEvent.change(within(form).getByLabelText('URL'), { target: { value: 'https://hooks.acme.test/tevrin' } })
    await user.click(within(form).getByRole('checkbox', { name: /run\.completed/ }))
    await user.click(within(form).getByRole('checkbox', { name: /gate\.pending/ }))
    await user.click(within(form).getByRole('button', { name: 'Add webhook' }))

    const heading = await screen.findByRole('heading', { name: 'Webhook added' })
    await waitFor(() => {
      expect(heading).toHaveFocus()
    })
    const secret = appsDb.webhooks[0]?.secret ?? ''
    expect(screen.getByLabelText('Signing secret for https://hooks.acme.test/tevrin')).toHaveValue(secret)
    expect(screen.getByRole('link', { name: /How to verify the signature/ })).toHaveAttribute('href', expect.stringContaining('#verify-the-signature'))
    const row = await hookRegion('https://hooks.acme.test/tevrin')
    expect(within(row).getByRole('list', { name: /Events sent to/ })).toHaveTextContent('run.completedgate.pending')
    expect(within(row).getByText('Active')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: "I've saved it" }))
    expect(screen.queryByDisplayValue(secret)).not.toBeInTheDocument()
    await waitFor(() => {
      expect(screen.getByRole('heading', { level: 2, name: 'Webhooks' })).toHaveFocus()
    })
  })

  it('FR498_limit: at 5 webhooks the form gives way to the limit, and a 409 LIMIT_EXCEEDED from a race shows its copy', async () => {
    const app = ownerWithApp()
    for (let i = 0; i < 4; i += 1) seedAppWebhook(app.id)
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const form = await screen.findByRole('form', { name: 'Add a webhook' })
    seedAppWebhook(app.id) // added in another tab
    await user.type(within(form).getByLabelText('URL'), 'https://hooks.acme.test/six')
    await user.click(within(form).getByRole('checkbox', { name: /run\.failed/ }))
    await user.click(within(form).getByRole('button', { name: 'Add webhook' }))
    const add = screen.getByRole('region', { name: 'Add a webhook' })
    expect(await within(add).findByText(messageFor('LIMIT_EXCEEDED', 'appWebhookSave'))).toBeInTheDocument()
    expect(within(add).getByText('Webhook limit reached')).toBeInTheDocument()
    expect(screen.getByText(/5 of 5 webhooks/)).toBeInTheDocument()
  })

  it('FR498_edit_pause: edits the URL and events, pauses, and resumes (clearing the failure streak)', async () => {
    const app = ownerWithApp()
    const hook = seedAppWebhook(app.id, { url: 'https://hooks.acme.test/a', failureStreak: 3 })
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    let row = await hookRegion('https://hooks.acme.test/a')
    expect(within(row).getByText('3 failed deliveries in a row')).toBeInTheDocument()

    await user.click(within(row).getByRole('button', { name: /^Edit/ }))
    const form = within(row).getByRole('form', { name: /Edit the webhook/ })
    await user.clear(within(form).getByLabelText('URL'))
    await user.type(within(form).getByLabelText('URL'), 'https://hooks.acme.test/b')
    await user.click(within(form).getByRole('checkbox', { name: /input\.required/ }))
    await user.click(within(form).getByRole('button', { name: 'Save changes' }))
    row = await hookRegion('https://hooks.acme.test/b')
    expect(hook.events).toEqual(['run.completed', 'input.required'])
    await waitFor(() => {
      expect(within(row).getByRole('button', { name: /^Edit/ })).toHaveFocus()
    })

    await user.click(within(row).getByRole('button', { name: /^Pause/ }))
    expect(await within(row).findByText('Paused', { selector: '[data-slot="status-badge"]' })).toBeInTheDocument()
    expect(hook.paused).toBe(true)
    await user.click(within(row).getByRole('button', { name: /^Resume/ }))
    await waitFor(() => {
      expect(hook.paused).toBe(false)
    })
    expect(hook.failureStreak).toBe(0)
    await waitFor(() => {
      expect(within(row).queryByText(/failed deliveries in a row/)).not.toBeInTheDocument()
    })
  })

  it('FR498_delete: asks first, then removes the webhook', async () => {
    const app = ownerWithApp()
    seedAppWebhook(app.id, { url: 'https://hooks.acme.test/gone' })
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const row = await hookRegion('https://hooks.acme.test/gone')
    expect(await axeViolations(row)).toEqual([])
    await user.click(within(row).getByRole('button', { name: /^Delete/ }))
    const dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent('https://hooks.acme.test/gone')
    await user.click(within(dialog).getByRole('button', { name: 'Delete webhook' }))
    expect(await screen.findByText(/No webhooks yet/)).toBeInTheDocument()
    expect(appsDb.webhooks).toHaveLength(0)
  })

  it('FR498_rotate: explains the 24-hour overlap, then shows the new secret once and the previous secret’s end', async () => {
    const app = ownerWithApp()
    const hook = seedAppWebhook(app.id, { url: 'https://hooks.acme.test/r' })
    const old = hook.secret
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const row = await hookRegion('https://hooks.acme.test/r')
    await user.click(within(row).getByRole('button', { name: /^Rotate secret/ }))
    const dialog = await screen.findByRole('alertdialog')
    expect(dialog).toHaveTextContent(/24 hours both secrets sign/)
    expect(dialog).toHaveTextContent(/two v1= signatures/)
    await user.click(within(dialog).getByRole('button', { name: 'Rotate secret' }))

    expect(await screen.findByRole('heading', { name: 'New signing secret' })).toBeInTheDocument()
    expect(hook.secret).not.toBe(old)
    expect(screen.getByLabelText('Signing secret for https://hooks.acme.test/r')).toHaveValue(hook.secret)
    expect(await within(row).findByText(/Also signs until/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "I've saved it" }))
    await waitFor(() => {
      expect(within(row).getByRole('button', { name: /^Rotate secret/ })).toHaveFocus()
    })
  })

  it('FR498_test_ping: queues a ping shown in the deliveries; a second within a minute gets the 429 copy; a paused webhook the 409 copy', async () => {
    const app = ownerWithApp()
    seedAppWebhook(app.id, { url: 'https://hooks.acme.test/t' })
    seedAppWebhook(app.id, { url: 'https://hooks.acme.test/p', paused: true, failureStreak: 20 })
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const row = await hookRegion('https://hooks.acme.test/t')
    await user.click(within(row).getByRole('button', { name: /^Send test/ }))
    expect(await within(row).findByText(/Test delivery queued/)).toBeInTheDocument()
    const deliveries = await within(row).findByRole('list', { name: 'Deliveries to https://hooks.acme.test/t' })
    expect(within(deliveries).getByText('ping')).toBeInTheDocument()
    expect(within(deliveries).getByText('Pending')).toBeInTheDocument()

    await user.click(within(row).getByRole('button', { name: /^Send test/ }))
    // The context's copy wins over the generic Retry-After copy, and names the wait.
    expect(await within(row).findByRole('alert')).toHaveTextContent(
      `${messageFor('RATE_LIMITED', 'appWebhookTest')} You can try again in 45 seconds.`,
    )

    const paused = await hookRegion('https://hooks.acme.test/p')
    expect(within(paused).getByText('20 failed deliveries in a row')).toBeInTheDocument()
    await user.click(within(paused).getByRole('button', { name: /^Send test/ }))
    expect(await within(paused).findByText(messageFor('CONFLICT', 'appWebhookTest'))).toBeInTheDocument()
  })

  it('FR498_deliveries_paging: newest first with status, attempts, last response and times; Load more follows the cursor', async () => {
    const app = ownerWithApp()
    const hook = seedAppWebhook(app.id, { url: 'https://hooks.acme.test/d' })
    for (let i = 0; i < APP_WEBHOOK_DELIVERIES_PAGE_SIZE; i += 1) seedAppWebhookDelivery(hook)
    seedAppWebhookDelivery(hook, {
      eventType: 'gate.pending', status: 'failed', attempts: 6, lastStatusCode: 500, lastError: 'HTTP 500', deliveredAt: null,
      createdAt: '2026-12-08T09:00:00Z',
    })
    await renderRoute(`/apps/${app.id}/webhooks`)
    const user = userEvent.setup()
    const row = await hookRegion('https://hooks.acme.test/d')
    await user.click(within(row).getByRole('button', { name: /^Show deliveries/ }))
    const list = await within(row).findByRole('list', { name: 'Deliveries to https://hooks.acme.test/d' })
    const items = () => Array.from(list.querySelectorAll(':scope > li'))
    expect(items()).toHaveLength(APP_WEBHOOK_DELIVERIES_PAGE_SIZE)
    const first = within(items()[0] as HTMLElement)
    expect(first.getByText('gate.pending')).toBeInTheDocument()
    expect(first.getByText('Failed')).toBeInTheDocument()
    expect(first.getByText('HTTP 500', { selector: 'span.text-muted-foreground' })).toBeInTheDocument()
    expect(first.getByText('Not delivered')).toBeInTheDocument()

    await user.click(within(row).getByRole('button', { name: /^Load more/ }))
    await waitFor(() => {
      expect(items()).toHaveLength(APP_WEBHOOK_DELIVERIES_PAGE_SIZE + 1)
    })
    expect(within(row).queryByRole('button', { name: /^Load more/ })).not.toBeInTheDocument()
    expect(appsDb.deliveryQueries.at(-1)).toMatchObject({ limit: String(APP_WEBHOOK_DELIVERIES_PAGE_SIZE) })
    expect(appsDb.deliveryQueries.at(-1)?.cursor).toBeTruthy()
  })

  it('FR498_not_owner: an admin reading another user’s app gets no Webhooks link or list, and no webhook request is made; the owner gets the link', async () => {
    let webhookCalls = 0
    server.use(
      http.get('*/api/apps/:appId/webhooks', () => {
        webhookCalls += 1
        return problem(404, 'NOT_FOUND', 'The app was not found.')
      }),
    )
    const other = seedUser({ name: 'Grace' })
    signInAs({ systemRole: 'admin', name: 'Ada' })
    const app = seedApp({ name: 'Grace bot', ownerId: other.id })
    seedAppWebhook(app.id, { url: 'https://hooks.acme.test/secret' })
    const overview = await renderRoute(`/apps/${app.id}`)
    expect(await screen.findByRole('region', { name: 'Credentials and endpoints' })).toBeInTheDocument()
    await waitFor(() => {
      expect(screen.queryByText(/^Loading\b/)).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('link', { name: 'Manage webhooks' })).not.toBeInTheDocument()
    overview.unmount()

    const page = await renderRoute(`/apps/${app.id}/webhooks`)
    expect(await screen.findByText("Only the app's owner manages its webhooks")).toBeInTheDocument()
    expect(screen.queryByText('https://hooks.acme.test/secret')).not.toBeInTheDocument()
    expect(webhookCalls).toBe(0)
    page.unmount()

    const mine = ownerWithApp()
    await renderRoute(`/apps/${mine.id}`)
    const section = await screen.findByRole('region', { name: 'Webhooks' })
    expect(within(section).getByRole('link', { name: 'Manage webhooks' })).toHaveAttribute('href', `/apps/${mine.id}/webhooks`)
  })

})
