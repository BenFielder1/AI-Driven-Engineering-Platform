import type { ArtifactDefinition, PipelineDefinition, ProjectArtifactVersion } from '../api/types'

/** A project-scope artifact as the section shows it: its definition entry and a pipeline that declares it. */
export interface ProjectArtifactEntry {
  key: string
  title: string
  format: ArtifactDefinition['format']
  schema: ArtifactDefinition['schema']
  /** The first listed pipeline declaring the key: the routes go through it (the history is shared, D-0.8.0-19). */
  pipelineId: string
}

/**
 * FR-372: every `scope: project` artifact the definitions declare, in pipeline then declaration order, once per key
 * (D-0.8.0-19: pipelines declaring one key share its history, and the registry makes them agree on format and schema).
 */
export function projectArtifactsOf(definitions: readonly PipelineDefinition[]): ProjectArtifactEntry[] {
  const entries = new Map<string, ProjectArtifactEntry>()
  for (const definition of definitions) {
    for (const artifact of definition.artifacts) {
      if (artifact.scope === 'project' && !entries.has(artifact.key)) {
        entries.set(artifact.key, {
          key: artifact.key,
          title: artifact.title,
          format: artifact.format,
          schema: artifact.schema,
          pipelineId: definition.pipelineId,
        })
      }
    }
  }
  return [...entries.values()]
}

/** The newest locked version number (what a run started now pins, §4.76), or null when none is locked. */
export function newestLocked(versions: readonly ProjectArtifactVersion[]): number | null {
  return versions.reduce<number | null>((max, v) => (v.status === 'locked' && (max === null || v.version > max) ? v.version : max), null)
}

/** D-0.8.0-19: only a draft at least as new as the newest locked version can be locked. */
export function isLockable(version: ProjectArtifactVersion, locked: number | null): boolean {
  return version.status === 'draft' && (locked === null || version.version > locked)
}

/** A version's content as the editor starts from it: the parsed JSON (undefined when it doesn't parse), or the text. */
export function editableContent(version: ProjectArtifactVersion | undefined, format: ArtifactDefinition['format']): unknown {
  if (!version) {
    return undefined
  }
  if (format === 'markdown') {
    return version.content
  }
  try {
    return JSON.parse(version.content) as unknown
  } catch {
    return undefined
  }
}

/** The format as a short label. */
export const formatLabels: Record<ArtifactDefinition['format'], string> = { json: 'JSON', markdown: 'Markdown' }
