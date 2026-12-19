import { Check } from 'lucide-react'
import type { ReactNode } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { useBitbucketConnections } from '../bitbucket/bitbucket-api'
import { connectionLabel } from '../connections/connection-format'
import type { LlmProviderOption } from '../connections/connections-api'
import { usePlatformConnections } from '../connections/platform-connections-api'
import { resourceNouns } from '../deployments/deployment-format'
import { gitlabHost, useGitLabConnections } from '../gitlab/gitlab-api'
import { useStackCatalog } from '../stack/stack-api'
import { CompositionRows } from '../stack/stack-summary'
import { parsePicks, pickedItemCount } from '../trackers/tracker-picks'
import { agentKeys, agentLabels, approvalModeLabels, llmProviderLabels } from './labels'
import { catalogModel } from './model-picker'
import { wizardAgentModelFields, wizardAgentProviderFields, type WizardValues } from './schemas'
import type { HostSetupFailure } from './wizard-host-setup'
import { hostValues, isHostChosen, partsOfHost, type WizardHost, wizardHosts } from './wizard-hosts'
import { gitModeOptionLabels, releasedLabel, sourceLabels, stepIndex, type StepKey, stepKeys, toDeploymentRequest, versionText } from './wizard-request'
import { selectionOfValues, separatePartsOf } from './wizard-stack'

/** FR-436: the wizard's step indicator, host setup outcome and the Review & create summary. */

/** §7: the project was created, but part of its hosts' setup wasn't: what failed, and where to finish it. */
export function HostSetupOutcome({ projectId, failures }: { projectId: string; failures: readonly HostSetupFailure[] }) {
  return (
    <div className={cn(panelClass, 'flex max-w-2xl flex-col gap-4 p-4')}>
      <Alert tone="warning" role="alert" title="The build project is created, but part of its deployment setup isn't">
        <p>Nothing else is affected. Finish these in Settings → Deployment:</p>
        <ul aria-label="Setup that didn't finish" data-testid="host-setup-failures" className="mt-2 list-disc pl-5">
          {failures.map((f) => (
            <li key={f.title}>
              <span className="font-medium">{f.title}:</span> {f.message}
            </li>
          ))}
        </ul>
      </Alert>
      <div className="flex flex-wrap gap-2">
        <Link to="/build/$projectId/settings/$section" params={{ projectId, section: 'deployment' }} className={buttonClasses('primary')}>
          Open Settings → Deployment
        </Link>
        <Link to="/build/$projectId" params={{ projectId }} className={buttonClasses('secondary')}>
          Go to the project
        </Link>
      </div>
    </div>
  )
}

export function StepIndicator({ current, titles }: { current: number; titles: readonly string[] }) {
  return (
    <ol aria-label="Wizard steps" className="mb-6 flex flex-wrap items-center gap-2 text-sm">
      {titles.map((title, index) => (
        <li
          key={stepKeys[index]}
          aria-current={index === current ? 'step' : undefined}
          className={cn(
            'flex min-h-9 items-center gap-2 rounded-lg border px-3',
            index === current
              ? 'border-primary/60 bg-primary/10 font-medium text-foreground'
              : index < current
                ? 'border-border/60 bg-card text-foreground'
                : 'border-dashed border-border/60 text-muted-foreground',
          )}
        >
          <span
            aria-hidden
            className={cn(
              'flex size-5 items-center justify-center rounded-full font-mono text-xs',
              index === current
                ? 'bg-primary text-primary-foreground'
                : index < current
                  ? 'bg-success/20 text-success'
                  : 'bg-muted text-muted-foreground',
            )}
          >
            {index < current ? (
              <Check className="size-3" />
            ) : index === current ? (
              <span className="size-1.5 rounded-full bg-primary-foreground" />
            ) : null}
          </span>
          <span className="sr-only">{index < current ? 'Completed: ' : ''}</span>
          {index + 1}. {title}
        </li>
      ))}
    </ol>
  )
}

function SummaryRow({ term, children }: { term: string; children: ReactNode }) {
  return (
    <div className="grid gap-1 py-2 sm:grid-cols-3">
      <dt className="text-sm font-medium text-muted-foreground">{term}</dt>
      <dd className="whitespace-pre-wrap break-words sm:col-span-2">{children}</dd>
    </div>
  )
}

function SummarySection({ title, step, onEdit, children }: {
  title: string
  step: StepKey
  onEdit: (step: number) => void
  children: ReactNode
}) {
  return (
    <section aria-label={title} className="rounded-xl border border-border/60 bg-background p-4">
      <div className="flex items-center justify-between gap-2">
        <h3 className="font-semibold">{title}</h3>
        <Button
          variant="ghost"
          aria-label={`Edit ${title.toLowerCase()}`}
          onClick={() => {
            onEdit(stepIndex(step))
          }}
        >
          Edit
        </Button>
      </div>
      <dl className="divide-y divide-border/60">{children}</dl>
    </section>
  )
}

/** FR-114: the composition in the summary, layer by layer (names from the catalog). */
function StackReview({ values }: { values: WizardValues }) {
  const catalog = useStackCatalog()
  return <CompositionRows catalog={catalog.data} value={selectionOfValues(values)} />
}

/** FR-136: the GitLab connection the project is bound to ("ada on GitLab.com (gitlab.com)"). */
function GitLabConnectionSummary({ connectionId }: { connectionId: string }) {
  const connections = useGitLabConnections()
  const c = connections.data?.find((x) => x.id === connectionId)
  return (
    <SummaryRow term="GitLab connection">
      {c
        ? `${c.login} on ${c.instanceName} (${gitlabHost(c.instanceBaseUrl)})`
        : connections.isPending
          ? 'Loading…'
          : connections.isError
            ? "Your GitLab connections couldn't load"
            : 'Connection not found. Choose another under Repository.'}
    </SummaryRow>
  )
}

/** FR-136: the Bitbucket connection the project is bound to ("ada (OAuth)"). */
function BitbucketConnectionSummary({ connectionId }: { connectionId: string }) {
  const connections = useBitbucketConnections()
  const c = connections.data?.find((x) => x.id === connectionId)
  return (
    <SummaryRow term="Bitbucket connection">
      {c
        ? `${c.login} (${c.authKind === 'oauth' ? 'OAuth' : 'API token'})`
        : connections.isPending
          ? 'Loading…'
          : connections.isError
            ? "Your Bitbucket connections couldn't load"
            : 'Connection not found. Choose another under Repository.'}
    </SummaryRow>
  )
}

/** §7: one chosen host in the summary: what happens to it, and the connection (never a connection string). */
function HostSummary({ host, values }: { host: WizardHost; values: WizardValues }) {
  const v = hostValues(values, host.slot)
  const connections = usePlatformConnections({ enabled: isHostChosen(values, host.slot) && host.needsConnection })
  const connection = connections.data?.find((c) => c.id === v.connectionId)
  const noun = host.kind === 'group' ? 'project' : host.kind === 'target' ? resourceNouns[host.provider] : 'database'
  const action =
    !isHostChosen(values, host.slot)
      ? 'Set up later'
      : host.kind === 'group' && host.capability === 'shared_setup' && v.mode === 'link'
        ? 'Link existing projects'
      : host.provider === 'external'
        ? 'Connection string entered (not shown)'
        : v.mode === 'link'
          ? `Link existing ${noun} ${v.resourceId.trim()}`
          : !host.needsConnection
            ? 'Turn on'
            : v.name.trim()
              ? `New ${noun} ${v.name.trim()}`
              : `New ${noun}`
  return (
    <>
      <SummaryRow term={host.title}>{action}</SummaryRow>
      {isHostChosen(values, host.slot) && host.needsConnection && (
        <SummaryRow term={`${host.title}: connection`}>{connection ? connectionLabel(connection) : v.connectionId}</SummaryRow>
      )}
    </>
  )
}

/**
 * The Deployment step in the summary. A composed stack: its hosts (§7). Without a stack: "Vercel", the connection, and the
 * new or existing Vercel project (FR-88).
 */
function DeploymentSummary({ values }: { values: WizardValues }) {
  if (values.stackKind === 'infer') {
    return <SummaryRow term="Deployment">Set up on the Analysis page, once the stack is approved</SummaryRow>
  }
  if (values.stackKind === 'compose') {
    const hosts = wizardHosts(values)
    const separate = hosts.filter((h) => h.kind !== 'group' && separatePartsOf(values.stackSeparateParts).includes(partsOfHost(h)[0] ?? ''))
    return hosts.length === 0 ? (
      <SummaryRow term="Deployment">No hosts in the stack</SummaryRow>
    ) : (
      <>
        {hosts.map((host) => (
          <HostSummary key={host.slot} host={host} values={values} />
        ))}
        {separate.length > 0 && <SummaryRow term="In their own projects">{separate.map((h) => h.title).join('; ')}</SummaryRow>}
      </>
    )
  }
  return <VercelDeploymentSummary values={values} />
}

function VercelDeploymentSummary({ values }: { values: WizardValues }) {
  const request = toDeploymentRequest(values)
  const connections = usePlatformConnections({ enabled: request !== null, provider: 'vercel' })
  if (!request) {
    return <SummaryRow term="Deployment">Skipped</SummaryRow>
  }
  const connection = connections.data?.find((c) => c.id === request.connectionId)
  return (
    <>
      <SummaryRow term="Provider">Vercel</SummaryRow>
      <SummaryRow term="Connection">{connection ? connectionLabel(connection) : request.connectionId}</SummaryRow>
      <SummaryRow term="Vercel project">
        {request.create
          ? `New project ${request.create.name} (root ${request.create.rootDirectory ?? '.'})`
          : `Existing project ${request.vercelProjectId ?? ''}`}
      </SummaryRow>
    </>
  )
}

/** FR-159: the AI model section in the summary (provider, connection, default model and any per-agent models). */
function LlmSummary({ values, options }: { values: WizardValues; options: readonly LlmProviderOption[] | undefined }) {
  if (!values.llmProvider) {
    return <SummaryRow term="AI provider">Not chosen</SummaryRow>
  }
  const option = options?.find((p) => p.provider === values.llmProvider)
  const catalog = option?.catalog ?? []
  const modelText = (id: string) => {
    const m = catalogModel(catalog, id)
    return m ? `${m.name} (${m.id})` : id
  }
  const connection = option?.connections.find((c) => c.id === values.llmCredentialId)
  return (
    <>
      <SummaryRow term="AI provider">{llmProviderLabels[values.llmProvider]}</SummaryRow>
      {values.llmCredentialId ? (
        <SummaryRow term="Connection">{connection ? connectionLabel(connection) : values.llmCredentialId}</SummaryRow>
      ) : (
        option?.reason === 'system_key' && <SummaryRow term="Connection">This server&apos;s key</SummaryRow>
      )}
      <SummaryRow term="Default model">{modelText(values.llmDefaultModel.trim())}</SummaryRow>
      {agentKeys.map((agent) => {
        // FR-607: only agents with a provider and model of their own; the rest use the default.
        const provider = values[wizardAgentProviderFields[agent]]
        const model = values[wizardAgentModelFields[agent]].trim()
        if (provider === '' || !model) {
          return null
        }
        const m = catalogModel(options?.find((p) => p.provider === provider)?.catalog ?? [], model)
        return (
          <SummaryRow key={agent} term={`${agentLabels[agent]} model`}>
            {llmProviderLabels[provider]} · {m ? `${m.name} (${m.id})` : model}
          </SummaryRow>
        )
      })}
    </>
  )
}

export function ReviewSummary({
  values,
  llmOptions,
  onEdit,
}: {
  values: WizardValues
  llmOptions: readonly LlmProviderOption[] | undefined
  onEdit: (step: number) => void
}) {
  const pat = values.gitMode === 'github_pat'
  const app = values.gitMode === 'github_app'
  const importing = values.source === 'import'
  return (
    <div className="flex flex-col gap-4">
      <SummarySection title="Source" step="source" onEdit={onEdit}>
        <SummaryRow term="Source">{sourceLabels[values.source]}</SummaryRow>
      </SummarySection>
      <SummarySection title={importing ? 'Request' : 'Project idea'} step="idea" onEdit={onEdit}>
        <SummaryRow term="Name">{values.name.trim()}</SummaryRow>
        <SummaryRow term={importing ? 'Request' : 'Idea'}>{values.idea.trim()}</SummaryRow>
        {pickedItemCount(parsePicks(values.sourceImports)) > 0 && (
          <SummaryRow term="Imported items">
            {parsePicks(values.sourceImports)
              .flatMap((p) => p.items.map((item) => item.key))
              .join(', ')}
          </SummaryRow>
        )}
      </SummarySection>
      <SummarySection title="Repository" step="repository" onEdit={onEdit}>
        <SummaryRow term="Mode">{gitModeOptionLabels[values.gitMode]}</SummaryRow>
        {(app || values.gitMode === 'gitlab' || values.gitMode === 'bitbucket') && (
          <SummaryRow term="Repository">{values.repoFullName}</SummaryRow>
        )}
        {values.gitMode === 'gitlab' && <GitLabConnectionSummary connectionId={values.gitlabConnectionId} />}
        {values.gitMode === 'bitbucket' && <BitbucketConnectionSummary connectionId={values.bitbucketConnectionId} />}
        {(app || values.gitMode === 'gitlab' || values.gitMode === 'bitbucket') && values.repoHasCode && !importing && (
          <SummaryRow term="Existing code">Tevrin builds on it (treated as an import that was never released)</SummaryRow>
        )}
        {pat && <SummaryRow term="Repository URL">{values.repoUrl.trim()}</SummaryRow>}
        {importing && values.gitMode === 'local' && (
          <SummaryRow term="Repository path">{values.localSourcePath.trim()}</SummaryRow>
        )}
        <SummaryRow term="Default branch">{values.defaultBranch.trim()}</SummaryRow>
        {pat && <SummaryRow term="Access token">{values.gitToken ? 'Provided' : 'Not provided'}</SummaryRow>}
        {importing && <SummaryRow term="Currently released version">{releasedLabel(values)}</SummaryRow>}
        {/* FR-177: every new project starts with credit on; an Owner changes it under Settings → Git. */}
        <SummaryRow term="Credit people on commits">On</SummaryRow>
      </SummarySection>
      <SummarySection title="Version" step="version" onEdit={onEdit}>
        {importing ? (
          <SummaryRow term="Version to develop">{versionText(values.developmentVersion)}</SummaryRow>
        ) : (
          <SummaryRow term="Initial version">{versionText(values.initialVersion)}</SummaryRow>
        )}
      </SummarySection>
      <SummarySection title="Stack" step="stack" onEdit={onEdit}>
        {values.stackKind === 'compose' ? (
          <StackReview values={values} />
        ) : values.stackKind === 'infer' ? (
          <SummaryRow term="Stack">Infer from the repository (reviewed on the Analysis page)</SummaryRow>
        ) : (
          <SummaryRow term="Stack">No stack (general)</SummaryRow>
        )}
      </SummarySection>
      <SummarySection title="Configuration" step="configuration" onEdit={onEdit}>
        <SummaryRow term="Approval mode">{approvalModeLabels[values.approvalMode]}</SummaryRow>
        <SummaryRow term="Compliance threshold">{Number(values.complianceThreshold).toFixed(2)}</SummaryRow>
        <SummaryRow term="Max files per step">{values.maxFilesPerStep}</SummaryRow>
        <SummaryRow term="Max review cycles">{values.maxReviewCycles}</SummaryRow>
        <SummaryRow term="Build fix attempts">{values.maxBuildFixAttempts}</SummaryRow>
        <SummaryRow term="Token budget">
          {values.tokenBudget.trim() ? `${Number(values.tokenBudget).toLocaleString()} tokens` : 'No limit'}
        </SummaryRow>
        <LlmSummary values={values} options={llmOptions} />
      </SummarySection>
      <SummarySection title="Deployment" step="deployment" onEdit={onEdit}>
        <DeploymentSummary values={values} />
      </SummarySection>
    </div>
  )
}
