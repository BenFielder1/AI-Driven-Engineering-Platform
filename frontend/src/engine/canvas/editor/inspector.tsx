import { useState } from 'react'

import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Link } from '../../../lib/navigation'
import { RoleCard } from '../../components/role-card'
import {
  approvalModes,
  checkAgents,
  diagnosticsFor,
  withChecks,
  edgeKinds,
  edgeText,
  nodeIdPattern,
  nodeTitle,
  nodeTypeLabels,
  toolPolicies,
  type CanvasDiagnostic,
  type CanvasDocument,
  type CanvasEdge,
  type CanvasEdgeKind,
  type CanvasNode,
  type CanvasNodeData,
  type InvalidThen,
  type ToolPolicy,
} from './canvas-document'
import type { EditorAction, Selection } from './canvas-history'
import { CheckList, fieldDiagnostics, KeySelect, RulePicker, rulesOfType } from './inspector-fields'
import type { CanvasCatalog } from './palette'

type Dispatch = (action: EditorAction) => void

const edgeKindHelp: Record<CanvasEdgeKind, string> = {
  success: 'Success: on to the next node.',
  reject: 'Reject: from a gate back to an earlier node.',
  veto: 'Veto: from an agent with veto agents back to an earlier node or to the completed end.',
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

/** FR-515, FR-516, FR-618: what each rule node's rule picker says. */
const ruleNodeCopy = {
  compute: { label: 'Compute rule', hint: "The pack's compute rule this node runs.", missing: 'not a compute rule of this pack' },
  fetch: { label: 'Data source rule', hint: "The pack's fetch rule this node runs: it only reads, so it needs no approval.", missing: 'not a fetch rule of this pack' },
  render: { label: 'Template rule', hint: "The pack's render rule this node runs: it builds a Markdown or text document.", missing: 'not a render rule of this pack' },
} as const

/**
 * FR-515, FR-516 (M95), FR-618 (1.1.0): a Compute, Data source or Render node: the rule it runs (a `compute`, `fetch` or
 * `render` rule of the pack, linked to its page), its output artefact (for a Render node, a Markdown or text one), optional
 * inputs (none: the artefacts the rule requires) and requirements.
 */
function RuleNodeFields({ node, catalog, diagnostics, patch }: { node: CanvasNode & { type: keyof typeof ruleNodeCopy }; catalog: CanvasCatalog; diagnostics: readonly CanvasDiagnostic[]; patch: Patch }) {
  const d = node.data
  const copy = ruleNodeCopy[node.type]
  const options = rulesOfType(catalog.rules, node.type)
  const chosen = options.find((r) => r.key === d.rule)
  const render = node.type === 'render'
  // A template writes a document, so a JSON artefact can't be its output (the API says so too: DEF_RULE_INPUT).
  const outputs = render ? catalog.artifacts.filter((a) => a.format !== 'json') : catalog.artifacts
  return (
    <>
      <KeySelect
        label={copy.label}
        hint={copy.hint}
        options={options}
        value={d.rule ?? ''}
        missing={copy.missing}
        diagnostics={fieldDiagnostics(diagnostics, 'rule')}
        onChange={(v) => { patch('rule', v) }}
      />
      {chosen && (
        <p className="text-sm">
          <Link to={chosen.link.to} params={chosen.link.params} className="underline underline-offset-4">
            {`Open rule ${chosen.title}`}
          </Link>
        </p>
      )}
      <KeySelect
        label="Output artefact"
        hint={render ? 'A Markdown or text artefact: a template writes a document, not JSON.' : undefined}
        options={outputs}
        value={d.output ?? ''}
        missing={render && catalog.artifacts.some((a) => a.key === d.output) ? 'a JSON artefact: choose a Markdown or text one' : undefined}
        diagnostics={fieldDiagnostics(diagnostics, 'output')}
        onChange={(v) => { patch('output', v) }}
      />
      <CheckList
        legend="Inputs"
        hint="Leave all unchecked to read the artefacts the rule requires, in the order it declares them."
        options={catalog.artifacts}
        value={d.inputs ?? []}
        diagnostics={fieldDiagnostics(diagnostics, 'inputs')}
        onChange={(v) => { patch('inputs', v) }}
      />
      <RulePicker legend="Requirement rules" hint="Check rules that must find nothing before this node runs." field="requires" data={d} rules={catalog.rules} diagnostics={diagnostics} patch={patch} />
    </>
  )
}

type Patch = <K extends keyof CanvasNodeData>(field: K, value: CanvasNodeData[K]) => void

function NodeFields({ node, catalog, diagnostics, set }: { node: CanvasNode; catalog: CanvasCatalog; diagnostics: readonly CanvasDiagnostic[]; set: (field: keyof CanvasNodeData, data: CanvasNodeData) => void }) {
  const d = node.data
  const patch: Patch = (field, value) => {
    set(field, { ...d, [field]: value })
  }
  switch (node.type) {
    case 'agent': {
      const retry = d.onInvalid?.retry ?? 0
      // FR-569: the chosen agent's role card (title, purpose, model, prompt version, tools with tiers).
      const role = catalog.agents.find((a) => a.key === d.agent)?.role
      return (
        <>
          <KeySelect label="Agent" options={catalog.agents} value={d.agent ?? ''} diagnostics={fieldDiagnostics(diagnostics, 'agent')} onChange={(v) => { patch('agent', v) }} />
          {role && (
            <div className="rounded-md border border-border p-3">
              <RoleCard role={role} headingLevel={4} compact />
            </div>
          )}
          <CheckList legend="Inputs" options={catalog.artifacts} value={d.inputs ?? []} diagnostics={fieldDiagnostics(diagnostics, 'inputs')} onChange={(v) => { patch('inputs', v) }} />
          <KeySelect label="Output artefact" options={catalog.artifacts} value={d.output ?? ''} diagnostics={fieldDiagnostics(diagnostics, 'output')} onChange={(v) => { patch('output', v) }} />
          <RulePicker
            legend="Requirement rules"
            hint="Check rules that must find nothing before this node runs."
            field="requires"
            data={d}
            rules={catalog.rules}
            diagnostics={diagnostics}
            patch={patch}
          />
          <CheckList
            legend="Validator agents"
            options={catalog.agents}
            value={checkAgents(d.validators)}
            diagnostics={fieldDiagnostics(diagnostics, 'validators', false)}
            onChange={(v) => { patch('validators', withChecks(d.validators, 'agent', v)) }}
          />
          <RulePicker
            legend="Validation rules"
            hint="Check rules run on the output; their findings are the retry feedback."
            field="validators"
            data={d}
            rules={catalog.rules}
            diagnostics={diagnostics}
            patch={patch}
          />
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
          <CheckList
            legend="Veto agents"
            options={catalog.agents}
            value={checkAgents(d.veto)}
            diagnostics={fieldDiagnostics(diagnostics, 'veto', false)}
            onChange={(v) => { patch('veto', withChecks(d.veto, 'agent', v)) }}
          />
          <RulePicker legend="Veto rules" hint="Check rules that veto the output when they find anything." field="veto" data={d} rules={catalog.rules} diagnostics={diagnostics} patch={patch} />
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
    case 'compute':
    case 'fetch':
    case 'render':
      return <RuleNodeFields node={{ ...node, type: node.type }} catalog={catalog} diagnostics={diagnostics} patch={patch} />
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
 * keyboard. FR-569: an agent node shows its agent's role card. FR-513 (M95, D-1.0.0-57): an agent node also picks the pack's check rules for its validation, requirements and
 * veto, and a Compute, Data source or Render node its rule (FR-515, FR-516, FR-618); the API's problems at those fields show under them. Read-only for a Viewer (the fields are disabled; the outline still lists everything).
 */
export function Inspector({
  doc,
  selection,
  catalog,
  diagnostics,
  readOnly,
  dispatch,
}: {
  doc: CanvasDocument
  selection: Selection
  catalog: CanvasCatalog
  diagnostics: readonly CanvasDiagnostic[]
  readOnly: boolean
  dispatch: Dispatch
}) {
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
        <NodeFields node={node} catalog={catalog} diagnostics={diagnosticsFor(diagnostics, { nodeId: node.id })} set={(field, data) => { dispatch({ type: 'update-node', id: node.id, field, data }) }} />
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
