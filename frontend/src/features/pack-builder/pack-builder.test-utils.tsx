import type { ProjectRole } from '../../lib/permissions'
import { nextId } from '../../mocks/handlers/auth'
import { createUserPack, userPacksDb, type StoredUserPack } from '../../mocks/handlers/user-pack-store'
import { engineMemberOf } from '../engine-projects/project/engine-project.test-utils'

type Content = Partial<Pick<StoredUserPack, 'agents' | 'artifacts' | 'tools' | 'rules' | 'secrets' | 'flows' | 'pipelines' | 'broken' | 'diagnostics'>>

/** A signed-in non-admin member of a new engine project that owns a user pack (FR-452), with `content` in the pack. */
export function userPackMemberOf(role: ProjectRole, content: Content = {}) {
  const packId = nextId()
  const member = engineMemberOf(role, { id: packId, kind: 'user', slug: null, title: 'Triage desk' }, { name: 'Triage desk' })
  const pack = createUserPack(member.project.id, { id: packId, title: 'Triage desk', ...content })
  return { ...member, pack }
}

/**
 * A pack file to upload. Under jsdom a multipart body reaches the mocks as empty parts named `blob`, so the file's name
 * and text are also staged for the mock import handler, which reads them in upload order.
 */
export function packFile(name: string, text: string): File {
  userPacksDb.staged.push({ name, text })
  return new File([text], name)
}
