import { Lock } from 'lucide-react'
import { useId } from 'react'

import { panelClass } from '../../../components/shared/panel-class'
import { cn } from '../../../lib/utils'
import { builtInsIn, usePackBuiltIns, type PackBuiltIn } from './pack-page-api'

const kindLabels: Record<PackBuiltIn['kind'], string> = { guard: 'Check on a stage', handler: 'Stage step' }

/**
 * FR-622: a built-in as a locked part: its title with a lock, "Built into Tevrin", what it does, the artefacts it reads
 * and the outside providers it calls. It can't be edited; a copy of its pack can keep using it.
 */
export function LockedBuiltIn({ builtIn, headingLevel = 4 }: { builtIn: PackBuiltIn; headingLevel?: 4 | 5 }) {
  const id = useId()
  const Heading = headingLevel === 5 ? 'h5' : 'h4'
  return (
    <article aria-labelledby={id} data-testid="locked-built-in" data-built-in={builtIn.name} className={cn(panelClass, 'flex min-w-0 flex-col gap-2 p-4')}>
      <header className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <Heading id={id} className="flex items-center gap-2 text-base break-words">
            <Lock aria-hidden className="size-4 shrink-0 text-muted-foreground" />
            {builtIn.title}
          </Heading>
          <code className="font-mono text-xs text-muted-foreground">{builtIn.name}</code>
        </div>
        <span className="rounded-sm border border-border px-2 py-0.5 text-xs text-muted-foreground">Built into Tevrin</span>
      </header>
      <p className="text-sm">{builtIn.description}</p>
      <dl className="grid gap-x-3 gap-y-1 text-sm sm:grid-cols-[9rem_minmax(0,1fr)]">
        <dt className="label text-muted-foreground">Kind</dt>
        <dd>{kindLabels[builtIn.kind]}</dd>
        <dt className="label text-muted-foreground">Reads</dt>
        <dd className="break-words">{builtIn.inputs.length > 0 ? builtIn.inputs.join(', ') : 'Nothing from the run'}</dd>
        {builtIn.providers.length > 0 && (
          <>
            <dt className="label text-muted-foreground">Calls</dt>
            <dd className="break-words">{builtIn.providers.join(', ')}</dd>
          </>
        )}
      </dl>
      <p className="text-xs text-muted-foreground">You can keep it in your pipeline, but you can&apos;t change it.</p>
    </article>
  )
}

/** A list of locked parts. */
export function LockedBuiltInList({ builtIns, label, headingLevel }: { builtIns: readonly PackBuiltIn[]; label: string; headingLevel?: 4 | 5 }) {
  return (
    <ul aria-label={label} className="grid gap-3 md:grid-cols-2">
      {builtIns.map((b) => (
        <li key={`${b.packId}:${b.name}`} className="min-w-0">
          <LockedBuiltIn builtIn={b} headingLevel={headingLevel} />
        </li>
      ))}
    </ul>
  )
}

/**
 * FR-622: in the pipeline editor, the built-ins its YAML names, as locked parts. Nothing shows for a pipeline that
 * names none (every user pack's, since a user pack naming one is refused with DEF_USER_PACK_CODE).
 */
export function PipelineBuiltIns({ yaml }: { yaml: string }) {
  const builtIns = usePackBuiltIns()
  const used = builtInsIn(yaml, builtIns.data ?? [])
  if (used.length === 0) {
    return null
  }
  return (
    <section aria-labelledby="pipeline-built-ins" className="flex flex-col gap-2">
      <h3 id="pipeline-built-ins" className="text-base">
        Built-in parts
      </h3>
      <p className="text-sm text-muted-foreground">
        These steps are built into Tevrin. Keep their lines as they are: they can&apos;t be edited, only kept or removed.
      </p>
      <LockedBuiltInList builtIns={used} label="Built-in parts of this pipeline" />
    </section>
  )
}
