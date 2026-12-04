import type { ReactNode } from 'react'

import { Link } from '../../../lib/navigation'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { usePackComponents } from '../pack-api'
import { tierLabels } from '../tools/tool-model'

/**
 * FR-453, FR-455: the pack tools an agent may call, as checkboxes (each with its method and tier). A stage still offers
 * only the tools its pipeline lists. A tool the agent names that the pack no longer has stays listed, so saving keeps it
 * visible until it is cleared.
 */
export function AgentToolsField({
  id,
  value,
  onChange,
  readOnly,
  error,
}: {
  id: string
  value: readonly string[]
  onChange: (tools: string[]) => void
  readOnly: boolean
  error: string | undefined
}) {
  const { project } = useEngineProject()
  const tools = usePackComponents(project.id, 'tools')
  const known = tools.isSuccess ? tools.data.map((t) => t.key) : []
  const unknown = tools.isSuccess ? value.filter((k) => !known.includes(k)) : []
  const toggle = (key: string, on: boolean) => {
    onChange(on ? [...value, key].sort() : value.filter((k) => k !== key))
  }

  let body: ReactNode
  if (tools.isPending) {
    body = <p className="text-sm text-muted-foreground">Loading the pack's tools…</p>
  } else if (tools.isError) {
    body = <p className="text-sm text-muted-foreground">The pack's tools couldn't load.{value.length > 0 ? ` May call: ${value.join(', ')}.` : ''}</p>
  } else if (tools.data.length === 0 && unknown.length === 0) {
    body = (
      <p className="text-sm text-muted-foreground">
        This pack has no tools yet, so the agent calls none.{' '}
        <Link to={engineRoutes.tools} params={{ id: project.id }} className="underline underline-offset-4">
          Add a tool
        </Link>
      </p>
    )
  } else {
    body = (
      <ul className="flex flex-col gap-1">
        {tools.data.map((tool) => (
          <li key={tool.key}>
            <label className="flex min-h-11 items-center gap-2 text-sm">
              <input
                type="checkbox"
                className="size-4 accent-primary"
                checked={value.includes(tool.key)}
                disabled={readOnly}
                onChange={(e) => {
                  toggle(tool.key, e.target.checked)
                }}
              />
              {tool.title}
              <span className="text-muted-foreground">
                ({tool.method}, {tierLabels[tool.tier].toLowerCase()})
              </span>
            </label>
          </li>
        ))}
        {unknown.map((key) => (
          <li key={key}>
            <label className="flex min-h-11 items-center gap-2 text-sm">
              <input
                type="checkbox"
                className="size-4 accent-primary"
                checked
                disabled={readOnly}
                onChange={() => {
                  toggle(key, false)
                }}
              />
              {key}
              <span className="text-muted-foreground">(not in this pack)</span>
            </label>
          </li>
        ))}
      </ul>
    )
  }

  return (
    <fieldset id={id} className="flex flex-col gap-1" aria-describedby={error ? `${id}-error` : undefined}>
      <legend className="text-sm font-medium">Tools</legend>
      <p className="text-sm text-muted-foreground">The pack tools this agent may call. A destructive tool always waits for an approval.</p>
      {body}
      {error && (
        <p id={`${id}-error`} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </fieldset>
  )
}
