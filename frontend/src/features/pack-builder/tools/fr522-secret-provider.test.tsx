import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

const lookup = () => fixtures.tool('crm-lookup', { title: 'CRM lookup' })
const token = () => fixtures.secret('CRM_TOKEN', { description: 'The CRM API token' })
const secrets = () => screen.findByRole('list', { name: 'Pack secrets' })

describe('FR-522: who provides a secret', () => {
  it('FR522_set_consumer: an Owner sets a secret to consumer on the Tools page; the request carries it', async () => {
    const { project, pack } = userPackMemberOf('owner', { tools: [lookup()], secrets: [token()] })
    const { user } = await openEngine(`/engine/${project.id}/tools`)
    const list = await secrets()
    expect(within(list).getByText('Publisher')).toBeInTheDocument()
    const opener = within(list).getByRole('button', { name: 'Change who provides CRM_TOKEN' })
    await user.click(opener)
    const form = screen.getByRole('form', { name: 'Who provides CRM_TOKEN' })
    expect(within(form).getByLabelText('Publisher')).toBeChecked()
    await user.click(within(form).getByLabelText('Consumer'))
    await user.click(within(form).getByRole('button', { name: 'Save' }))
    expect(await within(list).findByText('Consumer')).toBeInTheDocument()
    expect(requestsTo('PATCH', `/api/engine-projects/${project.id}/pack/secrets/CRM_TOKEN`)[0]?.body).toEqual({
      description: 'The CRM API token',
      providedBy: 'consumer',
    })
    expect(pack.secrets[0]?.providedBy).toBe('consumer')
    await waitFor(() => { expect(within(list).getByRole('button', { name: 'Change who provides CRM_TOKEN' })).toHaveFocus() })
  })

  it('FR522_base_conflict: a data source’s base secret set to consumer is refused (409) inline, naming the data source', async () => {
    const member = userPackMemberOf('owner', {
      secrets: [fixtures.secret('MARKET_URL')],
      rules: [fixtures.rule('prices', { type: 'fetch', definition: { base: 'secret("MARKET_URL")' } })],
    })
    const { user } = await openEngine(`/engine/${member.project.id}/rules`)
    const list = await secrets()
    await user.click(within(list).getByRole('button', { name: 'Change who provides MARKET_URL' }))
    const form = screen.getByRole('form', { name: 'Who provides MARKET_URL' })
    await user.click(within(form).getByLabelText('Either'))
    await user.click(within(form).getByRole('button', { name: 'Save' }))
    expect(await within(form).findByRole('alert')).toHaveTextContent('MARKET_URL is the base address of prices, so only the publisher can provide it.')
    expect(member.pack.secrets[0]?.providedBy).toBe('publisher')
  })

  it('FR522_contributor: a Contributor sees who provides each secret but can’t change it', async () => {
    const member = userPackMemberOf('contributor', { tools: [lookup()], secrets: [fixtures.secret('CRM_TOKEN', { providedBy: 'either' })] })
    await openEngine(`/engine/${member.project.id}/tools`)
    const list = await secrets()
    expect(within(list).getByText('Either')).toBeInTheDocument()
    expect(within(list).queryByRole('button', { name: /Change who provides/ })).not.toBeInTheDocument()
  })

  it('FR522_publish_page: the Publish page lists the secrets with who provides them', async () => {
    const member = userPackMemberOf('owner', { tools: [lookup()], secrets: [token()] })
    await openEngine(`/engine/${member.project.id}/publish`)
    const list = await screen.findByRole('list', { name: 'Secrets and who provides them' })
    expect(within(list).getByText('CRM_TOKEN')).toBeInTheDocument()
    expect(within(list).getByRole('button', { name: 'Change who provides CRM_TOKEN' })).toBeInTheDocument()
  })
})
