import { createElement, type ComponentPropsWithoutRef } from 'react'

import { JsonBlock } from '../../engine/constructs/json-block'
import { humanise } from '../../engine/format'
import type { ListingDetail, ListingPipeline, ListingSecret } from './marketplace-api'
import { consumerProviderLabels } from './marketplace-model'

type Level = 2 | 3 | 4

const headingTags = { 2: 'h2', 3: 'h3', 4: 'h4', 5: 'h5' } as const

/** A heading at `level` (the page decides where this view sits in its outline). */
function Heading({ level, ...props }: { level: Level | 5 } & ComponentPropsWithoutRef<'h2'>) {
  return createElement(headingTags[level], props)
}

const formatLabels = { json: 'JSON', markdown: 'Markdown' } as const

/** FR-480: one published pipeline: its public name (`<slug>.<key>`, D-1.0.0-60), its inputs with their schemas, its gates. */
function PipelineItem({ pipeline, level }: { pipeline: ListingPipeline; level: Level }) {
  const sub = (level + 1) as Level | 5
  return (
    <li className="flex flex-col gap-3 rounded-lg border border-border p-4">
      <div className="flex flex-col gap-1">
        <Heading level={sub} className="text-base">
          {pipeline.title}
        </Heading>
        <p className="text-sm text-muted-foreground">
          Public name <code className="font-mono text-foreground">{pipeline.id}</code>
        </p>
      </div>
      <div className="flex flex-col gap-2">
        <p className="text-sm font-medium">Inputs</p>
        {pipeline.inputs.length === 0 ? (
          <p className="text-sm text-muted-foreground">It takes no inputs.</p>
        ) : (
          <ul aria-label={`Inputs of ${pipeline.title}`} className="flex flex-col gap-2 text-sm">
            {pipeline.inputs.map((input) => (
              <li key={input.key} className="flex flex-col gap-1">
                <span>
                  {input.title} <code className="font-mono text-xs text-muted-foreground">{input.key}</code> ·{' '}
                  {formatLabels[input.format]}
                </span>
                {input.schema != null && (
                  <details>
                    <summary className="cursor-pointer text-muted-foreground">Schema of {input.title}</summary>
                    <div className="mt-2">
                      <JsonBlock label={`${input.title} schema`} text={JSON.stringify(input.schema)} />
                    </div>
                  </details>
                )}
              </li>
            ))}
          </ul>
        )}
      </div>
      <div className="flex flex-col gap-2">
        <p className="text-sm font-medium">Gates</p>
        {pipeline.gates.length === 0 ? (
          <p className="text-sm text-muted-foreground">No stage waits for a decision.</p>
        ) : (
          <ul aria-label={`Gates of ${pipeline.title}`} className="flex flex-col gap-1 text-sm">
            {pipeline.gates.map((gate) => (
              <li key={`${gate.stage}-${gate.type}`}>
                <span className="font-medium">{gate.stageTitle}</span>: {humanise(gate.type)}
                {gate.description && <span className="text-muted-foreground"> · {gate.description}</span>}
              </li>
            ))}
          </ul>
        )}
      </div>
    </li>
  )
}

/** FR-522: a secret of the published version: who provides it and where it is sent (never a value). */
function SecretItem({ secret }: { secret: ListingSecret }) {
  return (
    <li className="flex flex-col gap-1 p-3 text-sm">
      <code className="font-mono">{secret.name}</code>
      {secret.description && <p>{secret.description}</p>}
      <p className="text-muted-foreground">{consumerProviderLabels[secret.providedBy]}.</p>
      <p className="text-muted-foreground">
        {secret.hosts.length > 0 ? `Sent only to ${secret.hosts.join(', ')}.` : 'Not sent to any host.'}
      </p>
    </li>
  )
}

/**
 * FR-480, FR-522: what a listing shows from its latest version, never written by the publisher: the scope, the
 * pipelines with their inputs' schemas and gates, the hosts its tools and data sources call, and its secrets.
 * `level` is the level of its section headings (2 on the marketplace page, 4 inside the Publish page's section).
 */
export function ListingDetailView({ detail, level }: { detail: ListingDetail; level: Level }) {
  const ids = `listing-${String(level)}`
  return (
    <div className="flex flex-col gap-6">
      <section aria-labelledby={`${ids}-data`} className="flex flex-col gap-2">
        <Heading level={level} id={`${ids}-data`} className="text-lg">
          Data and access
        </Heading>
        <p className="text-sm">{detail.sendsDataTo ?? 'Doesn’t send data to any outside host.'}</p>
        <p className="text-sm text-muted-foreground">
          Access scope <code className="font-mono text-foreground">{detail.scope}</code>
        </p>
      </section>
      <section aria-labelledby={`${ids}-pipelines`} className="flex flex-col gap-2">
        <Heading level={level} id={`${ids}-pipelines`} className="text-lg">
          Pipelines
        </Heading>
        {detail.pipelines.length === 0 ? (
          <p className="text-sm text-muted-foreground">No pipelines.</p>
        ) : (
          <ul aria-label="Pipelines" className="flex flex-col gap-3">
            {detail.pipelines.map((p) => (
              <PipelineItem key={p.id} pipeline={p} level={level} />
            ))}
          </ul>
        )}
      </section>
      {detail.secrets.length > 0 && (
        <section aria-labelledby={`${ids}-secrets`} className="flex flex-col gap-2">
          <Heading level={level} id={`${ids}-secrets`} className="text-lg">
            Secrets
          </Heading>
          <ul aria-label="Secrets" className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
            {detail.secrets.map((s) => (
              <SecretItem key={s.name} secret={s} />
            ))}
          </ul>
        </section>
      )}
    </div>
  )
}
