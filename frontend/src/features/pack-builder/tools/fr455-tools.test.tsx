import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { fixtures, nextVersion, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { currentHref } from '../../../test/render'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { headerProblems, minimumTier, secretNamesIn, tierAllowed, urlProblem } from './tool-model'

const lookup = () => fixtures.tool('crm-lookup', { title: 'CRM lookup' })
const token = () => fixtures.secret('CRM_TOKEN', { description: 'The CRM API token' })
const writerWith = (tools: string[]) => fixtures.agent('writer', { title: 'Writer', tools })

describe('FR-455: HTTP tools', () => {
  it('FR455_list: lists the tools with method, tier and the agents that may call them, then the pack secrets', async () => {
    const { project } = userPackMemberOf('contributor', { tools: [lookup()], secrets: [token()], agents: [writerWith(['crm-lookup'])] })
    await openEngine(`/engine/${project.id}/tools`)
    expect(await screen.findByRole('heading', { level: 2, name: 'Tools' })).toBeInTheDocument()
    const list = await screen.findByRole('list', { name: 'Tools' })
    expect(within(list).getByRole('link', { name: 'CRM lookup' })).toHaveAttribute('href', `/engine/${project.id}/tools/crm-lookup`)
    expect(list).toHaveTextContent('GET · Read · used by writer')
    expect(screen.getByRole('link', { name: 'New tool' })).toHaveAttribute('href', `/engine/${project.id}/tools?new=1`)
    expect(screen.getByRole('button', { name: 'Upload a tool' })).toBeInTheDocument()
    const secrets = await screen.findByRole('list', { name: 'Pack secrets' })
    expect(within(secrets).getByText('CRM_TOKEN')).toBeInTheDocument()
    expect(within(secrets).getByText('Value set')).toBeInTheDocument()
    expect(within(secrets).getByText('Used by crm-lookup.')).toBeInTheDocument()
    // A Contributor isn't an Owner: no last 4 characters and no secret controls.
    expect(screen.queryByText(/Ends in/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Replace the value|Set a value|Remove CRM_TOKEN|Add a secret/ })).not.toBeInTheDocument()
    expect(document.title).toBe('Tools · Triage desk · Tevrin')
  })

  it('FR455_viewer: a Viewer sees no secret values or controls, a read-only editor and no test call', async () => {
    const { project } = userPackMemberOf('viewer', { tools: [lookup()], secrets: [token()] })
    await openEngine(`/engine/${project.id}/tools`)
    await screen.findByRole('list', { name: 'Pack secrets' })
    expect(screen.getByText(/Only project Owners set, replace or remove them/)).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'New tool' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Upload a tool' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /value|Remove|Add a secret/ })).not.toBeInTheDocument()
    expect(screen.queryByText(/Ends in|f9k2/)).not.toBeInTheDocument()
    expect(document.querySelector('input[type="password"]')).toBeNull()

    cleanup()
    await openEngine(`/engine/${project.id}/tools/crm-lookup`)
    expect(await screen.findByLabelText('URL template')).toHaveAttribute('readonly')
    expect(screen.getByLabelText('Description')).toHaveAttribute('readonly')
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Add a header' })).not.toBeInTheDocument()
    expect(screen.getByText('Contributors and Owners can test a tool.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Run test' })).not.toBeInTheDocument()
  })

  it('FR455_secret_write_only: an Owner replaces a value; it is sent once, never rendered back, and only its last 4 show', async () => {
    const { project, pack } = userPackMemberOf('owner', { tools: [lookup()], secrets: [token()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    expect(await screen.findByText('Ends in …f9k2')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Replace the value of CRM_TOKEN' }))
    const field = screen.getByLabelText('New value for CRM_TOKEN')
    expect(field).toHaveAttribute('type', 'password')
    expect(field).toHaveValue('')
    await user.type(field, 'sk-live-9f8e7d6c-abcd')
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    expect(await screen.findByText('Ends in …abcd')).toBeInTheDocument()
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/secrets/CRM_TOKEN`)[0]?.body).toMatchObject({ value: 'sk-live-9f8e7d6c-abcd' })
    expect(screen.queryByDisplayValue('sk-live-9f8e7d6c-abcd')).not.toBeInTheDocument()
    expect(document.body.textContent).not.toContain('sk-live-9f8e7d6c')
    // The mocks, like the API, keep no value.
    expect(JSON.stringify(pack.secrets)).not.toContain('sk-live')
  })

  it('FR455_missing_secret: a name a tool uses with no value is a warning on the list and the editor; an Owner adds it', async () => {
    const { project } = userPackMemberOf('owner', { tools: [lookup()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    const warning = await screen.findByText('Missing values')
    expect(warning.parentElement).toHaveTextContent('A secret your tools use has no value: CRM_TOKEN. Set them below.')
    expect(within(screen.getByRole('list', { name: 'Pack secrets' })).getByText('No value')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Set a value for CRM_TOKEN' }))
    await user.type(screen.getByLabelText('New value for CRM_TOKEN'), 'tok-1234')
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    await waitFor(() => {
      expect(screen.queryByText('Missing values')).not.toBeInTheDocument()
    })

    cleanup()
    const other = userPackMemberOf('contributor', { tools: [lookup()] })
    await openEngine(`/engine/${other.project.id}/tools/crm-lookup`)
    expect(await screen.findByText('Missing secret values')).toBeInTheDocument()
  })

  it('FR455_unconfirmed_host: a host a tool calls that is not confirmed is a warning; an Owner confirms it, then can remove it', async () => {
    const elsewhere = () => fixtures.secret('CRM_TOKEN', { confirmedHosts: ['hooks.acme.test'] })
    const { project, pack } = userPackMemberOf('owner', { tools: [lookup()], secrets: [elsewhere()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    const secrets = await screen.findByRole('list', { name: 'Pack secrets' })
    expect(within(secrets).getByText(/until an Owner confirms it/)).toHaveTextContent('Not sent to api.acme.test until an Owner confirms it, so calls there fail.')
    expect(within(within(secrets).getByRole('list', { name: 'Confirmed hosts of CRM_TOKEN' })).getByText('hooks.acme.test')).toBeInTheDocument()
    await user.click(within(secrets).getByRole('button', { name: 'Confirm api.acme.test for CRM_TOKEN' }))
    await waitFor(() => {
      expect(within(screen.getByRole('list', { name: 'Pack secrets' })).queryByText(/until an Owner confirms it/)).not.toBeInTheDocument()
    })
    expect(requestsTo('PATCH', `/api/engine-projects/${project.id}/pack/secrets/CRM_TOKEN`)[0]?.body).toMatchObject({
      confirmedHosts: ['hooks.acme.test', 'api.acme.test'],
    })
    expect(pack.secrets[0]?.confirmedHosts).toEqual(['api.acme.test', 'hooks.acme.test'])

    await user.click(screen.getByRole('button', { name: 'Stop sending CRM_TOKEN to hooks.acme.test' }))
    await waitFor(() => {
      expect(pack.secrets[0]?.confirmedHosts).toEqual(['api.acme.test'])
    })
  })

  it('FR455_unconfirmed_host_contributor: a Contributor sees the warning but no Confirm or Remove host control', async () => {
    const { project } = userPackMemberOf('contributor', { tools: [lookup()], secrets: [fixtures.secret('CRM_TOKEN', { confirmedHosts: ['hooks.acme.test'] })] })
    await openEngine(`/engine/${project.id}/tools`)
    expect(await screen.findByText(/Not sent to/)).toHaveTextContent('Not sent to api.acme.test until an Owner confirms it')
    expect(screen.queryByRole('button', { name: /^Confirm|Stop sending/ })).not.toBeInTheDocument()
  })

  it('FR455_value_confirms_hosts: setting a value confirms the hosts of the tools that use it', async () => {
    const { project, pack } = userPackMemberOf('owner', { tools: [lookup()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    await user.click(await screen.findByRole('button', { name: 'Set a value for CRM_TOKEN' }))
    await user.type(screen.getByLabelText('New value for CRM_TOKEN'), 'tok-1234')
    await user.click(screen.getByRole('button', { name: 'Save value' }))
    expect(await screen.findByRole('list', { name: 'Confirmed hosts of CRM_TOKEN' })).toHaveTextContent('api.acme.test')
    expect(pack.secrets[0]?.confirmedHosts).toEqual(['api.acme.test'])
  })

  it('FR455_add_secret: an Owner adds a named secret; a bad name is refused before sending', async () => {
    const { project } = userPackMemberOf('owner')
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    await user.click(await screen.findByRole('button', { name: 'Add a secret' }))
    await user.type(screen.getByLabelText('Name'), '9 bad')
    await user.type(screen.getByLabelText('Value'), 'v-5678')
    await user.click(screen.getByRole('button', { name: 'Add secret' }))
    expect(screen.getByText('Use 1–64 letters, digits and underscores, starting with a letter or underscore.')).toBeInTheDocument()
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/secrets/9 bad`)).toHaveLength(0)
    await user.clear(screen.getByLabelText('Name'))
    await user.type(screen.getByLabelText('Name'), 'SHOP_KEY')
    await user.click(screen.getByRole('button', { name: 'Add secret' }))
    expect(await within(await screen.findByRole('list', { name: 'Pack secrets' })).findByText('SHOP_KEY')).toBeInTheDocument()
    expect(screen.getByText('Ends in …5678')).toBeInTheDocument()
  })

  it('FR455_remove_secret: an Owner removes a secret after confirming', async () => {
    const { project, pack } = userPackMemberOf('owner', { secrets: [token()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    await user.click(await screen.findByRole('button', { name: 'Remove CRM_TOKEN' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Remove' }))
    expect(await screen.findByText('This pack has no secrets yet.')).toBeInTheDocument()
    expect(pack.secrets).toEqual([])
  })

  it('FR455_create: a new tool takes its tier from the method, inserts a secret into a header and opens its editor', async () => {
    const { project } = userPackMemberOf('contributor', { secrets: [token()] })
    const { user, router } = await openEngine(`/engine/${project.id}/tools?new=1`)
    expect(await screen.findByRole('heading', { level: 2, name: 'New tool' })).toBeInTheDocument()
    await user.type(screen.getByLabelText('Key'), 'open-ticket')
    await user.type(screen.getByLabelText('Title'), 'Open ticket')
    await user.type(screen.getByLabelText('Description'), 'Opens a support ticket.')
    await user.selectOptions(screen.getByLabelText('Method'), 'POST')
    expect(screen.getByRole('radio', { name: 'Write' })).toBeChecked()
    expect(screen.getByRole('radio', { name: 'Read' })).toBeDisabled()
    await user.type(screen.getByLabelText('URL template'), 'http://api.acme.test/tickets')
    await user.click(screen.getByRole('button', { name: 'Add a header' }))
    await user.type(screen.getByLabelText('Name of header 1'), 'Authorization')
    await user.type(screen.getByLabelText('Value of Authorization'), 'Bearer ')
    await user.click(await screen.findByRole('button', { name: 'Insert CRM_TOKEN into Authorization' }))
    expect(screen.getByLabelText('Value of Authorization')).toHaveValue('Bearer {{secret.CRM_TOKEN}}')
    await user.click(screen.getByRole('button', { name: 'Create tool' }))
    expect(await screen.findByRole('link', { name: 'Use an https:// URL.' })).toHaveAttribute('href', '#tool-url')
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/tools`)).toHaveLength(0)

    await user.clear(screen.getByLabelText('URL template'))
    await user.type(screen.getByLabelText('URL template'), 'https://api.acme.test/tickets')
    await user.click(screen.getByRole('button', { name: 'Create tool' }))
    await waitFor(() => {
      expect(currentHref(router)).toBe(`/engine/${project.id}/tools/open-ticket`)
    })
    expect(requestsTo('POST', `/api/engine-projects/${project.id}/pack/tools`)[0]?.body).toMatchObject({
      key: 'open-ticket',
      method: 'POST',
      tier: 'write',
      url: 'https://api.acme.test/tickets',
      headers: { Authorization: 'Bearer {{secret.CRM_TOKEN}}' },
    })
  })

  it('FR455_url_placeholder: a URL placeholder that names no input field is refused under the URL', async () => {
    const { project } = userPackMemberOf('contributor', { tools: [lookup()] })
    const { user } = await openEngine(`/engine/${project.id}/tools/crm-lookup`)
    await user.type(await screen.findByLabelText('URL template'), '/{{nope}')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText("{nope} isn't a text, number or yes/no field of the input schema.", { selector: 'p' })).toBeInTheDocument()
  })

  it('FR455_conflict: a stale save offers Reload', async () => {
    const { project, pack } = userPackMemberOf('contributor', { tools: [lookup()] })
    const { user } = await openEngine(`/engine/${project.id}/tools/crm-lookup`)
    await screen.findByLabelText('Title')
    pack.tools = [{ ...lookup(), title: 'Renamed lookup', version: nextVersion() }]
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this tool')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(screen.getByLabelText('Title')).toHaveValue('Renamed lookup')
    })
  })

  it('FR455_used_by_and_delete: the editor names the agents; a tool an agent may call cannot be deleted; an unused one can', async () => {
    const { project, pack } = userPackMemberOf('owner', { tools: [lookup(), fixtures.tool('spare', { title: 'Spare' })], agents: [writerWith(['crm-lookup'])] })
    const { user } = await openEngine(`/engine/${project.id}/tools/crm-lookup`)
    const usedBy = await screen.findByRole('list', { name: 'Agents that may call it' })
    expect(within(usedBy).getByRole('link', { name: 'writer' })).toHaveAttribute('href', `/engine/${project.id}/agents/writer`)
    await user.click(screen.getByRole('button', { name: 'Delete' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    expect(await screen.findByText('crm-lookup is used by agent writer. Remove it there first.')).toBeInTheDocument()

    cleanup()
    const second = await openEngine(`/engine/${project.id}/tools/spare`)
    await second.user.click(await screen.findByRole('button', { name: 'Delete' }))
    await second.user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    await waitFor(() => {
      expect(currentHref(second.router)).toBe(`/engine/${project.id}/tools`)
    })
    expect(pack.tools.map((t) => t.key)).toEqual(['crm-lookup'])
  })

  it('FR455_a11y: the list with secrets and the editor have no axe violations', async () => {
    const { project } = userPackMemberOf('owner', { tools: [lookup()], secrets: [token()] })
    const list = await openEngine(`/engine/${project.id}/tools`)
    await screen.findByRole('list', { name: 'Pack secrets' })
    expect(await axeViolations(list.container)).toEqual([])
    cleanup()
    const editor = await openEngine(`/engine/${project.id}/tools/crm-lookup`)
    await screen.findByLabelText('URL template')
    await screen.findByRole('button', { name: 'Insert CRM_TOKEN into Authorization' })
    expect(await axeViolations(editor.container)).toEqual([])
  })
})

describe('FR-453, FR-455: an agent’s tools', () => {
  it('FR453_agent_tools: the agent editor lists the pack tools; choosing one saves it in the agent', async () => {
    const { project } = userPackMemberOf('contributor', { agents: [writerWith([])], tools: [lookup()] })
    const { user } = await openEngine(`/engine/${project.id}/agents/writer`)
    const tools = await screen.findByRole('group', { name: 'Tools' })
    await user.click(await within(tools).findByRole('checkbox', { name: /CRM lookup/ }))
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)).toHaveLength(1)
    })
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/agents/writer`)[0]?.body).toMatchObject({ tools: ['crm-lookup'] })
    expect(userPacksDb.packs[0]?.agents[0]?.tools).toEqual(['crm-lookup'])
  })
})

describe('FR-455: the §4.107 rules the editor checks', () => {
  it('FR455_tiers: the method sets the minimum; the author may raise it', () => {
    expect([minimumTier('GET'), minimumTier('PATCH'), minimumTier('DELETE')]).toEqual(['read', 'write', 'destructive'])
    expect(tierAllowed('GET', 'destructive')).toBe(true)
    expect(tierAllowed('DELETE', 'read')).toBe(false)
  })

  it('FR455_urls: https to a fixed host on 443, placeholders naming scalar input fields', () => {
    const schema = { type: 'object', properties: { id: { type: 'string' }, expand: { type: 'boolean' }, tags: { type: 'array' } } }
    expect(urlProblem('https://api.acme.test/orders/{id}?expand={expand}', schema)).toBeNull()
    expect(urlProblem('http://api.acme.test/', schema)).toBe('Use an https:// URL.')
    expect(urlProblem('https://{host}/x', schema)).toBe('The host is fixed: placeholders go in the path or query only.')
    expect(urlProblem('https://api.acme.test:8443/', schema)).toBe('Only port 443 is allowed.')
    expect(urlProblem('https://api.acme.test/{tags}', schema)).toBe("{tags} isn't a text, number or yes/no field of the input schema.")
  })

  it('FR455_headers: reserved and repeated names are refused; secret names are read from values', () => {
    const rows = [
      { name: 'Host', value: 'x' },
      { name: 'Proxy-Authorization', value: 'x' },
      { name: 'X-Key', value: '{{secret.A}} {{secret.B}}' },
      { name: 'x-key', value: '{{secret.A}}' },
    ]
    expect([...headerProblems(rows)]).toEqual([
      [0, 'Host is set by Tevrin and can’t be set here.'],
      [1, 'Proxy-Authorization is set by Tevrin and can’t be set here.'],
      [3, 'x-key is listed twice.'],
    ])
    expect(secretNamesIn(rows.map((r) => r.value))).toEqual(['A', 'B'])
  })
})
