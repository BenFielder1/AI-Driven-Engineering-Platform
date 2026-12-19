import { QueryClientProvider } from '@tanstack/react-query'
import { renderHook, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import type { ReactNode } from 'react'
import { describe, expect, it, vi } from 'vitest'

import { engineKeys } from '../../engine/api/keys'

import { signInAs } from '../../mocks/handlers/auth'
import { seedApprovalLink } from '../../mocks/handlers/notifications'
import { seedFixtureRun } from '../../mocks/handlers/pipeline-seeds'
import { addPipelineGate } from '../../mocks/handlers/pipeline-store'
import { seedEngineProject } from '../../mocks/handlers/projects'
import { THEMES, axeViolations, setTheme } from '../../test/axe'
import { createTestQueryClient, renderRoute } from '../../test/render'
import { gatePagePath, isSafeGatePagePath } from './approval-page'
import { useConfirmApprovalLink } from './approvals-api'

/** An engine project whose run waits on a stage entry gate, with an approve link for its Owner. */
function seedEngineLink() {
  const me = signInAs({ email: 'ada@example.com', name: 'Ada Lovelace', systemRole: 'user' })
  const project = seedEngineProject({ name: 'Morning runs', packId: 'coach', members: [{ userId: me.id, role: 'owner' }] })
  const stored = seedFixtureRun(project)
  const gate = addPipelineGate(stored, { type: 'publish_approval', title: 'Publish approval' })
  const link = seedApprovalLink({ gateId: gate.id, projectId: project.id })
  const pagePath = `/engine/${project.id}/runs/${stored.run.id}`
  return { project, stored, gate, link, pagePath }
}

describe('FR-613: the approval link page serves gates of every project kind', () => {
  it('FR613_engine_gate_title_and_page: an engine gate shows its title and links to its run page', async () => {
    const { link, pagePath } = seedEngineLink()
    await renderRoute(`/approvals/${link.token}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Approve publish approval?' })).toBeInTheDocument()
    const summary = screen.getByRole('region', { name: 'Approval summary' })
    expect(within(summary).getByText('Publish approval')).toBeInTheDocument()
    expect(within(summary).getByRole('link', { name: 'Morning runs' })).toHaveAttribute('href', pagePath)
    // A Build stage gate's effect sentence is the lifecycle's; another pack's gate has none here.
    expect(screen.queryByText(/The project moves to/)).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Cancel' })).toHaveAttribute('href', pagePath)
  })

  it('FR613_confirm_links_page: confirming records the decision and links to the gate’s page', async () => {
    const { link, stored, gate, pagePath } = seedEngineLink()
    await renderRoute(`/approvals/${link.token}`)
    const user = userEvent.setup()
    await user.click(await screen.findByRole('button', { name: 'Confirm approval' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Publish approval approved' })).toHaveFocus()
    expect(screen.getByRole('link', { name: 'Open Morning runs' })).toHaveAttribute('href', pagePath)
    expect(stored.gates.find((g) => g.id === gate.id)?.status).toBe('approved')
  })

  it.each(THEMES)('FR613_axe: the engine gate confirmation has no axe violations (%s theme)', async (theme) => {
    setTheme(theme)
    const { link } = seedEngineLink()
    const { container } = await renderRoute(`/approvals/${link.token}`)
    await screen.findByRole('button', { name: 'Confirm approval' })
    expect(await axeViolations(container)).toEqual([])
    setTheme('light')
  })
})

describe('FR-613: the gate page link stays on this site', () => {
  it.each([
    '/build/p1',
    '/engine/p1/runs/r1',
    '/apps/a1/runs/r1',
    '/gates',
  ])('FR613_safe_page_path_accepted: %s', (path) => {
    expect(isSafeGatePagePath(path)).toBe(true)
  })

  it.each([
    '//evil.example',
    '/\\evil.example',
    '/build//evil.example',
    '/build/%2F%2Fevil.example',
    '/%2F%2Fevil.example',
    '/build/%5Cevil.example',
    '/build/%5C%5Cevil.example',
    '/build/p1\nx',
    '/build/%0Ax',
    '/build/%E0%A4%A',
    'https://evil.example/build/p1',
    'javascript:alert(1)',
    '/settings',
    '',
  ])('FR613_unsafe_page_path_falls_back: %s', (path) => {
    expect(isSafeGatePagePath(path)).toBe(false)
    expect(gatePagePath({ pagePath: path, projectId: 'p1', projectKind: 'sdlc' })).toBe('/build/p1')
    expect(gatePagePath({ pagePath: path, projectId: 'p1', projectKind: 'engine' })).toBe('/engine/p1')
    expect(gatePagePath({ pagePath: path, projectId: 'p1', projectKind: 'app' })).toBe('/gates')
  })
})

describe('FR-611, FR-613: confirming a link refreshes the gate inbox and the gate’s run', () => {
  it('FR613_confirm_invalidates_inbox_and_run', async () => {
    const { link, stored } = seedEngineLink()
    const queryClient = createTestQueryClient()
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')
    const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>
    const { result } = renderHook(() => useConfirmApprovalLink(link.token, stored.run.projectId, stored.run.id), { wrapper })

    result.current.mutate({})
    await waitFor(() => {
      expect(result.current.isSuccess).toBe(true)
    })
    const keys = invalidate.mock.calls.map(([filters]) => JSON.stringify(filters?.queryKey))
    expect(keys).toContain(JSON.stringify(engineKeys.gateInboxAll()))
    expect(keys).toContain(JSON.stringify(engineKeys.run(stored.run.id)))
  })
})
