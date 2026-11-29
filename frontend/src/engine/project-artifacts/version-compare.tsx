import { useState } from 'react'

import { Alert } from '../../components/ui/alert'
import { SelectField } from '../../components/ui/select-field'
import { cn } from '../../lib/utils'
import type { ProjectArtifactVersion } from '../api/types'
import { ArtifactContent, prettyJson } from '../components/artifact-viewer'
import { DiffView } from '../diff/diff-view'
import { canCompare, collapseDiff, lineDiff } from '../diff/line-diff'
import type { ProjectArtifactEntry } from './model'

type View = 'content' | 'changes'

const versionText = (v: ProjectArtifactVersion) => `v${String(v.version)}`

/** The text compared: JSON pretty-printed (stored JSON may be compact), Markdown as stored. */
const comparable = (artifact: ProjectArtifactEntry, v: ProjectArtifactVersion) =>
  artifact.format === 'json' ? prettyJson(v.content) : v.content

function Changes({ artifact, from, to }: { artifact: ProjectArtifactEntry; from: ProjectArtifactVersion; to: ProjectArtifactVersion }) {
  if (from.version === to.version) {
    return <p className="text-sm text-muted-foreground">Pick two different versions to compare.</p>
  }
  const before = comparable(artifact, from)
  const after = comparable(artifact, to)
  if (!canCompare(before, after)) {
    return (
      <Alert tone="info" title="These versions are too large to compare here">
        <p>Open each version on its own to read it.</p>
      </Alert>
    )
  }
  return <DiffView diff={{ from: from.version, to: to.version, lines: collapseDiff(lineDiff(before, after)) }} />
}

/**
 * FR-372: one version's content (in the artifact's format), or the changes between two versions with the shared diff
 * view. `versions` are newest first and non-empty.
 */
export function VersionCompare({ artifact, versions }: { artifact: ProjectArtifactEntry; versions: readonly ProjectArtifactVersion[] }) {
  const [view, setView] = useState<View>('content')
  const [shown, setShown] = useState<number | null>(null)
  const [pair, setPair] = useState<{ from: number; to: number } | null>(null)
  const byNumber = (n: number | null | undefined) => versions.find((v) => v.version === n)
  const newest = versions[0]
  const current = byNumber(shown) ?? newest
  const to = byNumber(pair?.to) ?? newest
  const from = byNumber(pair?.from) ?? versions[1] ?? newest
  if (!newest || !current || !to || !from) {
    return null
  }
  const id = `project-artifact-${artifact.key}`

  const viewButton = (value: View, text: string) => (
    <button
      type="button"
      aria-pressed={view === value}
      onClick={() => {
        setView(value)
      }}
      className={cn(
        'min-h-10 rounded-md border border-border px-3 text-sm',
        view === value ? 'bg-primary text-primary-foreground' : 'bg-card hover:bg-muted',
      )}
    >
      {text}
    </button>
  )
  const picker = (label: string, value: ProjectArtifactVersion, onPick: (n: number) => void, pickerId: string) => (
    <SelectField
      id={pickerId}
      label={label}
      value={String(value.version)}
      onChange={(e) => {
        onPick(Number(e.target.value))
      }}
    >
      {versions.map((v) => (
        <option key={v.version} value={v.version}>
          {versionText(v)}
        </option>
      ))}
    </SelectField>
  )

  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-end gap-3">
        {versions.length > 1 && (
          <div role="group" aria-label={`Show ${artifact.title}`} className="flex flex-wrap gap-2">
            {viewButton('content', 'Content')}
            {viewButton('changes', 'Compare versions')}
          </div>
        )}
        {view === 'content' || versions.length < 2 ? (
          picker(`${artifact.title} version`, current, setShown, `${id}-version`)
        ) : (
          <>
            {picker('From', from, (n) => {
              setPair({ from: n, to: to.version })
            }, `${id}-from`)}
            {picker('To', to, (n) => {
              setPair({ from: from.version, to: n })
            }, `${id}-to`)}
          </>
        )}
      </div>
      {view === 'changes' && versions.length > 1 ? (
        <Changes artifact={artifact} from={from} to={to} />
      ) : (
        <>
          {!current.intact && (
            <Alert tone="error" title="This version's content doesn't match its hash">
              <p>It may have been changed outside Tevrin. Treat it with care.</p>
            </Alert>
          )}
          <ArtifactContent content={current.content} format={artifact.format} label={`${artifact.title} ${versionText(current)}`} />
        </>
      )}
    </div>
  )
}
