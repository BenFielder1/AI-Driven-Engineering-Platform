import { docsUrl, type NavLink } from './site-nav'

/**
 * FR-544: the Tevrin Engine walk-through (`/how-it-works#engine`): create an engine project, build the pack on the canvas,
 * add rules, run it and decide gates, publish it, and call it from an app. Sources: SPEC 1.0.0 §3.2–§3.6 and §3.8, and
 * the docs guides each step links to.
 */
export interface EngineStep {
  id: string
  title: string
  body: string
  link: NavLink
}

const guide = (label: string, path: string): NavLink => ({ label, href: docsUrl(path), external: true })

export const engineSteps: readonly EngineStep[] = [
  {
    id: 'engine-create',
    title: 'Create an engine project',
    body: 'Start blank, from one of the five official packs, or from a pack someone exported. No repository needed.',
    link: guide('Engine projects', 'guides/build-a-pack/'),
  },
  {
    id: 'engine-build',
    title: 'Build the pack on the canvas',
    body: 'Write your agents’ prompts, define the artefacts they produce and the HTTP tools they may call, then connect them on the canvas.',
    link: guide('Build a pack', 'guides/build-a-pack/'),
  },
  {
    id: 'engine-rules',
    title: 'Add rules',
    body: 'Add checks that send findings back to an agent, computations that build JSON from formulas, and read-only data sources.',
    link: guide('Rules and formulas', 'guides/rules-and-formulas/'),
  },
  {
    id: 'engine-run',
    title: 'Run it and decide the gates',
    body: 'Start a run, watch each stage live, and approve or reject at the gates. Replay any run afterwards.',
    link: guide('Run and review', 'guides/build-a-pack/'),
  },
  {
    id: 'engine-publish',
    title: 'Publish it',
    body: 'Publish a version to the marketplace, for everyone or privately for the people you invite.',
    link: guide('Publish and share', 'guides/publish-and-share/'),
  },
  {
    id: 'engine-call',
    title: 'Call it from your app',
    body: 'Register a developer app, request access, get a token, and start runs through the consumer API.',
    link: guide('Integrate a workflow', 'guides/integrate-a-workflow/'),
  },
]

/**
 * FR-214, FR-212, FR-222, FR-544 (`#build`): the Tevrin Build walk-through from idea to release. Sources: 0.1.0 SPEC §4.1–§4.5 (phases, gates by approval
 * mode, artifacts, invalidation, review decision), 0.2.0 §3.2 (release versions and checkpoints), 0.4.0 (specialists),
 * 0.5.0 §3.4 (Analysis), docs/guides. Approval modes are the domain's `ApprovalMode` (strict, advisory, autonomous).
 */
export interface PhaseDetail {
  id: string
  name: string
  optional?: boolean
  input: string
  agent: string
  artifact: string
  /** What has to happen before the next phase. */
  gate: string
}

export const phaseDetails: readonly PhaseDetail[] = [
  {
    id: 'analysis',
    name: 'Analysis',
    optional: true,
    input: 'An existing repository, when you choose to infer its stack.',
    agent: 'Stack Analyst',
    artifact: 'Stack profile: the layers, hosts and structure it found, with blanks for you to fill.',
    gate: 'An Owner edits and approves the profile, which pins the stack.',
  },
  {
    id: 'refinement',
    name: 'Refinement',
    input: 'Your idea, plus any imported tracker items and, for an existing repo, a codebase summary.',
    agent: 'Idea Refinement',
    artifact: 'Project request',
    gate: 'You approve the project request.',
  },
  {
    id: 'specification',
    name: 'Specification',
    input: 'The approved project request.',
    agent: 'Spec Generator, with the stack’s specialist knowledge',
    artifact: 'Technical specification',
    gate: 'Spec approval gate (strict and advisory modes).',
  },
  {
    id: 'planning',
    name: 'Planning',
    input: 'The locked specification.',
    agent: 'Plan Generator',
    artifact: 'Implementation plan: ordered steps, the files each touches and their dependencies.',
    gate: 'Plan approval gate (strict mode).',
  },
  {
    id: 'execution',
    name: 'Execution',
    input: 'The locked plan and a working copy of the repository.',
    agent: 'Code Generator, as the specialist for each step’s layer',
    artifact: 'Code, one step at a time, committed to the version’s branch and pull request.',
    gate: 'Every step passes the Execution Guardian: one step at a time, within the plan and file limits, no secrets.',
  },
  {
    id: 'review',
    name: 'Review',
    input: 'The code, your Git host’s checks and, when deployments are set up, the preview.',
    agent: 'Code Review',
    artifact: 'Review report with a compliance score and drift, and an optimisation plan when another cycle is needed.',
    gate: 'Pre-release gate when the score clears the threshold, in every mode.',
  },
  {
    id: 'release',
    name: 'Release',
    input: 'The approved pre-release gate.',
    agent: 'None: Tevrin does the release itself',
    artifact: 'Merged pull request, a version tag, a release on your Git host and, when set up, the production deployment.',
    gate: 'Released. Start the next version when you’re ready.',
  },
]

/** The label on the gate between two phases on Home's numbered steps (FR-212). Index i sits after phase i. */
export const phaseGates: readonly string[] = [
  'Approve the project request',
  'Spec approval',
  'Plan approval',
  'Guardian checks on every step',
  'Pre-release approval',
]

export interface ApprovalMode {
  id: 'strict' | 'advisory' | 'autonomous'
  name: string
  summary: string
  /** Gates this mode adds before Planning and Execution. */
  spec: boolean
  plan: boolean
}

export const approvalModes: readonly ApprovalMode[] = [
  { id: 'strict', name: 'Strict', summary: 'A person approves both the specification and the plan before work moves on.', spec: true, plan: true },
  { id: 'advisory', name: 'Advisory', summary: 'The default. The specification needs a gate; an approved plan goes straight to execution.', spec: true, plan: false },
  { id: 'autonomous', name: 'Autonomous', summary: 'Approved artifacts move on without extra gates.', spec: false, plan: false },
]

export const approvalModesNote =
  'In every mode, the release waits for the pre-release gate and problems raise an escalation gate. Gate decisions are final and recorded.'

/** Review cycles (0.1.0 §4.5), in order. */
export const reviewRules: readonly string[] = [
  'A score below 0.75, or severe drift from the spec, escalates to a person.',
  'A score at or above the project’s threshold (0.90 by default) makes the version release-eligible.',
  'Otherwise the review writes an optimisation plan, and execution runs another cycle.',
  'Reaching the cycle limit (3 by default), or a cycle that doesn’t improve the score, escalates.',
  'An escalation gate is decided with continue, roll back or accept.',
]

export const versionsCopy: readonly string[] = [
  'Each release has a semver version, such as 1.2.0. Inside it, the project moves through numbered checkpoints: every forward phase change creates one.',
  'After a release, start the next version with a new request and go round the lifecycle again on the existing code. A released version is closed.',
]

export const rollbackCopy: readonly string[] = [
  'Roll back to any earlier checkpoint of the version in development. The project returns to that phase, and later artifacts are marked invalidated, never deleted.',
  'Approving a new version of an earlier artifact invalidates what was built from it. Approve a new spec, and the plan and its steps become invalid and the project falls back to Planning.',
  'Deployments can be rolled back per platform where the platform supports it.',
]
