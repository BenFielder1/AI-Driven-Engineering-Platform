import { Alert } from '../../../components/ui/alert'
import { useLlmProviders } from '../../connections/connections-api'
import { agentLabel, USE_PROJECT_DEFAULT } from '../agent-llm-choice'
import { llmProviderLabels } from '../llm-provider-labels'
import type { LlmSettings } from '../projects-api'
import { isKeyed, providerTurnedOff, TURNED_OFF } from './llm-form-model'
import { BindingSummary, KeyWarning, ModelWithFlag, usedByText } from './llm-parts'

/**
 * Read-only LLM settings for members who can't change them (FR-79: they can't bind or unbind): the default provider,
 * model and connection; each Build agent's choice (FR-607; engine projects have none, FR-608); and the connection bound
 * for every other provider the agents use.
 */
export function LlmReadOnly({ llm }: { llm: LlmSettings }) {
  const catalogs = useLlmProviders()
  const catalogOf = (provider: string) => catalogs.data?.find((o) => o.provider === provider)?.catalog ?? []
  const others = llm.connections.filter((c) => !c.isDefault)
  return (
    <section aria-labelledby="llm-title" className="flex max-w-2xl flex-col gap-4">
      <h2 id="llm-title" className="text-xl">
        LLM
      </h2>
      <p className="text-sm text-muted-foreground">Only project Owners can change the LLM settings or the bound connection.</p>
      {providerTurnedOff(llm) && (
        <Alert tone="warning" title="Provider turned off">
          <p>{TURNED_OFF} Agent runs of this project fail until a project Owner does.</p>
        </Alert>
      )}
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm">
        <dt className="font-medium">Provider</dt>
        <dd>{llmProviderLabels[llm.provider]}</dd>
        <dt className="font-medium">Default model</dt>
        <dd>
          <ModelWithFlag id={llm.defaultModel} catalog={catalogOf(llm.provider)} />
        </dd>
      </dl>
      {llm.agentKeys.length > 0 && (
        <div className="flex flex-col gap-2">
          <h3 className="label text-muted-foreground">Agents</h3>
          <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-sm" data-testid="llm-agents-read-only">
            {llm.agentKeys.map((agent) => {
              const c = llm.agents[agent]
              return (
                <div key={agent} className="contents">
                  <dt className="font-medium">{agentLabel(agent)}</dt>
                  <dd>
                    {c ? (
                      <span className="flex flex-wrap items-center gap-2">
                        <span>{llmProviderLabels[c.provider]}</span>
                        <ModelWithFlag id={c.model} catalog={catalogOf(c.provider)} />
                      </span>
                    ) : (
                      <span className="text-muted-foreground">{USE_PROJECT_DEFAULT}</span>
                    )}
                  </dd>
                </div>
              )
            })}
          </dl>
        </div>
      )}
      <div className="flex flex-col gap-2">
        <h3 className="label text-muted-foreground">Connection</h3>
        {llm.binding ? <BindingSummary binding={llm.binding} /> : !isKeyed(llm.provider) && <p className="text-sm">{llmProviderLabels[llm.provider]} needs no key.</p>}
        <KeyWarning llm={llm} provider={llm.provider} binding={llm.binding} />
      </div>
      {others.map((c) => (
        <div key={c.provider} className="flex flex-col gap-2" data-testid={`llm-connection-${c.provider}-read-only`}>
          <h3 className="label text-muted-foreground">{llmProviderLabels[c.provider]} connection</h3>
          {usedByText(c.usedBy) && <p className="text-sm text-muted-foreground">{usedByText(c.usedBy)}</p>}
          {c.binding ? (
            <BindingSummary binding={c.binding} testId={`llm-binding-${c.provider}`} />
          ) : (
            !c.configured && (
              <Alert tone="warning">
                <p>No {llmProviderLabels[c.provider]} connection is bound, so these agents can&apos;t run until a project Owner binds one.</p>
              </Alert>
            )
          )}
        </div>
      ))}
    </section>
  )
}
