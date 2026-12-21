import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { useScopedPipelines } from '../../engine/api/pipeline-scope'
import { Section } from '../../engine/pages/run-states'
import { errorMessage } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { engineRoutes, useEngineProject } from '../engine-projects/project/engine-project-access'
import { canEditPack } from './builder-common'
import { ImportDialog, packFileTypes } from './import-dialog'
import { useExportPack, useUserPack, type UserPack } from './pack-api'
import { CopyBanner } from './pack-page/copy-banner'
import { packSources, usePackSummary } from './pack-page/pack-page-api'
import { PackReadiness } from './pack-readiness'

const countLinks = (pack: UserPack) =>
  [
    { label: 'agents', count: pack.counts.agents, to: engineRoutes.agents },
    { label: 'artefact templates', count: pack.counts.artifacts, to: engineRoutes.templates },
    { label: 'tools', count: pack.counts.tools, to: engineRoutes.tools },
    { label: 'rules', count: pack.counts.rules, to: engineRoutes.rules },
    { label: 'flows', count: pack.counts.flows, to: engineRoutes.flows },
    { label: 'pipelines', count: pack.counts.pipelines, to: engineRoutes.pipelines },
  ] as const

/**
 * FR-462: Export (any member) and Import (Contributors and up) for the project's own pack. FR-625: a copy of an official
 * pack can't be exported, so it has Import only.
 */
function TransferActions({ pack }: { pack: UserPack }) {
  const { project, access } = useEngineProject()
  const exporter = useExportPack(project.id)
  const [importing, setImporting] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  return (
    <div className="flex flex-wrap gap-2">
      {pack.source !== packSources.copy && (
        <Button
          variant="secondary"
          pending={exporter.isPending}
          pendingLabel="Exporting…"
          onClick={() => {
            exporter.mutate(`${pack.slug ?? 'pack'}.zip`, {
              onSuccess: (name) => toast.success(`Exported ${name}.`),
              onError: (error) => toast.error(errorMessage(error)),
            })
          }}
        >
          Export
        </Button>
      )}
      {canEditPack(access) && (
        <>
          <Button
            ref={opener}
            variant="secondary"
            onClick={() => {
              setImporting(true)
            }}
          >
            Import
          </Button>
          {importing && (
            <ImportDialog
              projectId={project.id}
              title="Import into this pack"
              description="A pack .zip (as Export makes it) or single pack files. Nothing changes if any file has a problem, and components with the same key are replaced only after you confirm."
              accept={packFileTypes.any}
              fallbackFocusRef={opener}
              onClose={() => {
                setImporting(false)
              }}
            />
          )}
        </>
      )}
    </div>
  )
}

/**
 * FR-452, FR-462, FR-466, FR-467: the Overview's card for a project's own pack: its title and components (each linked to
 * its builder page), the draft pipelines Start run offers, the readiness checklist, and Export / Import.
 */
export function UserPackCard() {
  const { project } = useEngineProject()
  const pack = useUserPack(project.id)
  const drafts = useScopedPipelines()
  // FR-624: a copy's banner (what differs, Tevrin's updates, Discard changes) comes from the Pack page summary.
  const copy = pack.data?.source === packSources.copy
  const summary = usePackSummary(project.id, { enabled: copy })
  // One tree shape in every state (banner slot, then the card), so the card isn't remounted when the pack loads.
  if (pack.isPending) {
    return (
      <>
        {null}
        <Section id="engine-pack" title="Pack">
          <LoadingState label="Loading the pack…" />
        </Section>
      </>
    )
  }
  if (pack.isError) {
    return (
      <>
        {null}
        <Section id="engine-pack" title="Pack">
          <ErrorState error={pack.error} onRetry={() => void pack.refetch()} title="The pack couldn't load" />
        </Section>
      </>
    )
  }
  const counts = countLinks(pack.data)
  return (
    <>
      {copy && summary.isSuccess && <CopyBanner page={summary.data} />}
      <Section id="engine-pack" title="Pack" actions={<TransferActions pack={pack.data} />}>
        <div className="flex flex-col gap-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            <span className="font-medium">{pack.data.title}</span>
            {copy ? <Badge tone="warning">Edited copy</Badge> : <Badge tone="neutral">Own pack</Badge>}
            {pack.data.slug === null && !copy && <Badge tone="neutral">Not published</Badge>}
          </div>
          <ul aria-label="Pack components" className="flex flex-wrap gap-x-4 gap-y-1">
            {counts.map((c) => (
              <li key={c.label}>
                <Link to={c.to} params={{ id: project.id }} className="underline-offset-4 hover:underline">
                  {c.count} {c.label}
                </Link>
              </li>
            ))}
          </ul>
          {drafts.isSuccess &&
            (drafts.data.length > 0 ? (
              <p className="text-muted-foreground">Start run offers: {drafts.data.map((p) => p.title).join(', ')}</p>
            ) : (
              <Alert tone="info">
                {pack.data.counts.pipelines === 0
                  ? 'Add a pipeline to run this pack.'
                  : "No pipeline compiles yet, so there is nothing to run. Fix the pipelines' errors first."}
              </Alert>
            ))}
          <PackReadiness projectId={project.id} readiness={pack.data.readiness} />
        </div>
      </Section>
    </>
  )
}
