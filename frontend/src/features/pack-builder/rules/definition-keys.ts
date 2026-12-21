import type { RuleType } from '../pack-api'

/**
 * FR-513, FR-619 (1.1.0, §4.130, D-1.1.0-34): the definition keys the editor suggests in a key (beside the catalogue's check
 * keys and parameters), for each rule type, with what each is. The rule catalogue lists check kinds and functions only, so
 * the input sources and the computation, data source and template keys are named here, as `RuleInputsJson` and
 * `RuleParser` read them. The editor is JSON text: these are the structured fields' names, with their help.
 */
export type DefinitionKey = readonly [name: string, detail: string]

/** An input's source (`inputs: { name: … }`), for every rule type. */
const inputKeys: DefinitionKey[] = [
  ['artifact', 'Input source: an artefact of the run, { artifact, version?, optional? }.'],
  ['optional', 'An artefact input that may be missing (null when it is).'],
  ['from_runs', 'Input source: an artefact from earlier runs, { pipeline, artifact, window, status or statuses, anchor?, with_outcomes? }.'],
  ['pipeline', 'from_runs: the pipeline whose runs are read.'],
  ['window', 'from_runs: how far back to read, such as 30d.'],
  ['statuses', 'from_runs: the run statuses to include, such as [completed, vetoed]. Each item then has runId, startedAt, completedAt and status.'],
  ['anchor', 'from_runs: where the window ends: now (the default) or run_start.'],
  ['with_outcomes', 'from_runs: include each run’s declared outcomes.'],
  ['validator_warnings', 'Input source: the validators’ warnings on an artefact.'],
  ['parse_error', 'Input source: why an artefact’s current version couldn’t be read as JSON, or null when it could.'],
]

const keysByType: Record<RuleType, DefinitionKey[]> = {
  check: [],
  compute: [
    ['let', 'Named formulas worked out in order, usable in later formulas.'],
    ['output', 'The artefact the computation writes: { format, value }.'],
    ['fetch', 'Input source: a data source rule’s result, { fetch: <key> } (at most 3 per computation).'],
    ['fail_when', 'Fails the stage when true: { when, message } (VALIDATION).'],
    ['wait_when', 'A follow-up stage waits while this is true.'],
    ['outcomes', 'The run outcomes the computation declares.'],
  ],
  fetch: [
    ['base', 'The fixed https:// host. A request may set its own base, so one data source reaches several hosts.'],
    ['requests', 'The calls, in order: [{ name, path, params?, headers?, not_found?, base?, fallback? }] (1 to 3).'],
    ['path', 'A request’s path, starting with /; {name} placeholders come from params.'],
    ['params', 'Formulas that fill the path’s and query’s placeholders.'],
    ['headers', 'Fixed text or secret("NAME") per header.'],
    ['not_found', 'The statuses that mean “not found” (FETCH_NOT_FOUND).'],
    ['fallback', 'Sent instead when the request answers one of its not_found statuses: { path, params?, headers?, not_found?, base? }.'],
    ['fail_when', 'Fails the stage after the requests: { when, message, error? } (error: unavailable or not_found), or a list of 1 to 5 of them checked in order, where the first that holds fails the stage.'],
    ['when', 'fail_when: the condition, over the inputs and the responses.'],
    ['error', 'fail_when: unavailable (the default) or not_found.'],
    ['shape', 'The output, built from the inputs and every response.'],
    ['format', 'indented (the default) or compact.'],
  ],
  render: [
    ['let', 'Named formulas worked out in order, usable in the template.'],
  ],
}

/** The keys to suggest in a `type` rule's definition. */
export const definitionKeysFor = (type: RuleType): DefinitionKey[] => [...inputKeys, ...keysByType[type]]
