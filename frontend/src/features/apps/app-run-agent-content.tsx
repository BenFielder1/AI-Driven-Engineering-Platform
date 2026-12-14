import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { useRunReplay } from '../../engine/api/hooks'
import type { TimelineItem } from '../../engine/api/types'
import { StatusWord } from '../../components/shared/status-badge'
import { agentRunStatus } from '../../lib/status'
import { formatDateTime } from '../../lib/format'

/** FR-500, §8: the placeholder where the API leaves out a pack's content for an app owner who didn't publish the pack. */
export const HIDDEN_PACK_CONTENT = 'Hidden: this pack’s content belongs to its publisher.'

/**
 * FR-500: the replay API answers an agent run's `inputTruncated` (a boolean) whenever it sends the input; a redacted run
 * (PackContentRedaction) has no input, output or `inputTruncated` at all.
 */
export const isPackContentHidden = (item: TimelineItem) =>
  item.kind === 'agent_run' && item.input == null && item.output == null && item.inputTruncated == null

function TextOrHidden({ label, text, hidden }: { label: string; text: string | null | undefined; hidden: boolean }) {
  return (
    <div className="flex min-w-0 flex-col gap-1">
      <h4 className="label text-muted-foreground">{label}</h4>
      {hidden ? (
        <p className="rounded-lg border border-dashed border-border p-3 text-sm text-muted-foreground" data-testid="pack-content-hidden">
          {HIDDEN_PACK_CONTENT}
        </p>
      ) : text ? (
        <pre
          role="group"
          tabIndex={0}
          aria-label={label}
          className="max-h-80 overflow-auto rounded-lg border border-border/60 bg-muted p-3 font-mono text-xs whitespace-pre-wrap break-words"
        >
          {text}
        </pre>
      ) : (
        <p className="rounded-lg border border-dashed border-border p-3 text-sm text-muted-foreground">None recorded.</p>
      )}
    </div>
  )
}

function AgentRunEntry({ item, stageTitle }: { item: TimelineItem; stageTitle: string }) {
  const hidden = isPackContentHidden(item)
  const status = item.agentRunStatus
  return (
    <li>
      <details className="rounded-lg border border-border p-3">
        <summary className="flex min-h-11 cursor-pointer flex-wrap items-center gap-2">
          <span className="font-medium">{item.agentKey ?? 'Agent'}</span>
          <span className="text-sm text-muted-foreground">
            {stageTitle} · <time dateTime={item.at}>{formatDateTime(item.at)}</time>
          </span>
          {status && <StatusWord status={agentRunStatus(status)} />}
          {hidden && <Badge tone="neutral">Hidden</Badge>}
        </summary>
        <div className="mt-3 flex flex-col gap-3">
          {/* Error codes are shown as the API gives them (only the code where the content is hidden). */}
          {item.error && (
            <p className="text-sm">
              <span className="font-medium">Error: </span>
              <code className="font-mono break-all">{item.error}</code>
            </p>
          )}
          <div className="grid gap-3 lg:grid-cols-2">
            <TextOrHidden label="Input" text={item.input} hidden={hidden} />
            <TextOrHidden label="Output" text={item.output} hidden={hidden} />
          </div>
        </div>
      </details>
    </li>
  )
}

/**
 * FR-500: each agent run's input (the rendered prompt) and output, from the replay API. For a pack the owner didn't
 * publish the API leaves them out, and each says {@link HIDDEN_PACK_CONTENT} rather than "nothing recorded".
 */
export function AppRunAgentContent({ runId, stageTitle }: { runId: string; stageTitle: (stageId: string) => string }) {
  const replay = useRunReplay(runId)
  if (replay.isPending) {
    return <LoadingState label="Loading agent runs…" />
  }
  if (replay.isError) {
    return <ErrorState error={replay.error} onRetry={() => void replay.refetch()} title="The agent runs couldn't load" />
  }
  const agentRuns = replay.data.pages.flatMap((p) => p.items).filter((i) => i.kind === 'agent_run')
  const anyHidden = agentRuns.some(isPackContentHidden)
  return (
    <div className="flex flex-col gap-3">
      {anyHidden && (
        <p className="text-sm text-muted-foreground">
          {HIDDEN_PACK_CONTENT} Prompts, agent input and output and error details stay with the pack. Stages, gates,
          artifacts and error codes show as usual.
        </p>
      )}
      {agentRuns.length === 0 ? (
        <p className="text-sm text-muted-foreground">No agent has run yet.</p>
      ) : (
        <ul className="flex flex-col gap-2">
          {agentRuns.map((item) => (
            <AgentRunEntry key={item.id} item={item} stageTitle={item.stageId ? stageTitle(item.stageId) : 'Run'} />
          ))}
        </ul>
      )}
      {replay.hasNextPage && (
        <div>
          <Button
            variant="secondary"
            pending={replay.isFetchingNextPage}
            pendingLabel="Loading more…"
            onClick={() => void replay.fetchNextPage()}
          >
            Load more agent runs
          </Button>
        </div>
      )}
    </div>
  )
}
