import { Check, Clock, Hand, ShieldAlert, Webhook } from 'lucide-react'

import { SegmentIndicator } from '../../../../components/brand/segment-indicator'
import { StatusBadge, type StatusTone } from '../../../../components/shared/status-badge'
import { cn } from '../../../../lib/utils'
import {
  engineCaptions,
  engineLabels,
  previewAppRequests,
  previewListing,
  previewModes,
  previewPack,
  previewRule,
  previewStages,
  previewTools,
  previewTriggers,
  type PreviewStage,
} from '../../content/engine-previews'
import { FakeButton, PreviewFrame } from './preview-frame'

/**
 * FR-220, FR-543: the Tevrin Engine previews on the product pages. Static components with fixture data
 * (content/engine-previews.ts), drawn in the dark product frame; no graph library (`@xyflow/react` stays out of the
 * marketing pages). The gate is drawn as a gap in the line (FR-556's motif) with "Waiting for you" in the signal colour.
 */

const stateTone: Record<PreviewStage['state'], StatusTone> = { done: 'success', active: 'info', waiting: 'info', pending: 'neutral' }

function StageNode({ stage }: { stage: PreviewStage }) {
  const gate = stage.kind === 'gate'
  return (
    <div
      className={cn(
        'flex min-w-0 items-center justify-between gap-2 rounded-lg border px-3 py-2 text-xs',
        gate ? 'border-signal bg-signal/10' : 'border-border bg-background',
        stage.state === 'pending' && 'border-dashed text-muted-foreground',
      )}
    >
      <span className="min-w-0">
        <span className="block truncate font-medium">{stage.title}</span>
        <span className="block truncate text-muted-foreground">{stage.by}</span>
      </span>
      {gate ? <Hand aria-hidden="true" className="size-4 shrink-0 text-signal" /> : stage.state === 'done' && <Check className="size-4 shrink-0 text-success" />}
    </div>
  )
}

/** The pipeline as a column of nodes; the edge into the gate has a visible gap. */
function StageColumn() {
  return (
    <ol className="flex flex-col">
      {previewStages.map((stage, i) => (
        <li key={stage.title} className="flex flex-col items-stretch">
          {i > 0 && (
            <span className="flex h-4 justify-center" aria-hidden="true">
              {stage.kind === 'gate' || previewStages[i - 1]?.kind === 'gate' ? (
                <span className="flex h-full flex-col justify-between">
                  <span className="h-1 w-px bg-border" />
                  <span className="h-1 w-px bg-border" />
                </span>
              ) : (
                <span className="h-full w-px bg-border" />
              )}
            </span>
          )}
          <StageNode stage={stage} />
        </li>
      ))}
    </ol>
  )
}

export function CanvasPreview() {
  return (
    <PreviewFrame caption={engineCaptions.canvas}>
      <div className="flex items-center justify-between gap-2 pb-3 text-xs">
        <span className="font-medium">{previewPack.name}</span>
        <span className="font-mono text-muted-foreground">canvas · reply</span>
      </div>
      <div className="rounded-lg bg-[radial-gradient(var(--border)_1px,transparent_1px)] [background-size:12px_12px] p-3">
        <StageColumn />
      </div>
    </PreviewFrame>
  )
}

const tierTone: Record<(typeof previewTools)[number]['tier'], StatusTone> = { read: 'neutral', write: 'warning', destructive: 'destructive' }

export function ToolsPreview() {
  return (
    <PreviewFrame caption={engineCaptions.tools}>
      <ul className="divide-y divide-border text-xs">
        {previewTools.map((tool) => (
          <li key={tool.key} className="flex flex-wrap items-center justify-between gap-2 py-2 first:pt-0 last:pb-0">
            <span className="min-w-0">
              <span className="block font-mono font-medium">{tool.key}</span>
              <span className="text-muted-foreground">
                {tool.method} https://{tool.host}/…
              </span>
            </span>
            <span className="flex items-center gap-1.5">
              <StatusBadge tone={tierTone[tool.tier]}>{engineLabels.tiers[tool.tier]}</StatusBadge>
              {tool.tier === 'destructive' && (
                <span className="inline-flex items-center gap-1 text-muted-foreground">
                  <ShieldAlert className="size-3.5" />
                  {engineLabels.approvalNeeded}
                </span>
              )}
            </span>
          </li>
        ))}
      </ul>
    </PreviewFrame>
  )
}

export function RulesPreview() {
  return (
    <PreviewFrame caption={engineCaptions.rules}>
      <div className="flex items-center justify-between gap-2 pb-3 text-xs">
        <span className="font-mono font-medium">{previewRule.key}</span>
        <span className="text-muted-foreground">{previewRule.type}</span>
      </div>
      <ul className="flex flex-col gap-2 text-xs">
        {previewRule.checks.map((check) => (
          <li key={check.id} className="rounded-lg border border-border bg-background px-3 py-2">
            <span className="flex items-center justify-between gap-2">
              <span>
                <span className="font-mono text-muted-foreground">{check.id}</span> {check.text}
              </span>
              <StatusBadge tone={check.passed ? 'success' : 'destructive'}>{check.passed ? engineLabels.passed : engineLabels.failed}</StatusBadge>
            </span>
            {'finding' in check && <span className="mt-1 block text-destructive">{check.finding}</span>}
          </li>
        ))}
      </ul>
      <p className="mt-3 font-mono text-xs text-muted-foreground">{previewRule.formula}</p>
    </PreviewFrame>
  )
}

function RunHeader() {
  const done = previewStages.filter((s) => s.state === 'done').length
  const stages = previewStages.filter((s) => s.kind !== 'gate').length
  return (
    <div className="flex flex-wrap items-center justify-between gap-2 pb-3 text-xs">
      <span className="flex items-center gap-2">
        <SegmentIndicator n={stages} c={done} word="Waiting for you" size={24} decorative />
        <span>
          <span className="block font-medium">
            {previewPack.name} · {previewPack.run}
          </span>
          <span className="font-mono text-muted-foreground">v{previewPack.version}</span>
        </span>
      </span>
      <StatusBadge tone="info">{engineLabels.stageStates.waiting}</StatusBadge>
    </div>
  )
}

export function RunPreview() {
  return (
    <PreviewFrame caption={engineCaptions.run}>
      <RunHeader />
      <ul className="divide-y divide-border text-xs">
        {previewStages.map((stage) => (
          <li key={stage.title} className="flex items-center justify-between gap-2 py-1.5">
            <span className={cn(stage.state === 'pending' && 'text-muted-foreground')}>{stage.title}</span>
            <StatusBadge tone={stateTone[stage.state]}>{engineLabels.stageStates[stage.state]}</StatusBadge>
          </li>
        ))}
      </ul>
    </PreviewFrame>
  )
}

export function EngineGatePreview() {
  return (
    <PreviewFrame caption={engineCaptions.gates}>
      <div className="rounded-lg border border-signal bg-signal/10 p-3 text-xs">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span className="text-sm font-semibold">{engineLabels.gateTitle}</span>
          <StatusBadge tone="info">{engineLabels.stageStates.waiting}</StatusBadge>
        </div>
        <p className="mt-1 text-muted-foreground">{engineLabels.gateArtefact}</p>
        <p className="mt-2">{engineLabels.gateNext}</p>
        <div className="mt-3 flex gap-2">
          <FakeButton primary>{engineLabels.approve}</FakeButton>
          <FakeButton>{engineLabels.reject}</FakeButton>
        </div>
      </div>
      <div className="mt-3 text-xs">
        <span className="label text-muted-foreground">{engineLabels.approvalMode}</span>
        <span className="mt-1.5 flex rounded-lg border border-border p-0.5">
          {previewModes.map((mode, i) => (
            <span key={mode} className={cn('flex-1 rounded-md px-2 py-1 text-center', i === 1 ? 'bg-muted font-medium' : 'text-muted-foreground')}>
              {mode}
            </span>
          ))}
        </span>
      </div>
    </PreviewFrame>
  )
}

export function TriggersPreview() {
  return (
    <PreviewFrame caption={engineCaptions.triggers}>
      <ul className="flex flex-col gap-2 text-xs">
        {previewTriggers.map((t) => (
          <li key={t.kind} className="flex items-center gap-3 rounded-lg border border-border bg-background px-3 py-2">
            {t.kind === 'Schedule' ? <Clock className="size-4 text-muted-foreground" /> : <Webhook className="size-4 text-muted-foreground" />}
            <span>
              <span className="block font-medium">{t.kind}</span>
              <span className="font-mono text-muted-foreground">{t.detail}</span>
            </span>
          </li>
        ))}
      </ul>
    </PreviewFrame>
  )
}

export function ListingPreview() {
  return (
    <PreviewFrame caption={engineCaptions.listing}>
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs">
        <span>
          <span className="block text-sm font-semibold">{previewListing.title}</span>
          <span className="font-mono text-muted-foreground">{previewListing.slug}</span>
        </span>
        <span className="flex gap-1.5">
          <StatusBadge tone="neutral">{previewListing.visibility}</StatusBadge>
          <StatusBadge tone="neutral">{previewListing.invites}</StatusBadge>
        </span>
      </div>
      <p className="mt-2 text-xs">{previewListing.summary}</p>
      <ul className="mt-3 divide-y divide-border text-xs">
        {previewListing.versions.map((v) => (
          <li key={v.version} className="flex gap-3 py-1.5">
            <span className="font-mono font-medium">{v.version}</span>
            <span className="text-muted-foreground">{v.notes}</span>
          </li>
        ))}
      </ul>
      <p className="mt-2 text-xs text-muted-foreground">{previewListing.hosts}</p>
    </PreviewFrame>
  )
}

function RequestBlock({ title, lines }: { title: string; lines: readonly string[] }) {
  return (
    <div className="min-w-0 rounded-lg border border-border bg-background">
      <p className="label border-b border-border px-3 py-1.5 text-muted-foreground">{title}</p>
      <pre className="overflow-hidden p-3 text-xs leading-relaxed whitespace-pre-wrap">
        {lines.map((line) => (
          <span key={line} className="block break-all">
            {line}
          </span>
        ))}
      </pre>
    </div>
  )
}

export function AppPreview() {
  return (
    <PreviewFrame caption={engineCaptions.app}>
      <div className="grid gap-3 sm:grid-cols-2">
        <RequestBlock title={engineLabels.tokenTitle} lines={previewAppRequests.token} />
        <RequestBlock title={engineLabels.runTitle} lines={previewAppRequests.run} />
      </div>
    </PreviewFrame>
  )
}

/** A pack's stages as a compact strip, with the decision stage marked (packs page). */
export function StageStrip({ stages, caption }: { stages: readonly { title: string; gate?: boolean }[]; caption: string }) {
  return (
    <PreviewFrame caption={caption}>
      <ol className="flex flex-col gap-1.5 text-xs">
        {stages.map((stage, i) => (
          <li
            key={stage.title}
            className={cn(
              'flex items-center gap-2 rounded-lg border px-3 py-1.5',
              stage.gate ? 'border-signal bg-signal/10 font-medium' : 'border-border bg-background',
            )}
          >
            <span className="font-mono text-muted-foreground">{String(i + 1)}</span>
            <span className="flex-1">{stage.title}</span>
            {stage.gate && <Hand className="size-3.5 text-signal" />}
          </li>
        ))}
      </ol>
    </PreviewFrame>
  )
}
