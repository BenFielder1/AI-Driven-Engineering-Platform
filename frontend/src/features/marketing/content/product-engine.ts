import { docs, type ProductPageContent } from './product'

/**
 * FR-543, §7.1 coverage (Engine rows): `/product/engine`. Sources: SPEC 1.0.0 §3.2 (FR-441, FR-446, FR-450, FR-451),
 * §3.3 (FR-452–FR-467, §4.103, §4.107), §3.8 (FR-512–FR-516), 0.7.0/0.8.0 (gates, approval modes, replay, prompt
 * comparison, feedback, schedules, signed webhooks) and docs/guides (build-a-pack, rules-and-formulas,
 * triggers-and-webhooks, pipelines-and-packs).
 */
export const enginePage: ProductPageContent = {
  path: '/product/engine',
  eyebrow: 'Tevrin Engine',
  title: 'Design agent workflows.',
  second: 'Run them with you at the gates.',
  lead: 'Tevrin Engine runs agents, tools and rules as pipelines you design on a canvas. Every run stops at your gates and keeps versioned artefacts.',
  sections: [
    {
      id: 'projects',
      eyebrow: 'Engine projects',
      title: 'Start blank, from an official pack, or from a file',
      body: [
        'An engine project holds one pack and its runs. It needs no repository and no idea up front.',
        'Start from a blank pack, pick one of the five official packs, or import a pack someone exported.',
      ],
      bullets: [
        'Blank, official pack or imported zip',
        'Owners, Contributors and Viewers, as in every project',
        'An overview with the pack’s readiness checklist, latest runs and waiting gates',
        'Settings for members, the LLM and notifications',
      ],
      docs: docs('Engine projects guide', 'guides/build-a-pack/'),
    },
    {
      id: 'builder',
      eyebrow: 'Workflow builder',
      title: 'Draw the pipeline on a canvas',
      body: [
        'Add agents with their prompts, artefact templates for what they produce, and communication flows for how they work together. Then drag them onto the canvas and connect them.',
        'Prefer text? Switch a pipeline to YAML mode. Export the whole pack as a zip and import it elsewhere.',
      ],
      bullets: [
        'Agents with a prompt, a model preference and the tools they may call',
        'Artefact templates in JSON (with a schema) or Markdown',
        'Conversation, debate, ensemble and map flows',
        'Live diagnostics on nodes and edges, autosave, undo and redo',
        'YAML mode, and zip import and export without secret values',
      ],
      docs: docs('Build a pack guide', 'guides/build-a-pack/'),
      preview: 'canvas',
    },
    {
      id: 'tools',
      eyebrow: 'HTTP tools',
      title: 'Let agents call your APIs, within limits',
      body: [
        'An HTTP tool is a request an agent may make: a method, a URL template, headers and an input schema. Secrets go in named pack secrets, stored encrypted and never shown again.',
        'Each tool has a tier. A destructive tool always waits for an approval before it runs.',
      ],
      bullets: [
        'Read, write and destructive tiers, with a minimum tier per method',
        'HTTPS to public addresses only, no redirects, with time and size caps',
        'Test a tool with sample arguments before an agent uses it',
        'Calls recorded on the run with secrets redacted',
      ],
      docs: docs('Tools in the Build a pack guide', 'guides/build-a-pack/'),
      preview: 'tools',
    },
    {
      id: 'rules',
      eyebrow: 'Rules',
      title: 'Check the work without writing code',
      body: [
        'Rules are pack components with no code. A check returns findings, a computation builds a JSON artefact from formulas, and a data source reads up to three HTTPS GET requests.',
        'Findings go back to the agent for its next attempt. Each rule carries examples that run on every validation.',
      ],
      bullets: [
        'Checks such as require, references, unique, quote in source and numbers grounded',
        'Formulas in a small, bounded language with a built-in function catalogue',
        'A rule tester that shows each finding and each formula’s value',
        'The official packs are built on the same rules',
      ],
      docs: docs('Rules and formulas guide', 'guides/rules-and-formulas/'),
      preview: 'rules',
    },
    {
      id: 'runs',
      eyebrow: 'Runs',
      title: 'Watch every run as it happens',
      body: [
        'Each run is drawn as its pipeline, with every stage’s status updating live. Read the artefacts each stage wrote, and follow the timeline.',
        'Replay a finished run one event at a time, compare prompt versions, and leave feedback on the output.',
      ],
      bullets: [
        'The run graph and a run switcher',
        'Versioned artefacts in JSON and Markdown views',
        'Replay with each agent’s input and output',
        'Prompt comparison across runs, feedback and outcome scores',
      ],
      docs: docs('Run and review in the Build a pack guide', 'guides/build-a-pack/'),
      preview: 'run',
    },
    {
      id: 'gates',
      eyebrow: 'Gates',
      title: 'The run waits for you where it matters',
      body: [
        'A gate stops the run until a person decides. Approve, and the run moves on. Reject, and the definition says where the work goes back.',
        'An approval mode sets how many gates apply: strict, advisory or autonomous. The gate inbox lists every decision waiting for you.',
      ],
      bullets: [
        'Strict, advisory and autonomous approval modes',
        'Approvals for destructive tools and external actions',
        'One gate inbox across engine projects, build projects and apps',
        'Every decision recorded with who made it and when',
      ],
      docs: docs('Pipelines and packs guide', 'guides/pipelines-and-packs/'),
      preview: 'gates',
    },
    {
      id: 'triggers',
      eyebrow: 'Triggers',
      title: 'Start runs on a schedule or from a webhook',
      body: [
        'Runs can start by hand, on a cron schedule, or when a signed webhook arrives with the run’s input.',
        'Webhook calls are HMAC-signed and checked, so only your systems can start a run.',
      ],
      bullets: ['Cron schedules per pipeline', 'Signed webhooks with secret rotation', 'Run control: one run at a time, or many'],
      docs: docs('Triggers and webhooks guide', 'guides/triggers-and-webhooks/'),
      preview: 'triggers',
    },
  ],
}
