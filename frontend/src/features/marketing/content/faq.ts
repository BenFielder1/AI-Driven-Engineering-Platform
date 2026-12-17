import { docsUrl, type NavLink } from './site-nav'

/**
 * FR-218, FR-212, FR-222, FR-545, FR-547: the FAQ. Every answer is true of 1.0.0 and comes from the specs
 * (docs/0.1.0–1.0.0/SPEC.md) and the docs site. FR-545: "Is it free?" says it is free while in
 * preview and links only to /pricing and the docs; there is no self-hosting question and no repository link. FR-547
 * adds the Engine and Build, apps, private workflows, repositories, providers and LLM-cost questions. The home page shows
 * the first five (FR-542 §9), so "Is it free?" stays among them. "Was it called AIDE?" is the one marketing answer that
 * names the old product (with the Changelog's "(as AIDE)").
 */
export interface FaqItem {
  id: string
  question: string
  /** Paragraphs. */
  answer: readonly string[]
  links?: readonly NavLink[]
}

const docsLink = (label: string, path = ''): NavLink => ({ label, href: docsUrl(path), external: true })

export const faqs: readonly FaqItem[] = [
  {
    id: 'what-is-tevrin',
    question: 'What is Tevrin?',
    answer: [
      'Tevrin runs AI agents as workflows you can watch, approve and ship. Agents do the work, and every run stops at your gates for a decision.',
      'Each step writes a versioned artefact, and every decision is recorded.',
    ],
    links: [{ label: 'How it works', href: '/how-it-works' }],
  },
  {
    id: 'engine-and-build',
    question: 'What’s the difference between Tevrin Engine and Tevrin Build?',
    answer: [
      'Tevrin Engine runs workflows: you design a pack of agents, tools and rules on a canvas, run it, share it on the marketplace and call it from your apps. It needs no repository.',
      'Tevrin Build runs the software development lifecycle on a repository, from idea to release, with a gate between each phase.',
    ],
    links: [
      { label: 'Tevrin Engine', href: '/product/engine' },
      { label: 'Tevrin Build', href: '/product/build' },
    ],
  },
  {
    id: 'free',
    question: 'Is it free?',
    answer: ['Yes. Tevrin is free to use while it’s in preview. There’s no billing.'],
    links: [{ label: 'Pricing', href: '/pricing' }, docsLink('Read the docs')],
  },
  {
    id: 'own-app',
    question: 'Can my own app run a workflow?',
    answer: [
      'Yes. Register a developer app to get OAuth client credentials, request access to a workflow, and start and read runs through the consumer API.',
      'Your app can decide gates itself, or leave them to you in Tevrin. Webhooks tell it when a run finishes or a gate waits.',
    ],
    links: [{ label: 'Developer apps', href: '/product/developers' }, docsLink('Integrate a workflow guide', 'guides/integrate-a-workflow/')],
  },
  {
    id: 'approval-gates',
    question: 'How do approval gates work?',
    answer: [
      'A gate stops a run until a person decides. Approve, and the run moves on. Reject, and the work goes back to where the workflow says, or the run ends.',
      'The approval mode sets which gates apply: strict, advisory or autonomous. Gate decisions are final and recorded, and the gate inbox lists every one waiting for you.',
    ],
    links: [{ label: 'Gates in Tevrin Engine', href: '/product/engine', hash: 'gates' }],
  },
  {
    id: 'private',
    question: 'Can I keep a workflow private?',
    answer: [
      'Yes. Your pack stays in your engine project until you publish it. When you do, choose a public listing or a private one.',
      'A private listing is visible only to the people you invite by verified email. Everyone else sees nothing at all.',
    ],
    links: [{ label: 'Marketplace', href: '/product/marketplace' }],
  },
  {
    id: 'repository',
    question: 'Do I need a repository?',
    answer: [
      'Not for Tevrin Engine. Engine projects hold a pack and its runs, with no repository.',
      'Tevrin Build works on a repository: connect GitHub, GitLab or Bitbucket, or import one you already have.',
    ],
    links: [{ label: 'Integrations', href: '/integrations' }],
  },
  {
    id: 'llm-providers',
    question: 'Which LLM providers work?',
    answer: [
      'Anthropic, OpenAI, Google Gemini, xAI Grok, Mistral and OpenRouter. Choose the provider and model per project or per app, and override the model per agent.',
      'Keys are your own connections or a system key an admin allows. Tevrin checks a key when you add it, stores it encrypted and never shows it again.',
    ],
    links: [docsLink('LLM providers guide', 'guides/llm-providers/')],
  },
  {
    id: 'app-llm-costs',
    question: 'Who pays for an app’s LLM calls?',
    answer: [
      'The app’s owner. An app’s runs use the LLM binding its owner sets, with one of their own connections, and the provider bills them.',
      'The workflow’s publisher never pays for an app’s runs, and their keys are never used for them.',
    ],
    links: [{ label: 'Pricing', href: '/pricing' }],
  },
  {
    id: 'undo',
    question: 'Can I undo what an agent did?',
    answer: [
      'Artefacts are versioned and never rewritten. Rejecting a gate sends the work back where the workflow says, and in Tevrin Build you can roll a project back to any earlier checkpoint of the version in development.',
      'Rollback and invalidation add history instead of deleting it.',
    ],
    links: [{ label: 'Rollback and invalidation', href: '/how-it-works', hash: 'rollback' }],
  },
  {
    id: 'data',
    question: 'Where does my data go?',
    answer: [
      'Prompts, including run inputs, artefacts and the repository excerpts agents read, go to the LLM provider you choose. A pack’s HTTP tools and data sources call only the fixed hosts in their definitions.',
      'Tevrin Build pushes to the Git host you connect, and deployments build on the platforms you connect.',
    ],
    links: [{ label: 'Security', href: '/security' }],
  },
  {
    id: 'api',
    question: 'Is there an API?',
    answer: [
      'Two. Your scripts can call the same REST API the web app uses, with a personal access token from Settings → API tokens.',
      'Developer apps call the consumer API with OAuth client credentials. Both are described by OpenAPI contracts.',
    ],
    links: [docsLink('API reference', 'reference/api-and-contract/'), docsLink('Consumer API reference', 'reference/consumer-api/')],
  },
  {
    id: 'aide',
    question: 'Was it called AIDE?',
    answer: [
      'Yes. Versions 0.1.0 to 0.5.0 shipped as AIDE (AI-Driven Engineering). Version 0.6.0 renamed it Tevrin.',
      'The rename kept every project, artefact and account. The changelog lists what changed in each version since.',
    ],
    links: [{ label: 'Changelog', href: '/changelog' }],
  },
]

/** FR-212, FR-542 §9: Home shows the first five, including "Is it free?". */
export const homeFaqs = faqs.slice(0, 5)

/** FR-218, FR-545 (Q16): "Still have questions?" goes to the docs only. */
export const faqHelpLinks: readonly NavLink[] = [docsLink('Read the docs')]
