import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import { accessDb, seedGrant, seedPackSecrets, seedSecretValue } from '../../mocks/handlers/app-access'
import { seedApp } from '../../mocks/handlers/apps'
import { signInAs } from '../../mocks/handlers/auth'
import { problem } from '../../mocks/handlers/problem'
import { server } from '../../mocks/server'
import { axeViolations } from '../../test/axe'
import { renderRoute } from '../../test/render'

const VALUE = 'crm-secret-value-WXYZ'

type Secrets = Parameters<typeof seedPackSecrets>[1]

const crmToken = (hosts = ['api.acme.test']): Secrets[number] => ({
  name: 'CRM_TOKEN',
  description: 'Your CRM API token',
  providedBy: 'consumer',
  hosts,
})

/** App "Acme bot" with an active grant for acme-triage whose latest version declares `secrets`. */
async function openSecrets(secrets: Secrets, stored: (appId: string) => void = () => undefined) {
  signInAs({ systemRole: 'user' })
  const app = seedApp({ name: 'Acme bot' })
  seedGrant(app.id, { packId: 'p1', slug: 'acme-triage', title: 'Acme triage' })
  seedPackSecrets('acme-triage', secrets)
  stored(app.id)
  const utils = await renderRoute(`/apps/${app.id}/access`)
  const list = await screen.findByRole('list', { name: 'Secrets of Acme triage' })
  return { ...utils, app, list, user: userEvent.setup() }
}

describe('FR-523: an app’s own secret values', () => {
  it('FR523_listed: each secret shows its description, who provides it, its hosts and its state; a publisher secret isn’t listed', async () => {
    const { list, container } = await openSecrets([
      crmToken(),
      { name: 'GEO_KEY', description: null, providedBy: 'either', hosts: ['geo.example'] },
      { name: 'PUB_ONLY', description: null, providedBy: 'publisher', hosts: ['pub.example'] },
    ])
    const items = within(list).getAllByRole('listitem')
    expect(items).toHaveLength(2)
    expect(items[0]).toHaveTextContent('CRM_TOKEN')
    expect(items[0]).toHaveTextContent('Your CRM API token')
    expect(items[0]).toHaveTextContent('Required: your app must give its own value.')
    expect(items[0]).toHaveTextContent('Sent only to api.acme.test.')
    expect(items[0]).toHaveTextContent('Not set')
    expect(items[1]).toHaveTextContent('Optional: your value is used when you give one')
    expect(list).not.toHaveTextContent('PUB_ONLY')
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR523_set_value: Save waits for every host; the saved value shows as …last4 and is gone from the DOM, caches, URL and storage', async () => {
    const { list, user, queryClient, router } = await openSecrets([crmToken(['api.acme.test', 'hooks.acme.test'])])
    await user.click(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' }))
    const form = within(screen.getByRole('form', { name: 'Value of CRM_TOKEN' }))
    const field = form.getByLabelText('Value of CRM_TOKEN')
    expect(field).toHaveAttribute('type', 'password')
    await user.type(field, VALUE)
    const save = form.getByRole('button', { name: 'Save value' })
    expect(save).toBeDisabled()
    expect(form.getByText('Tick every host to save.')).toBeInTheDocument()
    await user.click(form.getByRole('checkbox', { name: 'api.acme.test' }))
    expect(save).toBeDisabled()
    await user.click(form.getByRole('checkbox', { name: 'hooks.acme.test' }))
    expect(save).toBeEnabled()
    await user.click(save)

    expect(await within(list).findByText('Set (…WXYZ)')).toBeInTheDocument()
    expect(accessDb.secretBodies).toEqual([{ value: VALUE, confirmHosts: ['api.acme.test', 'hooks.acme.test'] }])
    expect(screen.queryByRole('form', { name: 'Value of CRM_TOKEN' })).not.toBeInTheDocument()
    expect(document.body.innerHTML).not.toContain(VALUE)
    expect(JSON.stringify(queryClient.getQueryCache().getAll().map((q) => q.state.data))).not.toContain(VALUE)
    expect(JSON.stringify(queryClient.getMutationCache().getAll().map((m) => [m.state.variables, m.state.data]))).not.toContain(VALUE)
    expect(router.state.location.href).not.toContain(VALUE)
    for (const storage of [localStorage, sessionStorage]) {
      const stored = Array.from({ length: storage.length }, (_, i) => storage.getItem(storage.key(i) ?? '') ?? '')
      expect(stored.join(' ')).not.toContain(VALUE)
    }
    await waitFor(() => {
      expect(within(list).getByRole('button', { name: 'Replace value: CRM_TOKEN' })).toHaveFocus()
    })
  })

  it('FR523_value_cleared_on_reopen: replacing opens an empty field again', async () => {
    const { list, user } = await openSecrets([crmToken()], (appId) => {
      seedSecretValue(appId, 'acme-triage', 'CRM_TOKEN', 'old-value-1234', ['api.acme.test'])
    })
    expect(within(list).getByText('Set (…1234)')).toBeInTheDocument()
    await user.click(within(list).getByRole('button', { name: 'Replace value: CRM_TOKEN' }))
    const field = screen.getByLabelText('New value for CRM_TOKEN (optional)')
    expect(field).toHaveValue('')
    await user.type(field, 'typed-but-cancelled')
    await user.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(document.body.innerHTML).not.toContain('typed-but-cancelled')
    await user.click(within(list).getByRole('button', { name: 'Replace value: CRM_TOKEN' }))
    expect(screen.getByLabelText('New value for CRM_TOKEN (optional)')).toHaveValue('')
  })

  it('FR523_needs_confirming: a new host is named, and confirming with an empty value sends only the hosts', async () => {
    const { list, user } = await openSecrets([crmToken(['api.acme.test', 'hooks.acme.test'])], (appId) => {
      seedSecretValue(appId, 'acme-triage', 'CRM_TOKEN', 'stored-value-5678', ['api.acme.test'])
    })
    expect(within(list).getByText('Needs confirming', { selector: 'span *, span' })).toBeInTheDocument()
    expect(list).toHaveTextContent('The latest version also sends it to hooks.acme.test.')
    expect(await screen.findByText('Secrets needed')).toBeInTheDocument()
    await user.click(within(list).getByRole('button', { name: 'Confirm hosts: CRM_TOKEN' }))
    const form = within(screen.getByRole('form', { name: 'Value of CRM_TOKEN' }))
    expect(form.getByText('(new)')).toBeInTheDocument()
    await user.click(form.getByRole('checkbox', { name: 'api.acme.test' }))
    await user.click(form.getByRole('checkbox', { name: /hooks\.acme\.test/ }))
    await user.click(form.getByRole('button', { name: 'Save value' }))
    expect(await within(list).findByText('Set (…5678)')).toBeInTheDocument()
    expect(accessDb.secretBodies).toEqual([{ value: null, confirmHosts: ['api.acme.test', 'hooks.acme.test'] }])
    await waitFor(() => {
      expect(screen.queryByText('Secrets needed')).not.toBeInTheDocument()
    })
  })

  it('FR523_invalid_value: a value with non-ASCII text is refused before sending', async () => {
    const { list, user } = await openSecrets([crmToken()])
    await user.click(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' }))
    await user.type(screen.getByLabelText('Value of CRM_TOKEN', { selector: 'input' }), 'naïve-value-123')
    await user.click(screen.getByRole('checkbox', { name: 'api.acme.test' }))
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    expect(await screen.findByText(/Use only ASCII letters, digits and symbols/)).toBeInTheDocument()
    expect(accessDb.secretBodies).toEqual([])
  })

  it('FR523_min_length: a value under 8 characters is refused before sending, and focus moves to the field', async () => {
    const { list, user } = await openSecrets([crmToken()])
    await user.click(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' }))
    const field = screen.getByLabelText('Value of CRM_TOKEN', { selector: 'input' })
    expect(screen.getByText(/8 or more characters/)).toBeInTheDocument()
    await user.type(field, 'abc1234')
    await user.click(screen.getByRole('checkbox', { name: 'api.acme.test' }))
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    expect(await screen.findByText('Use at least 8 characters.')).toBeInTheDocument()
    await waitFor(() => {
      expect(field).toHaveFocus()
    })
    expect(accessDb.secretBodies).toEqual([])
  })

  it('FR523_server_value_error: a refused value from the API is shown beside the field, which takes focus', async () => {
    server.use(
      http.put('*/api/apps/:appId/access/:slug/secrets/:name', () =>
        problem(400, 'VALIDATION', 'The value is invalid.', { errors: { value: ['Use at least 8 characters.'] } }),
      ),
    )
    const { list, user } = await openSecrets([crmToken()])
    await user.click(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' }))
    const field = screen.getByLabelText('Value of CRM_TOKEN', { selector: 'input' })
    await user.type(field, 'long-enough-value')
    await user.click(screen.getByRole('checkbox', { name: 'api.acme.test' }))
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    expect(await screen.findByText('Use at least 8 characters.')).toBeInTheDocument()
    await waitFor(() => {
      expect(field).toHaveFocus()
    })
  })

  it('FR523_other_field_error: an error on another field (the secret became publisher-provided) is shown in the summary, which takes focus', async () => {
    server.use(
      http.put('*/api/apps/:appId/access/:slug/secrets/:name', () =>
        problem(400, 'VALIDATION', 'Invalid.', { errors: { name: ["The publisher provides 'CRM_TOKEN', so an app can't give its own value."] } }),
      ),
    )
    const { list, user } = await openSecrets([crmToken()])
    await user.click(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' }))
    await user.type(screen.getByLabelText('Value of CRM_TOKEN', { selector: 'input' }), 'long-enough-value')
    await user.click(screen.getByRole('checkbox', { name: 'api.acme.test' }))
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("We couldn't save CRM_TOKEN")
    expect(alert).toHaveTextContent("The publisher provides 'CRM_TOKEN', so an app can't give its own value. Reload the page to see the latest.")
    await waitFor(() => {
      expect(alert.parentElement).toHaveFocus()
    })
  })

  it('FR523_remove_confirms: removing a value asks first; then the secret is Not set and focus moves to Give a value', async () => {
    const { app, list, user } = await openSecrets([crmToken()], (appId) => {
      seedSecretValue(appId, 'acme-triage', 'CRM_TOKEN', 'stored-value-5678', ['api.acme.test'])
    })
    await user.click(within(list).getByRole('button', { name: 'Remove the value of CRM_TOKEN' }))
    let dialog = await screen.findByRole('alertdialog', { name: 'Remove the value of CRM_TOKEN?' })
    expect(dialog).toHaveTextContent('Runs of Acme triage are refused until you give a new value.')
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(accessDb.values.has(`${app.id}|acme-triage|CRM_TOKEN`)).toBe(true)

    await user.click(within(list).getByRole('button', { name: 'Remove the value of CRM_TOKEN' }))
    dialog = await screen.findByRole('alertdialog', { name: 'Remove the value of CRM_TOKEN?' })
    await user.click(within(dialog).getByRole('button', { name: 'Remove value' }))
    expect(await within(list).findByText('Not set')).toBeInTheDocument()
    expect(accessDb.values.has(`${app.id}|acme-triage|CRM_TOKEN`)).toBe(false)
    await waitFor(() => {
      expect(within(list).getByRole('button', { name: 'Give a value: CRM_TOKEN' })).toHaveFocus()
    })
  })
})
