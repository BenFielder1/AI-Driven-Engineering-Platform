import type { ReactNode } from 'react'

import { Button } from '../../../components/ui/button'
import { SelectField } from '../../../components/ui/select-field'
import { TextField } from '../../../components/ui/text-field'
import type { FlowKind } from '../pack-api'
import { flowLimits, type FlowSettings } from './flow-model'

interface FormProps {
  settings: FlowSettings
  onChange: (next: FlowSettings) => void
  agents: readonly { key: string; title: string }[]
  readOnly: boolean
}

function AgentSelect({ label, value, agents, readOnly, onChange, none }: { label: string; value: string; agents: FormProps['agents']; readOnly: boolean; onChange: (v: string) => void; none?: string }) {
  return (
    <SelectField label={label} value={value} disabled={readOnly} onChange={(e) => { onChange(e.target.value) }}>
      <option value="">{none ?? 'Choose an agent'}</option>
      {agents.map((a) => (
        <option key={a.key} value={a.key}>
          {a.title} ({a.key})
        </option>
      ))}
    </SelectField>
  )
}

function NumberField({ label, value, min, max, readOnly, onChange, hint }: { label: string; value: number; min: number; max: number; readOnly: boolean; onChange: (v: number) => void; hint?: string }) {
  return (
    <TextField
      label={label}
      hint={hint}
      type="number"
      inputMode="numeric"
      min={min}
      max={max}
      value={String(value)}
      readOnly={readOnly}
      onChange={(e) => {
        onChange(Number.parseInt(e.target.value, 10) || 0)
      }}
    />
  )
}

/** Checkboxes for picking several agents (in pack order). */
function AgentChecks({ legend, chosen, agents, readOnly, onChange }: { legend: string; chosen: readonly string[]; agents: FormProps['agents']; readOnly: boolean; onChange: (next: string[]) => void }) {
  return (
    <fieldset className="flex flex-col gap-1">
      <legend className="mb-1 text-sm font-medium">{legend}</legend>
      {agents.map((a) => (
        <label key={a.key} className="flex min-h-9 items-center gap-2 text-sm">
          <input
            type="checkbox"
            className="size-4 accent-primary"
            checked={chosen.includes(a.key)}
            disabled={readOnly}
            onChange={(e) => {
              onChange(e.target.checked ? [...chosen, a.key] : chosen.filter((k) => k !== a.key))
            }}
          />
          {a.title} ({a.key})
        </label>
      ))}
    </fieldset>
  )
}

function Rows({ children }: { children: ReactNode }) {
  return <ol className="flex flex-col gap-2">{children}</ol>
}

function Conversation({ settings: s, onChange, agents, readOnly }: FormProps) {
  const roles = s.participants.map((p) => p.role.trim()).filter((r) => r !== '')
  return (
    <>
      <Rows>
        {s.participants.map((p, i) => (
          <li key={i} className="grid gap-2 rounded-lg border border-border p-3 md:grid-cols-[1fr_1fr_auto] md:items-end">
            <AgentSelect label={`Participant ${String(i + 1)}`} value={p.agent} agents={agents} readOnly={readOnly} onChange={(agent) => { onChange({ ...s, participants: s.participants.map((x, j) => (j === i ? { ...x, agent } : x)) }) }} />
            <TextField label={`Role of participant ${String(i + 1)}`} value={p.role} readOnly={readOnly} onChange={(e) => { onChange({ ...s, participants: s.participants.map((x, j) => (j === i ? { ...x, role: e.target.value } : x)) }) }} />
            {!readOnly && s.participants.length > flowLimits.participants[0] && (
              <Button variant="secondary" aria-label={`Remove participant ${String(i + 1)}`} onClick={() => { onChange({ ...s, participants: s.participants.filter((_, j) => j !== i) }) }}>
                Remove
              </Button>
            )}
          </li>
        ))}
      </Rows>
      {!readOnly && s.participants.length < flowLimits.participants[1] && (
        <div>
          <Button variant="secondary" onClick={() => { onChange({ ...s, participants: [...s.participants, { agent: '', role: '' }] }) }}>
            Add a participant
          </Button>
        </div>
      )}
      <div className="grid gap-4 md:grid-cols-3">
        <SelectField label="Opens the conversation" value={s.opener} disabled={readOnly} onChange={(e) => { onChange({ ...s, opener: e.target.value }) }}>
          <option value="">Choose a role</option>
          {roles.map((r) => (
            <option key={r} value={r}>
              {r}
            </option>
          ))}
        </SelectField>
        <NumberField label="Turn limit" value={s.maxTurns} min={1} max={flowLimits.maxTurns} readOnly={readOnly} onChange={(maxTurns) => { onChange({ ...s, maxTurns }) }} hint={`1–${String(flowLimits.maxTurns)}`} />
        <TextField label="Stop phrase (optional)" value={s.stopPhrase} readOnly={readOnly} maxLength={200} onChange={(e) => { onChange({ ...s, stopPhrase: e.target.value }) }} />
      </div>
    </>
  )
}

function Debate({ settings: s, onChange, agents, readOnly }: FormProps) {
  return (
    <>
      <Rows>
        {s.branches.map((b, i) => (
          <li key={i} className="flex flex-col gap-2 rounded-lg border border-border p-3">
            <TextField label={`Name of side ${String(i + 1)}`} value={b.name} readOnly={readOnly} onChange={(e) => { onChange({ ...s, branches: s.branches.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)) }) }} />
            <AgentChecks legend={`Agents of side ${String(i + 1)}, in order`} chosen={b.agents} agents={agents} readOnly={readOnly} onChange={(next) => { onChange({ ...s, branches: s.branches.map((x, j) => (j === i ? { ...x, agents: next } : x)) }) }} />
            {!readOnly && s.branches.length > flowLimits.branches[0] && (
              <div>
                <Button variant="secondary" onClick={() => { onChange({ ...s, branches: s.branches.filter((_, j) => j !== i) }) }}>
                  Remove side {i + 1}
                </Button>
              </div>
            )}
          </li>
        ))}
      </Rows>
      {!readOnly && s.branches.length < flowLimits.branches[1] && (
        <div>
          <Button variant="secondary" onClick={() => { onChange({ ...s, branches: [...s.branches, { name: '', agents: [] }] }) }}>
            Add a side
          </Button>
        </div>
      )}
    </>
  )
}

function Ensemble({ settings: s, onChange, agents, readOnly }: FormProps) {
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <AgentChecks legend={`Agents that answer (${String(flowLimits.ensemble[0])}–${String(flowLimits.ensemble[1])})`} chosen={s.agents} agents={agents} readOnly={readOnly} onChange={(next) => { onChange({ ...s, agents: next }) }} />
      <AgentSelect label="Aggregating agent" value={s.aggregator} agents={agents} readOnly={readOnly} onChange={(aggregator) => { onChange({ ...s, aggregator }) }} />
    </div>
  )
}

function MapForm({ settings: s, onChange, agents, readOnly }: FormProps) {
  return (
    <div className="grid gap-4 md:grid-cols-2">
      <AgentSelect label="Agent for each item" value={s.agent} agents={agents} readOnly={readOnly} onChange={(agent) => { onChange({ ...s, agent }) }} />
      <TextField label="List to go over (optional)" hint="The array's path in the stage's first input, e.g. items. Blank: the input is the list." value={s.over} readOnly={readOnly} onChange={(e) => { onChange({ ...s, over: e.target.value }) }} />
      <AgentSelect label="Reducing agent (optional)" value={s.reducer} agents={agents} readOnly={readOnly} none="None" onChange={(reducer) => { onChange({ ...s, reducer }) }} />
      <div className="grid grid-cols-2 gap-4">
        <NumberField label="Most items" value={s.maxItems} min={1} max={flowLimits.maxItems} readOnly={readOnly} onChange={(maxItems) => { onChange({ ...s, maxItems }) }} hint={`1–${String(flowLimits.maxItems)}`} />
        <NumberField label="At a time" value={s.maxParallel} min={1} max={flowLimits.maxParallel} readOnly={readOnly} onChange={(maxParallel) => { onChange({ ...s, maxParallel }) }} hint={`1–${String(flowLimits.maxParallel)}`} />
      </div>
    </div>
  )
}

function Variants({ settings: s, onChange, agents, readOnly }: FormProps) {
  return (
    <div className="grid gap-4 md:grid-cols-3">
      <AgentSelect label="Agent that drafts" value={s.agent} agents={agents} readOnly={readOnly} onChange={(agent) => { onChange({ ...s, agent }) }} />
      <NumberField label="Drafts" value={s.count} min={flowLimits.variants[0]} max={flowLimits.variants[1]} readOnly={readOnly} onChange={(count) => { onChange({ ...s, count }) }} hint={`${String(flowLimits.variants[0])}–${String(flowLimits.variants[1])}`} />
      <AgentSelect label="Who picks" value={s.selectAgent} agents={agents} readOnly={readOnly} none="A person, at a gate" onChange={(selectAgent) => { onChange({ ...s, selectAgent }) }} />
    </div>
  )
}

const forms: Record<FlowKind, (props: FormProps) => ReactNode> = {
  conversation: Conversation,
  debate: Debate,
  ensemble: Ensemble,
  map: MapForm,
  variants: Variants,
}

/** FR-458: the settings of one flow kind. */
export function FlowSettingsForm({ kind, ...props }: FormProps & { kind: FlowKind }) {
  const Form = forms[kind]
  return <Form {...props} />
}
