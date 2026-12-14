'use client'

import { NewEngineProjectPage } from '../../../../features/engine-projects/create/new-engine-project-page'
import { useSearch } from '../../../../lib/navigation'

/** /engine/new (FR-441): create an engine project. `?source=official` opens with the official pack choice (FR-573). */
export default function NewEngineProjectRoute() {
  const { source } = useSearch((raw) => ({ source: raw.source === 'official' ? ('official' as const) : undefined }))
  return <NewEngineProjectPage initialSource={source} />
}
