import { createContext, use, useState } from 'react'

import { agentKeyLabel, llmRefusal, llmRefusalLine } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { buttonClasses } from '../ui/button-classes'
import { FailureCallout } from './failure-callout'

/**
 * Where the project's LLM settings are: a Build project's (`/build/…`) or an engine project's (`/engine/…`); `other`
 * (an app workspace) has no settings page to link to.
 */
export interface LlmRefusalProject {
  id: string
  kind: 'build' | 'engine' | 'other'
}

/** The LlmRefusal project of a project kind on the wire (`sdlc` is a Build project). */
export const refusalProject = (id: string, kind: string): LlmRefusalProject => ({
  id,
  kind: kind === 'sdlc' ? 'build' : kind === 'engine' ? 'engine' : 'other',
})

/**
 * FR-610: the agents of an engine project's pack that the user can edit there and that have their own LLM choice (an own
 * pack or project copy, for a writer). A model refusal links "Edit {agent}" only for these; every other agent (on the
 * project default, or in an official pack) is fixed in Settings → LLM. Set by the engine project layout; without it
 * (the gate inbox, app workspaces) no agent gets an edit link.
 */
export const LlmRefusalAgentsContext = createContext<{ projectId: string; editable: ReadonlySet<string> } | null>(null)

/** True when `error` is a PROVIDER_NOT_CONFIGURED or MODEL_UNAVAILABLE refusal that names its agents (FR-610). */
export const isLlmRefusal = (error: unknown) => llmRefusal(error) !== null

/**
 * FR-610: one action's refusal state. `take(error)` keeps a PROVIDER_NOT_CONFIGURED or MODEL_UNAVAILABLE refusal that
 * names its agents and returns true (the host then skips its usual message); `clear()` before the next attempt.
 */
export function useLlmRefusal() {
  const [refusal, setRefusal] = useState<unknown>(null)
  return {
    refusal,
    take: (error: unknown) => {
      if (!isLlmRefusal(error)) {
        return false
      }
      setRefusal(error)
      return true
    },
    clear: () => {
      setRefusal(null)
    },
  }
}

const happened = {
  PROVIDER_NOT_CONFIGURED: 'Some agents run on a provider this project has no usable connection for:',
  MODEL_UNAVAILABLE: 'Some agents are set to a model that isn’t available:',
} as const

const linkClass = 'inline-flex min-h-6 items-center text-primary underline underline-offset-4'

/**
 * FR-610: a run start refused because of its agents' LLM, as a readable list: each agent with its provider (no usable
 * connection) or model (retired), and links to what fixes it: the project's LLM settings and Connections for a missing
 * connection; the LLM settings (Build) or the pack agent's editor (engine) for a model. Renders nothing for any other
 * error, so hosts show it in place of their usual message when `isLlmRefusal(error)`.
 */
export function LlmRefusal({
  error,
  project,
  title = 'The run wasn’t started',
  did = 'Nothing was started.',
}: {
  error: unknown
  project: LlmRefusalProject
  title?: string
  /** What Tevrin did (a gate decision: "Your decision wasn’t recorded."). */
  did?: string
}) {
  const ownAgents = use(LlmRefusalAgentsContext)
  const refusal = llmRefusal(error)
  if (!refusal) {
    return null
  }
  // Engine model refusals: the agents with their own choice in a pack the user can edit get an edit link; the rest
  // (on the project default, or in an official pack) are fixed in Settings → LLM.
  const canEdit = (agent: string) =>
    refusal.code === 'MODEL_UNAVAILABLE' && project.kind === 'engine' && ownAgents?.projectId === project.id && ownAgents.editable.has(agent)
  const inPack = refusal.agents.filter((a) => canEdit(a.agent)).length
  const inSettings = refusal.agents.length - inPack
  const settings =
    project.kind === 'other' ? null : project.kind === 'build' ? (
      <Link to="/build/$projectId/settings/$section" params={{ projectId: project.id, section: 'llm' }} className={buttonClasses('secondary')}>
        Open LLM settings
      </Link>
    ) : (
      <Link to="/engine/$id/settings/$section" params={{ id: project.id, section: 'llm' }} className={buttonClasses('secondary')}>
        Open LLM settings
      </Link>
    )
  return (
    <FailureCallout
      role="alert"
      testId="llm-refusal"
      title={title}
      happened={
        <>
          {happened[refusal.code]}
          <ul className="mt-1 list-disc pl-5">
            {refusal.agents.map((a) => (
              <li key={`${a.agent}:${a.provider}:${a.model}`}>
                {llmRefusalLine(refusal.code, a)}
                {canEdit(a.agent) && (
                  <>
                    {' '}
                    <Link to="/engine/$id/agents/$key" params={{ id: project.id, key: a.agent }} className={linkClass}>
                      Edit {agentKeyLabel(a.agent)}
                    </Link>
                  </>
                )}
              </li>
            ))}
          </ul>
        </>
      }
      did={did}
      canDo={
        refusal.code === 'PROVIDER_NOT_CONFIGURED'
          ? 'Bind a connection for each provider in the LLM settings (add a key in Connections first if you have none), or set those agents to Use project default.'
          : inSettings === 0
            ? 'Choose another model for each agent in the pack, then start again.'
            : inPack === 0
              ? 'Choose another model for each agent in the LLM settings, then start again.'
              : 'Choose another model for the linked agents in the pack, and for the others in the LLM settings, then start again.'
      }
      actions={
        <>
          {inSettings > 0 && settings}
          {refusal.code === 'PROVIDER_NOT_CONFIGURED' && (
            <Link to="/settings/connections" className={buttonClasses('ghost')}>
              Add a key in Connections
            </Link>
          )}
        </>
      }
    />
  )
}
