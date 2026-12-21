import { EmptyState } from '../../../components/shared/empty-state'
import { Badge, type BadgeTone } from '../../../components/ui/badge'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { useDocumentTitle } from '../../../lib/use-document-title'
import { CopyBanner } from '../../pack-builder/pack-page/copy-banner'
import { packSources, usePackSummary, type PackSource } from '../../pack-builder/pack-page/pack-page-api'
import { DraftMissing, PackSections } from '../../pack-builder/pack-page/pack-sections'
import { useEngineProject } from './engine-project-access'

const sourceLook: Record<PackSource, { label: string; tone: BadgeTone; text: string }> = {
  [packSources.own]: { label: 'Own pack', tone: 'neutral', text: 'This project’s own pack, as it is now.' },
  [packSources.official]: {
    label: 'Official pack',
    tone: 'info',
    text: 'An official pack, followed as Tevrin updates it. Your first saved change on a builder page makes your own copy; the original doesn’t change.',
  },
  [packSources.copy]: { label: 'Edited copy', tone: 'warning', text: 'Your own copy of an official pack, as it is now.' },
}

/**
 * /engine/:id/pack (FR-626, FR-451 as amended by FR-624): any engine project's pack, from its current content (`GET
 * …/pack/summary`): purpose, pipelines with their graphs, agents as role cards, gates, inputs, artefacts, rules in words,
 * tools and hosts, secrets and built-ins. A copy shows its banner and a draft what it is missing. Read-only; it
 * updates live on the hub's `packUpdated` (the shell's project connection invalidates the summary).
 */
export function EnginePackPage() {
  const { project } = useEngineProject()
  useDocumentTitle(`Pack · ${project.name}`)
  const hasPack = project.pack != null
  const summary = usePackSummary(project.id, { enabled: hasPack })

  if (!hasPack) {
    return <EmptyState variant="no_data" headingLevel={2} title="No pack yet" description="This project has no pack to show." />
  }
  if (summary.isPending) {
    return <LoadingState label="Loading the pack…" />
  }
  if (summary.isError) {
    return <ErrorState error={summary.error} onRetry={() => void summary.refetch()} title="The pack couldn't load" />
  }
  const page = summary.data
  const look = sourceLook[page.source]
  return (
    <section aria-labelledby="engine-pack-title" className="flex flex-col gap-4">
      <div>
        <div className="flex flex-wrap items-center gap-2">
          <h2 id="engine-pack-title" className="text-xl">
            {page.title}
          </h2>
          <Badge tone={look.tone}>{look.label}</Badge>
        </div>
        <p className="mt-1 text-sm text-muted-foreground">{look.text}</p>
      </div>
      <CopyBanner page={page} />
      <DraftMissing page={page} />
      <PackSections page={page} />
    </section>
  )
}
