import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'

import { memberOf } from '../../../engine/run-control/pipeline-harness.test-utils'
import type { ProjectRole } from '../../../lib/permissions'
import { nextId } from '../../../mocks/handlers/auth'
import type { StoredProject } from '../../../mocks/handlers/projects'
import { renderRoute } from '../../../test/render'

/** An official pack binding (FR-441): the pack's slug is the `packId` its pipelines are registered under. */
export function officialPack(slug: string, title: string): NonNullable<StoredProject['pack']> {
  return { id: nextId(), kind: 'official', slug, title }
}

/** A signed-in non-admin member of a new engine project bound to an official pack (default: coach). */
export function engineMemberOf(role: ProjectRole, pack = officialPack('coach', 'Coach'), project: Partial<StoredProject> = {}) {
  return memberOf(role, { name: 'Morning runs', kind: 'engine', pack, ...project })
}

/** Renders an /engine/:id route and waits for the engine project's sidebar nav (it shows once the project loaded). */
export async function openEngine(path: string) {
  const utils = await renderRoute(path)
  await screen.findByRole('navigation', { name: 'Engine project sections' })
  return { ...utils, user: userEvent.setup() }
}
