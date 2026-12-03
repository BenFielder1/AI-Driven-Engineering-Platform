import { useQueryClient } from '@tanstack/react-query'

import { buttonClasses } from '../../components/ui/button-classes'
import { PageHeader } from '../../components/ui/states'
import type { GateInboxItem } from '../../engine/api/types'
import { GateInbox, type GateDecisionCopy, type GateInboxLinks } from '../../engine/components/gate-inbox'
import { Link } from '../../lib/navigation'
import { invalidateProject } from '../lifecycle/lifecycle-api'
import { artifactTypeLabels, gateTypeLabels } from '../projects/labels'
import { approveEffect, rejectEffect } from './gate-effects'

/** Today's copy for members who may not decide (Overview → Pending gates). */
export const CANNOT_DECIDE_NOTE = 'Only project Owners can decide gates.'

type SdlcStageGate = keyof typeof approveEffect

const isSdlcArtifact = (key: string): key is keyof typeof artifactTypeLabels => Object.hasOwn(artifactTypeLabels, key)
const isSdlcStageGate = (type: string): type is SdlcStageGate => Object.hasOwn(approveEffect, type)

/**
 * FR-307, FR-448 routing for the engine's GateInbox (src/engine knows no routes), by the kind of the gate's project
 * (`PipelineGateInboxItemDto.projectKind`):
 * an engine project's gate links to its run page (`/engine/{id}/runs/{runId}`) and the project's Overview; an SDLC
 * project's to the project's Overview (its run and gates; SDLC projects have no Pipeline tab since FR-447), and an SDLC
 * artifact to its page at the gated version. App rows (no links yet) come with app workspaces (PR 6).
 */
export function gateInboxLinks(): GateInboxLinks {
  return {
    project: (item, label) => {
      const kind = item.projectKind
      if (kind === 'app') {
        return null
      }
      const sr = <span className="sr-only">: {item.projectName}</span>
      return kind === 'engine' ? (
        <Link to="/engine/$id" params={{ id: item.gate.projectId }} className={buttonClasses('secondary')}>
          {label}
          {sr}
        </Link>
      ) : (
        <Link to="/projects/$projectId" params={{ projectId: item.gate.projectId }} className={buttonClasses('secondary')}>
          {label}
          {sr}
        </Link>
      )
    },
    artifact: (item, label) => {
      const key = item.gate.artifactKey
      if (item.projectKind !== 'sdlc' || !key || !isSdlcArtifact(key)) {
        return null
      }
      return (
        <Link
          to="/projects/$projectId/artifacts/$type"
          params={{ projectId: item.gate.projectId, type: key }}
          search={item.gate.artifactVersion === null ? {} : { version: item.gate.artifactVersion }}
          className="font-medium text-primary underline"
        >
          {label}
        </Link>
      )
    },
    run: (item, label) => {
      const kind = item.projectKind
      if (kind === 'app') {
        return null
      }
      const className = 'font-medium text-primary underline'
      const sr = <span className="sr-only"> in {item.projectName}</span>
      return kind === 'engine' ? (
        <Link to="/engine/$id/runs/$runId" params={{ id: item.gate.projectId, runId: item.gate.runId }} className={className}>
          {label}
          {sr}
        </Link>
      ) : (
        <Link to="/projects/$projectId" params={{ projectId: item.gate.projectId }} search={{ release: undefined }} className={className}>
          {label}
          {sr}
        </Link>
      )
    },
  }
}

/** SDLC stage gates get the project gate dialogs' copy (features/gates/gate-dialogs); other pipelines the engine's. */
export function sdlcDecisionCopy(item: GateInboxItem): GateDecisionCopy | undefined {
  const type = item.gate.type
  if (item.projectKind !== 'sdlc' || !isSdlcStageGate(type)) {
    return undefined
  }
  return { label: gateTypeLabels[type], approveEffect: approveEffect[type], rejectEffect: rejectEffect[type] }
}

const inboxLinks = gateInboxLinks()

/**
 * /gates (FR-307, SPEC §7): the Gate inbox, beside Home's pending-gates card (Q3 default). A decision refreshes the
 * project's own queries, so its Overview and Home's card agree with the inbox.
 */
export function GateInboxPage() {
  const queryClient = useQueryClient()
  return (
    <div className="flex flex-col gap-4">
      <PageHeader title="Gates" description="Gates waiting for a decision on the projects and engine projects you can see, newest first." />
      <GateInbox
        links={inboxLinks}
        decisionCopy={sdlcDecisionCopy}
        cannotDecideNote={CANNOT_DECIDE_NOTE}
        onDecided={(item) => {
          // The project's detail queries (its gates, state and Overview) sit under the project key.
          void invalidateProject(queryClient, item.gate.projectId)
        }}
      />
    </div>
  )
}
