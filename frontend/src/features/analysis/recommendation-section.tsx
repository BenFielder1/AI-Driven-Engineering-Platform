import { Alert } from '../../components/ui/alert'
import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { Link } from '../../lib/navigation'
import { useProjectAccess } from '../projects/project-context'
import { StageSection } from '../stages/stage-section'
import type { StackAdvice, StackAdviceLayer } from './analysis-api'
import { saveAnalysisReturn } from './analysis-return'
import { recommendedLayerId, VCS_LAYER } from './recommendation-rows'

/** The part of the Connections page with this provider. */
const connectionsAnchor = (row: StackAdviceLayer) =>
  row.provider?.kind === 'git' ? 'source-control-title' : row.provider?.provider === 'supabase' ? 'database-platforms-title' : 'deployment-platforms-title'

/** §7.4: "Connected", or "Needs a connection" with its button; nothing for a layer that connects to nothing. */
function Connection({ row, canConnect }: { row: StackAdviceLayer; canConnect: boolean }) {
  const { project } = useProjectAccess()
  if (row.connection === 'not_needed' || !row.provider) {
    return null
  }
  if (row.connection === 'connected') {
    return <Badge tone="success">Connected</Badge>
  }
  return (
    <div className="flex flex-col items-start gap-2 sm:items-end">
      <Badge tone="warning">Needs a connection</Badge>
      {canConnect && (
        <Link
          to="/settings/connections"
          hash={connectionsAnchor(row)}
          className={buttonClasses('secondary')}
          onClick={() => {
            saveAnalysisReturn({ projectId: project.id, projectName: project.name, layer: row.layer })
          }}
        >
          Connect {row.provider.label}{' '}
          <span className="sr-only">for {row.layerLabel}</span>
        </Link>
      )}
    </div>
  )
}

/** Why this option: the advisor's reason, who chose it otherwise, or where it comes from. */
function Reason({ row }: { row: StackAdviceLayer }) {
  return (
    <>
      {row.changed && (
        <p className="text-sm">
          <span className="font-medium">Changed by a person.</span> Recommended: {row.recommendedLabel}.
        </p>
      )}
      {row.reason ? (
        <p className="text-sm break-words text-muted-foreground">{row.reason}</p>
      ) : (
        row.layer === VCS_LAYER && <p className="text-sm text-muted-foreground">Set by the repository.</p>
      )}
    </>
  )
}

function LayerRow({ row, canConnect }: { row: StackAdviceLayer; canConnect: boolean }) {
  const alternatives = row.alternatives.filter((a) => a.option !== row.option)
  return (
    <li
      data-testid={`recommended-${row.layer}`}
      className="flex flex-col gap-2 py-3 first:pt-0 last:pb-0 sm:grid sm:grid-cols-[8rem_minmax(0,1fr)_auto] sm:gap-4"
    >
      <h4 id={recommendedLayerId(row.layer)} tabIndex={-1} className="scroll-mt-24 text-sm font-medium text-muted-foreground">
        {row.layerLabel}
      </h4>
      <div className="flex min-w-0 flex-col gap-1">
        <p className="font-medium break-words">{row.label ?? 'Not decided yet'}</p>
        <Reason row={row} />
        {alternatives.length > 0 && (
          <div className="mt-1 text-sm">
            <p className="font-medium">Alternatives</p>
            <ul aria-label={`${row.layerLabel} alternatives`} className="list-disc pl-5">
              {alternatives.map((a) => (
                <li key={a.option} className="break-words">
                  {a.label}: <span className="text-muted-foreground">{a.reason}</span>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>
      <Connection row={row} canConnect={canConnect} />
    </li>
  )
}

/** FR-642: the parts of the brief no catalog option covers. */
function Uncovered({ advice }: { advice: StackAdvice }) {
  if (advice.uncovered.length === 0) {
    return null
  }
  return (
    <div className="text-sm">
      <p className="font-medium">Not covered by the catalog</p>
      <ul aria-label="Not covered by the catalog" className="list-disc pl-5">
        {advice.uncovered.map((g) => (
          <li key={g.part} className="break-words">
            {g.part}: <span className="text-muted-foreground">{g.note}</span>
          </li>
        ))}
      </ul>
    </div>
  )
}

/** "Vercel", "Vercel and Supabase", "Vercel, Supabase and GitHub". */
const listOf = (names: readonly string[]) => (names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1) ?? ''}`)

/**
 * FR-644, §7.4: the recommendation as a short list, one row per layer: choice, reason, alternatives and connection. When
 * nothing in the catalog fits (§4.138 rule 5) it says so and offers Choose the stack. A missing connection is a warning,
 * never a block.
 */
export function RecommendationSection({
  advice,
  rows,
  decided,
  canConnect,
  onChoose,
}: {
  /** `null` when a person filled the profile in without a recommendation. */
  advice: StackAdvice | null
  rows: readonly StackAdviceLayer[]
  /** Every layer has an answer (the recommendation's, or a person's). */
  decided: boolean
  canConnect: boolean
  /** Opens the profile editor; `null` when the user can't change the stack now. */
  onChoose: (() => void) | null
}) {
  if (advice && !advice.fits && !decided) {
    return (
      <StageSection id="stack-recommendation" title="Recommended stack">
        <Alert tone="warning" title="Nothing in the catalog fits this idea">
          <p className="break-words">{advice.summary}</p>
        </Alert>
        <Uncovered advice={advice} />
        {onChoose ? (
          <div className="flex flex-col items-start gap-2">
            <p className="text-sm text-muted-foreground">You can still choose the closest stack yourself.</p>
            <Button onClick={onChoose}>Choose the stack</Button>
          </div>
        ) : (
          <p className="text-sm text-muted-foreground">A build project Owner can choose the stack.</p>
        )}
      </StageSection>
    )
  }
  const missing = advice?.missingConnections ?? []
  return (
    <StageSection id="stack-recommendation" title={advice?.fits ? 'Recommended stack' : 'Chosen stack'}>
      {advice?.fits && advice.summary && <p className="text-sm whitespace-pre-wrap break-words">{advice.summary}</p>}
      {!advice?.fits && (
        <p className="text-sm text-muted-foreground">
          {advice ? 'Nothing in the catalog fitted the idea, so a person chose this stack.' : 'A person chose this stack. There is no recommendation to compare it with.'}
        </p>
      )}
      {missing.length > 0 && (
        <Alert tone="warning" title={missing.length === 1 ? 'A connection is missing' : `${String(missing.length)} connections are missing`}>
          <p>
            {listOf(missing.map((p) => p.label))} {missing.length === 1 ? "isn't" : "aren't"} connected. You can approve the stack
            without {missing.length === 1 ? 'it' : 'them'}, and connect later, before the first deployment.
            {!canConnect && ' A build project Owner adds connections.'}
          </p>
          {advice?.differentStack && <p className="mt-1 break-words">{advice.differentStack}</p>}
        </Alert>
      )}
      <ul aria-label="Stack layers" className="divide-y divide-border/60">
        {rows.map((row) => (
          <LayerRow key={row.layer} row={row} canConnect={canConnect} />
        ))}
      </ul>
      {advice && <Uncovered advice={advice} />}
    </StageSection>
  )
}
