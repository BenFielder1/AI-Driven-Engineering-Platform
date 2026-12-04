import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { ApiError, toolTestErrorMessage, toolTestOutcomeMessage } from '../../../lib/errors'
import { fixtures, userPacksDb } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

const lookup = () => fixtures.tool('crm-lookup', { title: 'CRM lookup' })
const token = () => fixtures.secret('CRM_TOKEN')
const testPath = (projectId: string, key: string) => `/api/engine-projects/${projectId}/pack/tools/${key}/test`

async function openTool(key: string, content: Parameters<typeof userPackMemberOf>[1], role: 'contributor' | 'owner' = 'contributor') {
  const { project } = userPackMemberOf(role, content)
  const opened = await openEngine(`/engine/${project.id}/tools/${key}`)
  const panel = await screen.findByRole('region', { name: 'Test call' })
  return { ...opened, project, panel }
}

describe('FR-457: test a tool', () => {
  it('FR457_result: a test shows the status, duration and redacted body, and the request with its secrets redacted', async () => {
    const { user, project, panel } = await openTool('crm-lookup', { tools: [lookup()], secrets: [token()] })
    await user.type(within(panel).getByLabelText('Id'), 'A 1')
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    expect(await within(panel).findByText('142 ms')).toBeInTheDocument()
    expect(within(panel).getByText('200')).toBeInTheDocument()
    expect(within(panel).getByLabelText('Response body')).toHaveTextContent('{"id":"A1","name":"Ada","token":"[redacted]"}')
    expect(within(panel).getByText('GET https://api.acme.test/customers/A%201')).toBeInTheDocument()
    expect(within(within(panel).getByRole('list', { name: 'Request headers' })).getByText('Authorization: [redacted]')).toBeInTheDocument()
    expect(requestsTo('POST', testPath(project.id, 'crm-lookup'))[0]?.body).toEqual({ arguments: { id: 'A 1' }, confirm: false })
  })

  it('FR457_required_arguments: a required argument left empty stops the test before it is sent', async () => {
    const { user, project, panel } = await openTool('crm-lookup', { tools: [lookup()], secrets: [token()] })
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    await waitFor(() => {
      expect(within(panel).getByLabelText('Id')).toHaveAttribute('aria-invalid', 'true')
    })
    expect(requestsTo('POST', testPath(project.id, 'crm-lookup'))).toHaveLength(0)
  })

  it('FR457_destructive_confirm: a destructive tool asks first; cancelling sends nothing, confirming sends confirm: true', async () => {
    const remove = fixtures.tool('delete-order', {
      title: 'Delete order',
      method: 'DELETE',
      url: 'https://api.acme.test/orders/{id}',
      tier: 'destructive',
      headers: {},
      secretNames: [],
    })
    const { user, project, panel } = await openTool('delete-order', { tools: [remove] })
    expect(within(panel).getByText(/This tool is destructive/)).toBeInTheDocument()
    await user.type(within(panel).getByLabelText('Id'), '7')
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Run a real DELETE call?' })
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(requestsTo('POST', testPath(project.id, 'delete-order'))).toHaveLength(0)

    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Run the test' }))
    expect(await within(panel).findByText('142 ms')).toBeInTheDocument()
    expect(requestsTo('POST', testPath(project.id, 'delete-order'))[0]?.body).toEqual({ arguments: { id: '7' }, confirm: true })
  })

  it('FR457_rate_limited: the eleventh test in a minute gets 429 RATE_LIMITED, with the wait', async () => {
    const { user, project, panel } = await openTool('crm-lookup', { tools: [lookup()], secrets: [token()] })
    for (let i = 0; i < 10; i++) {
      userPacksDb.toolTests.push({ projectId: project.id, key: 'crm-lookup', body: { arguments: {}, confirm: false } })
    }
    await user.type(within(panel).getByLabelText('Id'), 'A1')
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    expect(await within(panel).findByText('You can run 10 tool tests a minute. Wait 42 seconds, then test again.')).toBeInTheDocument()
  })

  it('FR457_blocked: a call to an address that is not allowed gets 400 TOOL_CALL_BLOCKED copy', async () => {
    const internal = fixtures.tool('internal', { title: 'Internal', url: 'https://internal.acme.test/', inputSchema: { type: 'object', properties: {} }, headers: {}, secretNames: [] })
    const { user, panel } = await openTool('internal', { tools: [internal] })
    expect(within(panel).getByText('This tool takes no arguments.')).toBeInTheDocument()
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    expect(await within(panel).findByText("The tool tried to call an address that isn't allowed.")).toBeInTheDocument()
  })

  it('FR455_test_secret_required: a secret with no value, or a host not confirmed for it, gets 409 SECRET_REQUIRED copy', async () => {
    const copy = "A secret this tool sends has no value, or isn't confirmed for this tool's host. An Owner can set it or confirm the host under Pack secrets on the Tools page."
    const unset = await openTool('crm-lookup', { tools: [lookup()] })
    await unset.user.type(within(unset.panel).getByLabelText('Id'), 'A1')
    await unset.user.click(within(unset.panel).getByRole('button', { name: 'Run test' }))
    expect(await within(unset.panel).findByText(copy)).toBeInTheDocument()

    cleanup()
    const other = await openTool('crm-lookup', { tools: [lookup()], secrets: [fixtures.secret('CRM_TOKEN', { confirmedHosts: ['hooks.acme.test'] })] })
    await other.user.type(within(other.panel).getByLabelText('Id'), 'A1')
    await other.user.click(within(other.panel).getByRole('button', { name: 'Run test' }))
    expect(await within(other.panel).findByText(copy)).toBeInTheDocument()
    expect(within(other.panel).queryByText('142 ms')).not.toBeInTheDocument()
  })

  it('FR457_non_2xx: a 404 answer is a result, not a failure, with its truncation noted', async () => {
    const { user, panel } = await openTool('crm-lookup', { tools: [lookup()], secrets: [token()] })
    userPacksDb.toolAnswers['crm-lookup'] = { status: 404, body: 'x'.repeat(4000), truncated: true, contentType: 'text/plain' }
    await user.type(within(panel).getByLabelText('Id'), 'A1')
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    expect(await within(panel).findByText('404')).toBeInTheDocument()
    expect(within(panel).getByText('Response body (first 4,000 characters)')).toBeInTheDocument()
  })

  it('FR457_a11y: the panel with a result has no axe violations', async () => {
    const { user, container, panel } = await openTool('crm-lookup', { tools: [lookup()], secrets: [token()] })
    await user.type(within(panel).getByLabelText('Id'), 'A1')
    await user.click(within(panel).getByRole('button', { name: 'Run test' }))
    await within(panel).findByText('142 ms')
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-457: tool test copy', () => {
  it('FR457_copy: RATE_LIMITED without Retry-After, blocked calls and failed-call codes', () => {
    expect(toolTestErrorMessage(new ApiError({ status: 429, errorCode: 'RATE_LIMITED' }))).toBe('You can run 10 tool tests a minute. Wait a minute, then test again.')
    expect(toolTestErrorMessage(new ApiError({ status: 400, errorCode: 'TOOL_CALL_BLOCKED' }))).toBe("The tool tried to call an address that isn't allowed.")
    expect(toolTestOutcomeMessage('TIMEOUT', null)).toBe("The tool's host didn't answer within 10 seconds.")
    expect(toolTestOutcomeMessage('SOMETHING_NEW', 'Raw message.')).toBe('Raw message.')
  })
})
