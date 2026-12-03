import { settingsTabLabels, type SettingsTab } from '../../projects/settings/settings-tabs'

/**
 * FR-442: an engine project's settings sections, in nav order. Git, Stack and Deployment belong to SDLC projects, so
 * `/engine/:id/settings/git` (and the others) are not found.
 */
export const engineSettingsSections = ['general', 'members', 'llm', 'notifications', 'danger'] as const satisfies readonly SettingsTab[]
export type EngineSettingsSection = (typeof engineSettingsSections)[number]

/** Sections every member reads; the rest are Owner-only (as an SDLC project's: FR-7, FR-79). */
export const memberSettingsSections: readonly EngineSettingsSection[] = ['general', 'members', 'llm']

export const engineSettingsLabels: Record<EngineSettingsSection, string> = {
  general: settingsTabLabels.general,
  members: settingsTabLabels.members,
  llm: settingsTabLabels.llm,
  notifications: settingsTabLabels.notifications,
  danger: settingsTabLabels.danger,
}

/** The section named by a URL segment, if it is one of an engine project's. */
export const parseEngineSettingsSection = (value: unknown): EngineSettingsSection | undefined =>
  engineSettingsSections.find((s) => s === value)
