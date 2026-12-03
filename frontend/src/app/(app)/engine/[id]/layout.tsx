'use client'

import type { ReactNode } from 'react'

import { EngineProjectLayout } from '../../../../features/engine-projects/project/engine-project-layout'
import { useParams } from '../../../../lib/navigation'

/** /engine/:id layout (FR-446): the engine project's header and page tabs; 403 and 404 both show "not found". */
export default function EngineProjectRouteLayout({ children }: { children: ReactNode }) {
  const { id } = useParams<{ id: string }>()
  return <EngineProjectLayout projectId={id}>{children}</EngineProjectLayout>
}
