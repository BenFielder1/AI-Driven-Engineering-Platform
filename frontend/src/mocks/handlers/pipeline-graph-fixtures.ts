import type { Schemas } from '../../api/client'

type Graph = Schemas['DefinitionGraphDto']
type GraphNode = Schemas['DefinitionGraphNodeDto']
type GraphEdge = Schemas['DefinitionGraphEdgeDto']

const node = (n: Partial<GraphNode> & Pick<GraphNode, 'id' | 'kind' | 'title'>): GraphNode => ({
  stageId: n.kind === 'end' ? null : n.id,
  groupId: null,
  branch: null,
  status: null,
  endStatus: null,
  isStart: false,
  isFollowUp: false,
  agent: null,
  handler: null,
  gate: null,
  ...n,
})

const edge = (source: string, target: string, kind: GraphEdge['kind'], extra: Partial<GraphEdge> = {}): GraphEdge => ({
  id: `${source}->${target}:${kind}`,
  source,
  target,
  kind,
  label: null,
  maxIterations: null,
  maxIterationsSetting: null,
  ...extra,
})

const forecasters = ['forecaster-base-rate', 'forecaster-news', 'forecaster-skeptic'] as const
const forecasterTitles: Record<(typeof forecasters)[number], string> = {
  'forecaster-base-rate': 'Forecaster base rate',
  'forecaster-news': 'Forecaster news',
  'forecaster-skeptic': 'Forecaster skeptic',
}

/**
 * FR-449: `DefinitionGraph.From` of the forecasting desk's `forecast` pipeline (backend
 * Tevrin.Packs/Packs/forecasting/Definitions/forecast.pipeline.yaml), as GET /graph returns it: a vetoing snapshot, a fan-out
 * of three forecasters into `combine`, an `on_invalid: then: fail` edge to the failed end, and the daily `resolve`
 * follow-up after the completed end. The layout and graph tests use it.
 */
export const forecastGraph: Graph = {
  nodes: [
    node({ id: 'snapshot', kind: 'handler', title: 'Read the market', status: 'snapshotting', isStart: true, handler: 'forecasting.market-snapshot' }),
    node({ id: 'price', kind: 'handler', title: 'Read the price', status: 'pricing', handler: 'forecasting.market-price' }),
    node({ id: 'news', kind: 'agent', title: 'Brief the news', status: 'researching', agent: 'news-analyst' }),
    node({ id: 'forecast', kind: 'fan_out', title: 'Forecast', status: 'forecasting', agent: 'forecaster' }),
    ...forecasters.map((f) =>
      node({ id: `forecast/${f}`, kind: 'agent', title: forecasterTitles[f], stageId: 'forecast', groupId: 'forecast', branch: f, status: 'forecasting', agent: f }),
    ),
    node({ id: 'combine', kind: 'handler', title: 'Combine the forecasts', status: 'combining', handler: 'forecasting.combine' }),
    node({ id: 'brief', kind: 'agent', title: 'Write the brief', status: 'writing', agent: 'desk-writer' }),
    node({ id: 'resolve', kind: 'handler', title: 'Check the resolution', status: 'resolving', isFollowUp: true, handler: 'forecasting.resolve' }),
    node({ id: 'forecasted', kind: 'end', title: 'Forecasted', status: 'forecasted', endStatus: 'completed' }),
    node({ id: 'failed', kind: 'end', title: 'Failed', status: 'failed', endStatus: 'failed' }),
  ],
  edges: [
    edge('snapshot', 'price', 'success'),
    edge('snapshot', 'forecasted', 'veto', { label: 'vetoed' }),
    edge('price', 'news', 'success'),
    edge('news', 'forecast', 'success'),
    ...forecasters.map((f) => edge('forecast', `forecast/${f}`, 'success')),
    edge('forecast', 'failed', 'invalid', { label: 'fail' }),
    ...forecasters.map((f) => edge(`forecast/${f}`, 'combine', 'success')),
    edge('combine', 'brief', 'success'),
    edge('brief', 'forecasted', 'success'),
    edge('forecasted', 'resolve', 'follow_up', { label: 'every 1d for 400d' }),
  ],
  groups: [
    {
      id: 'forecast',
      kind: 'fan_out',
      branches: forecasters.map((f) => ({ id: f, label: forecasterTitles[f], nodeIds: [`forecast/${f}`] })),
      selection: null,
    },
  ],
}
