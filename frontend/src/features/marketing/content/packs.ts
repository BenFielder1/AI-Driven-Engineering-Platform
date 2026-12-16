import { packDocsUrl, type OfficialPackId } from './site-nav'

/**
 * FR-543, §7.1 coverage (Packs → `/product/packs#<pack>`): the five official packs. Each states its job as an outcome,
 * names its agents as roles, and names where a person decides. Sources: the packs' definitions
 * (backend/src/Tevrin.Packs/Packs/*\/Definitions/*.pipeline.yaml: stage titles, agents and gates) and their docs guides.
 * The home page's pack cards (FR-542 §4) and proof strip (FR-560, "5 official packs") read this list.
 */
export interface OfficialPack {
  /** The pack's id in Tevrin. */
  pack: OfficialPackId
  /** The anchor on /product/packs (the docs guide's slug, FR-548). */
  anchor: string
  name: string
  /** The job, as an outcome. */
  outcome: string
  body: readonly string[]
  /** The agents, as roles. */
  roles: readonly string[]
  /** The main pipeline's stages, in order, with the stage where a person decides marked. */
  stages: readonly { title: string; gate?: boolean }[]
  /** Where a person decides. */
  decision: string
  docsHref: string
}

export const officialPacks: readonly OfficialPack[] = [
  {
    pack: 'careers',
    anchor: 'job-applications',
    name: 'Job applications',
    outcome: 'Turn a job ad into a tailored application',
    body: [
      'Paste a job ad and your master CV. Tevrin scores the fit, tailors the CV and writes a cover letter.',
      'Every claim traces back to your master CV and is checked before you see it. Tevrin sends nothing: you send it yourself.',
    ],
    roles: ['Job scout', 'Fit scorer', 'CV tailor', 'Cover letter writer', 'Fact checkers'],
    stages: [
      { title: 'Scout the posting' },
      { title: 'Assess the fit' },
      { title: 'Score the fit' },
      { title: 'Tailor the CV' },
      { title: 'Write the cover letter' },
      { title: 'Render the application' },
      { title: 'Review and send it yourself', gate: true },
      { title: 'Track the application' },
    ],
    decision: 'You review the application pack and send it yourself.',
    docsHref: packDocsUrl('careers'),
  },
  {
    pack: 'coach',
    anchor: 'impulse-coaching',
    name: 'Impulse coaching',
    outcome: 'Turn a training log into a reviewed training plan',
    body: [
      'Give it an athlete’s session log. An analyst reads the training, a planner drafts the next block, and Tevrin checks the plan against its load rules.',
      'Once you approve the plan, the coach writes a message to go with it.',
    ],
    roles: ['Performance analyst', 'Programme planner', 'Coach'],
    stages: [{ title: 'Analyse' }, { title: 'Plan' }, { title: 'Review', gate: true }, { title: 'Write' }],
    decision: 'You approve the plan before the coach writes to the athlete.',
    docsHref: packDocsUrl('coach'),
  },
  {
    pack: 'studio',
    anchor: 'content-studio',
    name: 'Content studio',
    outcome: 'Turn a topic and your sources into a fact-checked video script',
    body: [
      'Pick a topic and paste your sources. A researcher grounds the facts, a writer drafts the script and an editor tightens it.',
      'You get three title and thumbnail ideas to choose from. Tevrin publishes nothing.',
    ],
    roles: ['Topic scout', 'Researcher', 'Script writer', 'Fact checker', 'Editor', 'Packager'],
    stages: [
      { title: 'Pick the topic' },
      { title: 'Research the sources' },
      { title: 'Write the script' },
      { title: 'Edit' },
      { title: 'Title and thumbnail' },
      { title: 'Render the production pack' },
      { title: 'Review the production pack', gate: true },
    ],
    decision: 'You review the production pack, then record and publish the video yourself.',
    docsHref: packDocsUrl('studio'),
  },
  {
    pack: 'forecasting',
    anchor: 'forecasting-desk',
    name: 'Forecasting desk',
    outcome: 'Turn a prediction market into a scored forecast',
    body: [
      'Name a Polymarket market and the news to weigh. Three forecasters estimate the odds without seeing the price or each other, and the desk writes a brief.',
      'When the market resolves, Tevrin scores every forecaster, the desk and the market. It only reads public market data and never bets.',
    ],
    roles: ['News analyst', 'Forecasters', 'Desk writer'],
    stages: [
      { title: 'Read the market' },
      { title: 'Read the price' },
      { title: 'Brief the news' },
      { title: 'Forecast' },
      { title: 'Combine the forecasts' },
      { title: 'Write the brief' },
      { title: 'Check the resolution' },
    ],
    decision: 'Nothing is acted on, so there is no approval gate. A person decides only if a news brief fails its checks three times.',
    docsHref: packDocsUrl('forecasting'),
  },
  {
    pack: 'markets',
    anchor: 'market-research-desk',
    name: 'Market research desk',
    outcome: 'Turn a US stock’s price history into a graded paper decision',
    body: [
      'Bull and bear analysts argue the case from Alpaca price history. A portfolio manager proposes a paper decision within your risk limits, and a risk manager can veto it.',
      'Tevrin grades the decision over 20 trading days. Nothing is traded.',
    ],
    roles: ['Scanner', 'Bull analyst', 'Bear analyst', 'Portfolio manager', 'Risk manager'],
    stages: [
      { title: 'Read the prices' },
      { title: 'Scan the setup' },
      { title: 'Bull and bear cases' },
      { title: 'Rebuttals' },
      { title: 'Propose' },
      { title: 'Review the decision', gate: true },
      { title: 'Record the decision' },
      { title: 'Grade the decision' },
    ],
    decision: 'In strict mode, you review the paper decision before it is recorded.',
    docsHref: packDocsUrl('markets'),
  },
]
