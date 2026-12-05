import { useId, useState } from 'react'

import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Link } from '../../../lib/navigation'
import {
  approvalModes,
  edgeKinds,
  edgeText,
  nodeIdPattern,
  nodeTitle,
  nodeTypeLabels,
  toolPolicies,
  type CanvasDocument,
  type CanvasEdge,
  type CanvasEdgeKind,
  type CanvasNode,
  type CanvasNodeData,
  type InvalidThen,
  type ToolPolicy,
} from './canvas-document'
import type { EditorAction, Selection } from './canvas-history'
import type { CanvasCatalog, CatalogItem, CatalogRule } from './palette'

type Dispatch = (action: EditorAction) => void

const edgeKindHelp: Record<CanvasEdgeKind, string> = {
  success: 'Success: on to the next node.',
  reject: 'Reject: from a gate back to an earlier node.',
  veto: 'Veto: from an agent with veto agents back to an earlier node or to the completed end.',
}

/** A fieldset of checkboxes (inputs, validators, veto agents, approval modes). */
function CheckList({ legend, options, value, onChange }: { legend: string; options: readonly CatalogItem[]; value: readonly string[]; onChange: (next: string[]) => void }) {
  const id = useId()
  return (
    <fieldset className="flex flex-col gap-1">
      <legend className="text-sm font-medium">{legend}</legend>
      {options.length === 0 ? (
        <p className="text-sm text-muted-foreground">None in this pack yet.</p>
      ) : (
        options.map((o) => (
          <label key={o.key} htmlFor={`${id}-${o.key}`} className="flex items-center gap-2 text-sm">
            <input
              id={`${id}-${o.key}`}
              type="checkbox"
              className="h-4 w-4"
              checked={value.includes(o.key)}
              onChange={(e) => {
                onChange(e.target.checked ? [...value, o.key] : value.filter((k) => k !== o.key))
              }}
            />
            {o.title} <code className="font-mono text-xs text-muted-foreground">{o.key}</code>
          </label>
        ))
      )}
    </fieldset>
  )
}

/**
 * FR-513, D-1.0.0-57: the pack's check rules, read-only. A stage names one as `validate`, `requires` or
 * `veto: [{ rule: key }]`, but the canvas document (§4.106) has no rule references until the picker ships in M95
 * (D-1.0.0-57), so until then they are added in YAML mode; each links to its rule.
 */
function CheckRules({ rules }: { rules: readonly CatalogRule[] | undefined }) {
  if (rules === undefined) {
    return null
  }
  return (
    <div role="group" aria-labelledby="canvas-inspector-rules" className="flex flex-col gap-1 text-sm">
      <p id="canvas-inspector-rules" className="font-medium">
        Check rules
      </p>
      <p className="text-muted-foreground">
        The canvas can’t add a rule to a node yet. To check this node’s output with one, use YAML mode: validate, requires or veto with {'{ rule: key }'}.
      </p>
      {rules.length === 0 ? (
        <p className="text-muted-foreground">This pack has no check rules.</p>
      ) : (
        <ul aria-label="This pack's check rules" className="flex flex-col gap-1">
          {rules.map((r) => (
            <li key={r.key}>
              <Link to={r.link.to} params={r.link.params} className="underline-offset-4 hover:underline">
                {r.title}
              </Link>{' '}
              <code className="font-mono text-xs text-muted-foreground">{r.key}</code>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

/** A select of pack components, with "none" first and any unknown current key kept as an option. */
function KeySelect({ label, options, value, onChange, hint }: { label: string; options: readonly CatalogItem[]; value: string; onChange: (key: string) => void; hint?: string }) {
  const known = value === '' || options.some((o) => o.key === value)
  return (
    <SelectField label={label} hint={hint} value={value} onChange={(e) => { onChange(e.target.value) }}>
      <option value="">None</option>
      {options.map((o) => (
        <option key={o.key} value={o.key}>
          {o.title} ({o.key})
        </option>
      ))}
      {!known && <option value={value}>{value} (not in this pack)</option>}
    </SelectField>
  )
}

/** FR-461: rename a node (its id is its stage id); applied on Enter or when the field loses focus. */
function NodeId({ node, doc, dispatch }: { node: CanvasNode; doc: CanvasDocument; dispatch: Dispatch }) {
  const [text, setText] = useState(node.id)
  const problem = !nodeIdPattern.test(text)
    ? 'Use 2–40 lower-case letters, digits and underscores, starting with a letter.'
    : text !== node.id && doc.nodes.some((n) => n.id === text)
      ? 'Another node already has this id.'
      : undefined
  const apply = () => {
    if (!problem && text !== node.id) {
      dispatch({ type: 'rename-node', id: node.id, newId: text })
    }
  }
  return (
    <TextField
      label="Id"
      hint="The stage id in the compiled pipeline."
      value={text}
      error={problem}
      autoComplete="off"
      maxLength={40}
      onChange={(e) => { setText(e.target.value) }}
      onBlur={apply}
      onKeyDown={(e) => {
        if (e.key === 'Enter') {
          e.preventDefault()
          apply()
        }
      }}
    />
  )
}

/** FR-461: connect the selected node to another one, by keyboard ("Connect to…"). */
function ConnectTo({ node, doc, dispatch }: { node: CanvasNode; doc: CanvasDocument; dispatch: Dispatch }) {
  const others = doc.nodes.filter((n) => n.id !== node.id)
  const [target, setTarget] = useState('')
  const [kind, setKind] = useState<CanvasEdgeKind>('success')
  const chosen = others.some((n) => n.id === target) ? target : (others[0]?.id ?? '')
  if (node.type === 'end') {
    return <p className="text-sm text-muted-foreground">An end has no outgoing edges.</p>
  }
  if (others.length === 0) {
    return <p className="text-sm text-muted-foreground">Add another node to connect this one to it.</p>
  }
  return (
    <fieldset className="flex flex-col gap-2">
      <legend className="text-sm font-medium">Connect to…</legend>
      <SelectField label="Target node" value={chosen} onChange={(e) => { setTarget(e.target.value) }}>
        {others.map((n) => (
          <option key={n.id} value={n.id}>
            {nodeTitle(n)} ({n.id})
          </option>
        ))}
      </SelectField>
      <SelectField label="Edge kind" hint={edgeKindHelp[kind]} value={kind} onChange={(e) => { setKind(e.target.value as CanvasEdgeKind) }}>
        {edgeKinds.map((k) => (
          <option key={k} value={k}>
            {k}
          </option>
        ))}
      </SelectField>
      <div>
        <Button
          variant="secondary"
          onClick={() => {
            dispatch({ type: 'connect', source: node.id, target: chosen, kind })
          }}
        >
          Connect
        </Button>
      </div>
    </fieldset>
  )
}

function NodeFields({ node, catalog, set }: { node: CanvasNode; catalog: CanvasCatalog; set: (field: keyof CanvasNodeData, data: CanvasNodeData) => void }) {
  const d = node.data
  const patch = <K extends keyof CanvasNodeData>(field: K, value: CanvasNodeData[K]) => {
    set(field, { ...d, [field]: value })
  }
  switch (node.type) {
    case 'agent': {
      const retry = d.onInvalid?.retry ?? 0
      return (
        <>
          <KeySelect label="Agent" options={catalog.agents} value={d.agent ?? ''} onChange={(v) => { patch('agent', v) }} />
          <CheckList legend="Inputs" options={catalog.artifacts} value={d.inputs ?? []} onChange={(v) => { patch('inputs', v) }} />
          <KeySelect label="Output artefact" options={catalog.artifacts} value={d.output ?? ''} onChange={(v) => { patch('output', v) }} />
          <CheckList legend="Validator agents" options={catalog.agents} value={d.validators ?? []} onChange={(v) => { patch('validators', v) }} />
          <TextField
            label="Retries when invalid"
            hint="Attempts with the validators' feedback (0–5); 0 means no retry policy."
            type="number"
            min={0}
            max={5}
            value={String(retry)}
            onChange={(e) => {
              const n = Math.max(0, Math.min(5, Math.round(Number(e.target.value) || 0)))
              const next: CanvasNodeData = { ...d }
              if (n === 0) {
                delete next.onInvalid
              } else {
                next.onInvalid = { retry: n, then: d.onInvalid?.then ?? 'escalate' }
              }
              set('onInvalid', next)
            }}
          />
          {d.onInvalid && (
            <SelectField
              label="Then"
              value={d.onInvalid.then}
              onChange={(e) => { patch('onInvalid', { retry, then: e.target.value as InvalidThen }) }}
            >
              <option value="escalate">Escalate to a person</option>
              <option value="fail">Fail the run</option>
            </SelectField>
          )}
          <CheckList legend="Veto agents" options={catalog.agents} value={d.veto ?? []} onChange={(v) => { patch('veto', v) }} />
          <CheckRules rules={catalog.rules} />
          <SelectField label="Tool policy" value={d.toolPolicy ?? 'read'} onChange={(e) => { patch('toolPolicy', e.target.value as ToolPolicy) }}>
            {toolPolicies.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </SelectField>
        </>
      )
    }
    case 'gate':
      return (
        <>
          <TextField label="Gate type" hint="For example post_approval." autoComplete="off" value={d.gateType ?? ''} onChange={(e) => { patch('gateType', e.target.value) }} />
          <KeySelect label="Approves" options={catalog.artifacts} value={d.approves ?? ''} onChange={(v) => { patch('approves', v) }} />
          <CheckList
            legend="Approval modes"
            options={approvalModes.map((m) => ({ key: m, title: m.charAt(0).toUpperCase() + m.slice(1) }))}
            value={d.modes ?? []}
            onChange={(v) => { patch('modes', v as CanvasNodeData['modes']) }}
          />
          <TextAreaField label="Description" rows={3} value={d.description ?? ''} onChange={(e) => { patch('description', e.target.value) }} />
        </>
      )
    case 'flow': {
      const flow = catalog.flows.find((f) => f.key === d.flow)
      return (
        <>
          <KeySelect label="Flow" options={catalog.flows} value={d.flow ?? ''} onChange={(v) => { patch('flow', v) }} />
          <CheckList legend="Inputs" options={catalog.artifacts} value={d.inputs ?? []} onChange={(v) => { patch('inputs', v) }} />
          <KeySelect label="Output artefact" options={catalog.artifacts} value={d.output ?? ''} onChange={(v) => { patch('output', v) }} />
          {flow?.kind === 'ensemble' && (
            <KeySelect label="Each member's artefact" options={catalog.artifacts} value={d.branchOutput ?? ''} onChange={(v) => { patch('branchOutput', v) }} />
          )}
          {flow?.kind === 'debate' &&
            flow.branches.map((branch) => (
              <KeySelect
                key={branch}
                label={`Side ${branch}: artefact`}
                options={catalog.artifacts}
                value={d.branchOutputs?.[branch] ?? ''}
                onChange={(v) => { patch('branchOutputs', { ...d.branchOutputs, [branch]: v }) }}
              />
            ))}
        </>
      )
    }
    case 'end':
      return (
        <SelectField label="The run" value={d.status ?? 'completed'} onChange={(e) => { patch('status', e.target.value as 'completed' | 'failed') }}>
          <option value="completed">Completes</option>
          <option value="failed">Fails</option>
        </SelectField>
      )
  }
}

function EdgeFields({ edge, doc, dispatch }: { edge: CanvasEdge; doc: CanvasDocument; dispatch: Dispatch }) {
  const update = (kind: CanvasEdgeKind, maxIterations?: number) => {
    dispatch({ type: 'update-edge', id: edge.id, kind, ...(maxIterations !== undefined ? { maxIterations } : {}) })
  }
  return (
    <>
      <p className="text-sm">{edgeText(doc, edge)}</p>
      <SelectField label="Edge kind" hint={edgeKindHelp[edge.kind]} value={edge.kind} onChange={(e) => { update(e.target.value as CanvasEdgeKind, edge.maxIterations) }}>
        {edgeKinds.map((k) => (
          <option key={k} value={k}>
            {k}
          </option>
        ))}
      </SelectField>
      {edge.kind === 'reject' && (
        <TextField
          label="Loop at most"
          hint="Times the run may go back along this edge (1–100; 3 when empty)."
          type="number"
          min={1}
          max={100}
          value={edge.maxIterations === undefined ? '' : String(edge.maxIterations)}
          onChange={(e) => {
            const raw = e.target.value.trim()
            update('reject', raw === '' ? undefined : Math.max(1, Math.min(100, Math.round(Number(raw) || 1))))
          }}
        />
      )}
    </>
  )
}

/**
 * FR-461: the inspector edits the selected node (agent, inputs, output artefact, validator agents and retry policy, veto,
 * gate type, approval modes and description, tool policy) or edge (kind, loop cap), and connects the selected node by
 * keyboard. Read-only for a Viewer (the fields are disabled; the outline still lists everything).
 */
export function Inspector({ doc, selection, catalog, readOnly, dispatch }: { doc: CanvasDocument; selection: Selection; catalog: CanvasCatalog; readOnly: boolean; dispatch: Dispatch }) {
  const node = selection?.kind === 'node' ? doc.nodes.find((n) => n.id === selection.id) : undefined
  const edge = selection?.kind === 'edge' ? doc.edges.find((e) => e.id === selection.id) : undefined
  let heading = 'Inspector'
  let body
  if (node) {
    heading = `${nodeTypeLabels[node.type]} node: ${nodeTitle(node)}`
    body = (
      <>
        <NodeId key={node.id} node={node} doc={doc} dispatch={dispatch} />
        <TextField
          label="Title"
          autoComplete="off"
          maxLength={200}
          value={node.data.title ?? ''}
          onChange={(e) => {
            dispatch({ type: 'update-node', id: node.id, field: 'title', data: { ...node.data, title: e.target.value } })
          }}
        />
        <NodeFields node={node} catalog={catalog} set={(field, data) => { dispatch({ type: 'update-node', id: node.id, field, data }) }} />
        {!readOnly && <ConnectTo key={`connect-${node.id}`} node={node} doc={doc} dispatch={dispatch} />}
      </>
    )
  } else if (edge) {
    heading = 'Edge'
    body = <EdgeFields edge={edge} doc={doc} dispatch={dispatch} />
  } else {
    body = <p className="text-sm text-muted-foreground">Select a node or an edge, on the canvas or in the outline, to see its settings.</p>
  }
  return (
    <section aria-labelledby="canvas-inspector-title" className="flex flex-col gap-3">
      <h3 id="canvas-inspector-title" className="text-sm font-semibold">
        {heading}
      </h3>
      <fieldset disabled={readOnly} className="flex min-w-0 flex-col gap-3">
        <legend className="sr-only">Settings</legend>
        {body}
        {!readOnly && (node ?? edge) && (
          <div>
            <Button
              variant="danger"
              onClick={() => {
                dispatch({ type: 'remove', target: node ? { kind: 'node', id: node.id } : { kind: 'edge', id: edge?.id ?? '' } })
              }}
            >
              {node ? 'Delete node' : 'Delete edge'}
            </Button>
          </div>
        )}
      </fieldset>
    </section>
  )
}
