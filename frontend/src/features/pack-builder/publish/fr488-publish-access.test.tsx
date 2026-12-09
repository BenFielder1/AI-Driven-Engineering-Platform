import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it, onTestFinished } from 'vitest'

import type { Schemas } from '../../../api/client'
import { accessDb, seedGrant } from '../../../mocks/handlers/app-access'
import { seedPublishing } from '../../../mocks/handlers/marketplace'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import { server } from '../../../mocks/server'
import { axeViolations } from '../../../test/axe'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'

/** The keys of PackAccessAppDto: the whole of what the Publish page learns about an app (FR-488). */
const PUBLISHER_VIEW_KEYS = ['appId', 'appName', 'changedAt', 'grantedAt', 'ownerName', 'runsLast30Days', 'state'] satisfies (keyof Schemas['PackAccessAppDto'])[]

/** Every JSON body the mock API answered while the test runs, by request path. */
function responseBodies() {
  const bodies: { path: string; body: Promise<unknown> }[] = []
  const record = ({ request, response }: { request: Request; response: Response }) => {
    if ((response.headers.get('content-type') ?? '').includes('json')) {
      bodies.push({ path: new URL(request.url).pathname, body: response.clone().json() as Promise<unknown> })
    }
  }
  server.events.on('response:mocked', record)
  onTestFinished(() => {
    server.events.removeListener('response:mocked', record)
  })
  return bodies
}

/** Every key anywhere in a JSON value. */
function keysOf(value: unknown, into = new Set<string>()): Set<string> {
  if (Array.isArray(value)) {
    value.forEach((v) => keysOf(v, into))
  } else if (typeof value === 'object' && value !== null) {
    for (const [k, v] of Object.entries(value)) {
      into.add(k)
      keysOf(v, into)
    }
  }
  return into
}

/** A published user pack (acme-triage) with apps that have grants, on its Publish page as `role`. */
async function openPublishAccess(role: 'owner' | 'contributor' | 'viewer' = 'owner') {
  const member = userPackMemberOf(role, { pipelines: [fixtures.pipeline('triage', { title: 'Triage a ticket' })] })
  member.pack.slug = 'acme-triage'
  seedPublishing(member.pack, (state) => {
    state.versions = [
      { id: 'v1', version: '1.2.0', state: 'published', contentHash: 'sha256:1', notes: null, publishedBy: null, publishedByName: 'Ana', publishedAt: '2026-12-01T10:00:00Z' },
    ]
    state.publishedAt = member.pack.version
    state.listing = { ...state.listing, slug: 'acme-triage', exists: true, status: 'listed', version: 3, latestVersion: '1.2.0' }
  })
  const pack = { packId: member.pack.id, slug: 'acme-triage' }
  seedGrant('app-beta', pack, {
    appName: 'Beta bot',
    ownerName: 'Bo Beta',
    grantedAt: '2026-12-02T10:00:00Z',
    changedAt: '2026-12-06T10:00:00Z',
    runsLast30Days: [
      { version: '1.2.0', runs: 3 },
      { version: '1.1.0', runs: 1 },
    ],
  })
  seedGrant('app-gamma', pack, { appName: 'Gamma tool', ownerName: null, state: 'blocked', changedAt: '2026-12-05T10:00:00Z' })
  seedGrant('app-delta', pack, { appName: 'Delta app', ownerName: 'Di Delta', state: 'revoked', changedAt: '2026-12-04T10:00:00Z' })
  const bodies = responseBodies()
  const utils = await openEngine(`/engine/${member.project.id}/publish`)
  await screen.findByRole('heading', { level: 2, name: 'Publish' })
  await screen.findByRole('region', { name: 'Versions' })
  return { ...member, ...utils, bodies }
}

const appsList = () => screen.findByRole('list', { name: 'Apps with access' })
const rowOf = async (name: string) => {
  const row = within(await appsList()).getByText(name).closest('li')
  if (!row) throw new Error(`no row for ${name}`)
  return within(row)
}

describe('FR-488: the publisher’s view of apps with access', () => {
  it('FR488_apps_with_access: an Owner sees each app’s name, owner, granted date, state and 30-day runs per version', async () => {
    const { container } = await openPublishAccess()
    const beta = await rowOf('Beta bot')
    expect(beta.getByText('Active')).toBeInTheDocument()
    expect(beta.getByText(/Owner Bo Beta · Granted/)).toBeInTheDocument()
    expect(beta.getByText('Runs in the last 30 days: 1.2.0: 3 runs · 1.1.0: 1 run')).toBeInTheDocument()
    expect(beta.getByRole('button', { name: 'Block Beta bot' })).toBeInTheDocument()
    const gamma = await rowOf('Gamma tool')
    expect(gamma.getByText('Blocked')).toBeInTheDocument()
    expect(gamma.getByText(/Owner a deleted account/)).toBeInTheDocument()
    expect(gamma.getByText('No runs in the last 30 days.')).toBeInTheDocument()
    expect(gamma.getByRole('button', { name: 'Unblock Gamma tool' })).toBeInTheDocument()
    const delta = await rowOf('Delta app')
    expect(delta.getByText('Revoked')).toBeInTheDocument()
    expect(delta.queryByRole('button')).not.toBeInTheDocument()
    expect(await axeViolations(container)).toEqual([])
  })

  it('FR488_no_run_content: nothing the Publish page loads carries a run id, input, subject or secret value', async () => {
    const { bodies, project } = await openPublishAccess()
    await appsList()
    const loaded = await Promise.all(bodies.map(async (b) => ({ path: b.path, body: await b.body })))
    const access = loaded.find((b) => b.path === `/api/engine-projects/${project.id}/pack/access`)
    expect(access, 'the page loads the apps with access').toBeDefined()
    const apps = access?.body as Record<string, unknown>[]
    expect(apps).toHaveLength(3)
    for (const app of apps) {
      expect(Object.keys(app).sort()).toEqual(PUBLISHER_VIEW_KEYS.toSorted())
      for (const count of app.runsLast30Days as Record<string, unknown>[]) {
        expect(Object.keys(count).sort()).toEqual(['runs', 'version'])
        expect(typeof count.runs).toBe('number')
      }
    }
    // No response at all names a consumer's run, subject, input values, client id or secret value. (A listing's
    // `inputs` are the pipeline's declared input schemas, not a consumer's inputs, so they aren't matched here.)
    for (const { path, body } of loaded) {
      const keys = [...keysOf(body)]
      expect(keys.filter((k) => /^(runId|runIds|subject|subjects|subjectKey|inputValues|clientId|value)$/i.test(k)), path).toEqual([])
    }
  })

  it('FR487_block_unblock: Block is confirmed and ends access; Unblock leaves the grant removed; focus stays on the button', async () => {
    const { user } = await openPublishAccess()
    const beta = await rowOf('Beta bot')
    await user.click(beta.getByRole('button', { name: 'Block Beta bot' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Block Beta bot?' })
    expect(dialog).toHaveTextContent('Its access ends at once')
    await user.click(within(dialog).getByRole('button', { name: 'Block app' }))
    expect(await beta.findByText('Blocked')).toBeInTheDocument()
    expect(accessDb.grants.find((g) => g.appId === 'app-beta')?.state).toBe('blocked')
    const unblock = beta.getByRole('button', { name: 'Unblock Beta bot' })
    await waitFor(() => {
      expect(unblock).toHaveFocus()
    })

    await user.click(unblock)
    expect(await beta.findByText('Removed by its owner')).toBeInTheDocument()
    expect(accessDb.grants.find((g) => g.appId === 'app-beta')?.state).toBe('removed')
    expect(beta.getByRole('button', { name: 'Block Beta bot' })).toHaveFocus()
  })

  it.each(['contributor', 'viewer'] as const)('FR488_owner_only_%s: a %s sees no apps with access and loads none', async (role) => {
    const { bodies, project } = await openPublishAccess(role)
    await screen.findByText('Only project Owners publish versions, edit the listing and manage invites.')
    expect(screen.queryByRole('region', { name: 'Apps with access' })).not.toBeInTheDocument()
    expect(bodies.some((b) => b.path === `/api/engine-projects/${project.id}/pack/access`)).toBe(false)
  })
})
