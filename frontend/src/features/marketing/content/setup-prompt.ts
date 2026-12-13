import { docsUrl } from './site-nav'

/**
 * FR-563: the Copy setup prompt text, a plain-text brief for a coding agent: what the consumer API is, the docs URLs of
 * the integration guide, the OAuth reference and the consumer API reference, and the steps (register an app, request
 * access, get a token, start a run, decide a gate, read an artefact). Sources: docs/guides/integrate-a-workflow.md,
 * docs/reference/oauth.md and docs/reference/consumer-api.md (hosted addresses, routes, token lifetime). It holds no
 * secret, no repository link and no self-hosting copy.
 */
export const setupPromptDocs = {
  guide: docsUrl('guides/integrate-a-workflow/'),
  oauth: docsUrl('reference/oauth/'),
  consumerApi: docsUrl('reference/consumer-api/'),
} as const

export const setupPrompt = [
  'Help me connect my app to Tevrin, a service that runs AI workflows that stop at human approval gates.',
  '',
  'Tevrin’s consumer API lets an app start runs of a workflow, follow them, decide their gates and read their artefacts over HTTPS. Apps authenticate with OAuth 2.0 client credentials.',
  '',
  'Read these first:',
  `- Integration guide: ${setupPromptDocs.guide}`,
  `- OAuth reference: ${setupPromptDocs.oauth}`,
  `- Consumer API reference: ${setupPromptDocs.consumerApi}`,
  '',
  'Steps:',
  '1. Register an app. I create it in Tevrin under Apps and give you its client id. Read the client secret from an environment variable: never hard-code it, log it, or send it to a browser or mobile app.',
  '2. Request access. I request access to the workflow from its marketplace listing. Ask me for the workflow’s slug.',
  '3. Get a token. POST https://auth.tevrin.dev/connect/token with grant_type=client_credentials and scope=pack:<slug>, using HTTP Basic auth with the client id and secret. A token lasts 30 minutes; get a new one when a call answers 401.',
  '4. Start a run. Read the pipeline id and its inputs from GET https://api.tevrin.dev/v1/workflows/<slug>, then POST https://api.tevrin.dev/v1/workflows/<slug>/runs with the pipeline and the inputs, and an Idempotency-Key header so a retry never starts a second run.',
  '5. Decide a gate. While the run’s status is waiting_on_gate, list GET /v1/runs/<runId>/gates, then POST /v1/runs/<runId>/gates/<gateId>/approve or /reject.',
  '6. Read an artefact. List GET /v1/runs/<runId>/artifacts, then GET /v1/runs/<runId>/artifacts/<key>/versions/<version>.',
  '',
  'Errors are application/problem+json: branch on errorCode. On 429, wait for Retry-After seconds.',
].join('\n')

export const setupPromptCopy = {
  button: 'Copy setup prompt',
  copied: 'Copied',
  failed: 'Couldn’t copy. Follow the integration guide in the docs instead.',
} as const

/** The /product/developers section around the button. */
export const setupPromptSection = { title: 'Set it up with a coding agent' } as const
