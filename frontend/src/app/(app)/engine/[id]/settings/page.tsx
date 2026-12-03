'use client'

import { Navigate, useParams } from '../../../../../lib/navigation'

/** `/engine/:id/settings` → `/engine/:id/settings/general` (FR-442). */
export default function EngineSettingsIndexRoute() {
  const { id } = useParams<{ id: string }>()
  return <Navigate to="/engine/$id/settings/$section" params={{ id, section: 'general' }} replace />
}
