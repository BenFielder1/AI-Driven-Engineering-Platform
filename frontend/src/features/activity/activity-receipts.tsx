import type { Schemas } from '../../api/client'
import { gateCardId } from '../../engine/components/gate-anchor'
import { Link } from '../../lib/navigation'
import { useArtifactHistory, type ArtifactType } from '../artifacts/artifacts-api'
import { RestoreVersionAction } from '../artifacts/restore-version'
import { artifactTypeLabels, artifactTypes, gateTypeLabels, gateTypes } from '../projects/labels'
import { useProjectAccess } from '../projects/project-context'
import type { ActivityItem } from './activity-api'

type GateType = Schemas['GateType']

/** FR-572: the artefact version an activity entry is about (`ARTIFACT_*` events name the type and version). */
export function artifactReceipt(item: Pick<ActivityItem, 'type' | 'payload'>): { type: ArtifactType; version: number } | null {
  if (!item.type.startsWith('ARTIFACT_')) {
    return null
  }
  const type = artifactTypes.find((t) => t === item.payload.type)
  const version = item.payload.version
  return type && typeof version === 'number' && Number.isInteger(version) && version > 0 ? { type, version } : null
}

/** The Build stage page whose Gates section holds each gate type's cards (an escalation's stage isn't recorded). */
const gateStagePath: Record<Exclude<GateType, 'escalation'>, string> = {
  spec_approval: '/build/$projectId/specification',
  plan_approval: '/build/$projectId/planning',
  pre_release: '/build/$projectId/release',
}

/** FR-572: a gate decision entry's gate card: the stage page and the card's anchor; null when it can't be placed. */
export function gateReceipt(item: Pick<ActivityItem, 'type' | 'payload'>): { path: string; hash: string; label: string } | null {
  if (item.type !== 'GATE_APPROVED' && item.type !== 'GATE_REJECTED') {
    return null
  }
  const type = gateTypes.find((t) => t === item.payload.type)
  const gateId = item.payload.gateId
  if (!type || type === 'escalation' || typeof gateId !== 'string' || !gateId) {
    return null
  }
  return { path: gateStagePath[type], hash: gateCardId(gateId), label: gateTypeLabels[type] }
}

const receiptLink = 'inline-flex min-h-6 items-center text-sm font-medium text-primary underline underline-offset-2'

/** The restore action for a version older than the latest, where the rules allow it (its own confirmation). */
function RestoreReceipt({ type, version }: { type: ArtifactType; version: number }) {
  const { project, releaseVersionId } = useProjectAccess()
  const history = useArtifactHistory(project.id, type, releaseVersionId)
  const shown = history.data?.find((a) => a.version === version)
  const latest = history.data?.[0]?.version
  if (!shown || latest === undefined) {
    return null
  }
  return (
    <RestoreVersionAction
      quiet
      type={type}
      shown={shown}
      latest={latest}
      buttonLabel={`Restore ${artifactTypeLabels[type]} v${String(version)}`}
      onRestored={() => undefined}
    />
  )
}

/**
 * FR-572: an activity entry's receipts. An artefact version links to that version and to its changes from the previous
 * version, and offers the existing restore (the Build rollback of a version) where it is allowed; a gate decision links
 * to its gate card on the stage page.
 */
export function ActivityReceipts({ item, projectId }: { item: ActivityItem; projectId: string }) {
  const artifact = artifactReceipt(item)
  if (artifact) {
    const { type, version } = artifact
    const name = `${artifactTypeLabels[type]} v${String(version)}`
    return (
      <span className="flex flex-wrap items-center gap-x-4 gap-y-1" data-testid="activity-receipts">
        <Link
          to="/build/$projectId/artifacts/$type"
          params={{ projectId, type }}
          search={{ version }}
          className={receiptLink}
          aria-label={`Open ${name}`}
        >
          Open v{version}
        </Link>
        {version > 1 && (
          <Link
            to="/build/$projectId/artifacts/$type"
            params={{ projectId, type }}
            search={{ version, compare: version - 1 }}
            className={receiptLink}
            aria-label={`Changes in ${name} from v${String(version - 1)}`}
          >
            Changes from v{version - 1}
          </Link>
        )}
        <RestoreReceipt type={type} version={version} />
      </span>
    )
  }
  const gate = gateReceipt(item)
  if (gate) {
    return (
      <span data-testid="activity-receipts">
        <Link to={gate.path} params={{ projectId }} hash={gate.hash} className={receiptLink} aria-label={`Open the ${gate.label} gate card`}>
          Open the gate card
        </Link>
      </span>
    )
  }
  return null
}
