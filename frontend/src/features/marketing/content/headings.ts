/**
 * FR-222: page h1s and section headings (eyebrow, title, lead) for the marketing pages, so the copy lives in content
 * modules rather than in the components. The h1s are pinned by marketing-routes.test.tsx and e2e/a11y.spec.ts. The
 * product pages' headings live with their content (product*.ts). FR-545: no self-hosting copy.
 */
export interface SectionHeading {
  eyebrow?: string
  title: string
  lead?: string
}

/** A page's `h1`: FR-555's two-tone heading, `second` the muted line (the accessible name is both). */
export interface PageTitle {
  title: string
  second?: string
}

export const pageTitles = {
  howItWorks: { title: 'How Tevrin works', second: 'Build and run a workflow, or take an idea to a release.' },
  integrations: { title: 'Works with the tools you already use' },
  security: { title: 'Security at Tevrin' },
  faq: { title: 'Frequently asked questions' },
  changelog: { title: 'Changelog' },
  /** FR-562: the heading is exactly "Free while in preview". */
  pricing: { title: 'Free while in preview' },
  demo: { title: 'Sample run', second: 'A job application, from the posting to your decision.' },
} as const satisfies Record<string, PageTitle>

export const howItWorksHeadings = {
  engine: {
    eyebrow: 'Tevrin Engine',
    title: 'From a blank canvas to your own app',
    lead: 'Six steps, from creating an engine project to calling the workflow from your own software.',
  },
  build: {
    eyebrow: 'Tevrin Build',
    title: 'From idea to release',
    lead: 'Tevrin Build runs the software development lifecycle: six phases, each with an agent, an artefact and a gate.',
  },
  phases: {
    eyebrow: 'The lifecycle',
    title: 'Phase by phase',
    lead: 'Every phase has an input, an agent, an artifact you can read and edit, and a gate before the next one.',
  },
  approvalModes: { eyebrow: 'Gates', title: 'Approval modes' },
  modesCaption: 'Which gates each approval mode adds',
  reviewCycles: { eyebrow: 'Review', title: 'Review cycles' },
  versions: { eyebrow: 'Release', title: 'Release versions and checkpoints' },
  rollback: { eyebrow: 'Undo', title: 'Rollback and invalidation' },
} as const satisfies Record<string, SectionHeading | string>

export const faqHeadings = {
  more: {
    title: 'Still have questions?',
    lead: 'The docs cover every feature in detail, with guides for Tevrin Engine and Tevrin Build.',
  },
} as const satisfies Record<string, SectionHeading>

export const changelogNote = 'Versions 0.1.0 to 0.5.0 shipped under the name AIDE.'

/** The marketing 404 (SPEC §7). */
export const notFoundCopy = {
  eyebrow: '404',
  title: 'Page not found',
  lead: 'The page you’re looking for doesn’t exist.',
  home: 'Go to the home page',
  docs: 'Read the docs',
} as const

/** Copy-button feedback (FR-216), announced in a polite live region. */
export const copyFeedback = {
  copied: 'Copied',
  failed: 'Couldn’t copy, select the text instead',
} as const
