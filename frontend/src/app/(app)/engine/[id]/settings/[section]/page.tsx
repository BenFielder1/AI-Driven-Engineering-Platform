'use client'

import { notFound } from 'next/navigation'

import { EngineSettingsPage } from '../../../../../../features/engine-projects/settings/engine-settings-page'
import { parseEngineSettingsSection } from '../../../../../../features/engine-projects/settings/engine-settings-sections'
import { useParams } from '../../../../../../lib/navigation'

/**
 * /engine/:id/settings/{general,members,llm,notifications,danger} (FR-442). Git, Stack and Deployment are SDLC
 * sections, so they (and any other segment) are not found.
 */
export default function EngineSettingsSectionRoute() {
  const { id, section } = useParams<{ id: string; section: string }>()
  const parsed = parseEngineSettingsSection(section)
  if (!parsed) {
    notFound()
  }
  return <EngineSettingsPage projectId={id} section={parsed} />
}
