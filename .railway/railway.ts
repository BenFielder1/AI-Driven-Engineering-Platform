/**
 * Tevrin on Railway (SPEC FR-107, FR-108, FR-109; STACK.md "Deploy"). One file for the whole project and both
 * environments (`preview`, `production`): `railway config plan` / `railway config apply` evaluate it against the
 * environment the CLI is linked to (or the one the project token is scoped to). Field names follow the `railway`
 * package's IaC types (`railway/iac`, 3.23.1) and https://docs.railway.com/infrastructure-as-code/reference.
 *
 * - No secret values here. Secrets and optional settings are set per environment in Railway (deploy/railway/variables.md)
 *   and listed in the project's `variables.ignore` (`operatorSetApiVariables` below). IaC owns every variable it isn't
 *   told to ignore, so without this list a variable set in Railway would be planned for deletion (and CI's
 *   `railway config plan --detailed-exit-code` would fail). `variables.ignore` rather than `preserve()`: an ignored name
 *   may be set or unset, and plan warns (harmlessly) while it is unset. What apply does with `preserve()` for a variable
 *   that doesn't exist was never established: the early applies on preview failed on the volume size, not the variables. `variables` on `project()` needs CLI 5.71 or newer
 *   (typed from the `railway` package 3.23).
 * - `${{service.VAR}}` inside a plain string is Railway's own reference syntax, resolved by Railway at deploy time.
 *   Ordinary (non-template) string literals are used for those values so TypeScript doesn't interpolate them.
 * - Not expressible here (one-time dashboard/CLI steps in deploy/railway/README.md): the `web` domains (custom
 *   www.tevrin.dev in production, tevrin.benfielder.com in preview (was aide.benfielder.com, D-1.0.0-55), D-V6-27), the
 *   `auth` domains (auth.tevrin.dev, auth.tevrin.benfielder.com, D-1.0.0-43) and `App__PublicBaseUrl`, Postgres and
 *   volume backup schedules, and the GitHub repo connection (none: deploys come from GitHub Actions with `railway up`,
 *   SPEC D-V3-7).
 * - The `auth` service (FR-478) is declared only when TEVRIN_AUTH_ENABLED=true in the environment that evaluates this
 *   file. deploy-environment.yml sets it from the GitHub environment variable AUTH_ENABLED, so until Ben turns auth on
 *   for an environment (certificates set, plan chosen: SPEC Q2, Q8), CI's drift check doesn't expect a service that
 *   doesn't exist yet. Ben creates it with `TEVRIN_AUTH_ENABLED=true railway config apply` (deploy/railway/README.md).
 *   Since 1.0.0 PR 8 the web app signs in only through auth (FR-540), so deploy-environment.yml refuses to deploy an
 *   environment whose AUTH_ENABLED isn't `true`: evaluate this file with TEVRIN_AUTH_ENABLED=true (a plan without it
 *   would remove auth; never apply that).
 * - FR-531, FR-535, FR-540: the web sign-in client `tevrin-web`. Its secret is one Railway shared variable per
 *   environment, TEVRIN_WEB_CLIENT_SECRET (64 random hex characters, set once by Ben: deploy/railway/variables.md), which
 *   `api` and `auth` both reference as Auth__WebClient__ClientSecret, so the two always agree. auth's redirect URIs are
 *   built from api's App__PublicBaseUrl (the web domain), so they match the redirect URI api sends. api's Auth__Issuer is
 *   operator-set like auth's (same value); its Auth__MetadataAddress stays unset on Railway, so discovery, keys and the
 *   code exchange use the issuer's public https URL (D-1.0.0-63: auth accepts plain http only on loopback).
 * - The `consumer-api` service (FR-501) is gated the same way by TEVRIN_CONSUMER_ENABLED=true, set by
 *   deploy-environment.yml from the GitHub environment variable CONSUMER_ENABLED, so merging it is safe before Ben
 *   creates the service (`TEVRIN_CONSUMER_ENABLED=true railway config apply`, README "Turn on the consumer API"). Its
 *   domains (api.tevrin.dev, api.tevrin.benfielder.com, §9.5) are added by hand, like auth's.
 */
import { database, defineRailway, project, service, volume } from 'railway/iac'

// FR-478: the auth service exists in an environment only once Ben turns it on there (see the header). `process` isn't
// typed here (tsconfig `types: []`), so it is read through globalThis.
const env = (globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env ?? {}
const authEnabled = env.TEVRIN_AUTH_ENABLED === 'true'
// FR-501: likewise the consumer API, once Ben turns it on in an environment.
const consumerEnabled = env.TEVRIN_CONSUMER_ENABLED === 'true'

// FR-107 / FR-112: variables set per environment in Railway, never in git (deploy/railway/variables.md). IaC ignores
// these names, so setting or removing one in either environment needs no change here and never shows up as drift.
// §4.24: the first index after the catalog entries shipped in appsettings.json (Anthropic 7 entries, OpenAI 2).
const catalogExtensionVariables = (
  [
    ['Anthropic', 7],
    ['OpenAI', 2],
  ] as const
).flatMap(([provider, index]) =>
  ['Id', 'Name', 'MaxOutputTokens', 'ContextTokens', 'Recommended'].map((field) => `Llm__Providers__${provider}__Catalog__${String(index)}__${field}`),
)

const operatorSetApiVariables = [
  // Required: the environment's public URL (D-V6-27): https://www.tevrin.dev in production, https://tevrin.benfielder.com in
  // preview (was https://aide.benfielder.com until the D-1.0.0-55 move). Set per environment because the custom domains differ and IaC is one definition for both. It replaces the
  // reference https://${{web.RAILWAY_PUBLIC_DOMAIN}}, which depended on a generated domain (production has none).
  'App__PublicBaseUrl',
  // Required secret: one-click approval links (FR-48), 64 random characters, different per environment.
  'Approvals__SigningKey',
  // Optional: system LLM keys (FR-79). No Ollama base URL: Ollama is disabled on Railway (FR-157, env below).
  'Llm__AllowSystemKeys',
  'Llm__Providers__Anthropic__ApiKey',
  'Llm__Providers__OpenAI__ApiKey',
  // Optional: output-token ceiling (FR-160) and streaming timeouts (FR-161).
  'Llm__MaxOutputTokensCeiling',
  'Llm__StreamIdleTimeout',
  'Llm__RequestTimeout',
  // Optional: model catalog extensions (§4.24), the entry after the ones shipped in appsettings.json. Listed by exact name:
  // whether `variables.ignore` takes wildcards isn't established, and a wrong guess would plan deleting a set variable.
  // A further entry (or another index) is added here by exact name first.
  ...catalogExtensionVariables,
  // Retired (1.1.0 FR-606): the Stack Analyst's per-agent model (FR-180). The API has ignored them since 1.1.0 (every
  // agent follows the project's model), and they are safe to delete in the dashboard. They stay ignored here so a value
  // still set in Railway doesn't fail the drift check; remove them from this list in a later release once deleted.
  'Llm__Providers__Anthropic__Models__StackAnalyst',
  'Llm__Providers__OpenAI__Models__StackAnalyst',
  // Optional: GitHub App override (all five or none) and 0.1.0 OAuth sign-in.
  'GitHub__App__AppId',
  'GitHub__App__ClientId',
  'GitHub__App__ClientSecret',
  'GitHub__App__PrivateKey',
  'GitHub__App__Slug',
  'GitHub__OAuth__ClientId',
  'GitHub__OAuth__ClientSecret',
  // Optional: one config-defined GitLab instance (FR-130; overrides a DB-registered instance with the same host) and
  // the GitLab request timeout. More instances (`GitLab__Instances__1__*`, ...) are added here by exact name.
  // GitLab__AllowPrivateNetworks is a literal on `api` below, not operator-set.
  'GitLab__Instances__0__Name',
  'GitLab__Instances__0__BaseUrl',
  'GitLab__Instances__0__ClientId',
  'GitLab__Instances__0__ClientSecret',
  'GitLab__Instances__0__AllowInsecureHttp',
  'GitLab__RequestTimeout',
  // Optional: Bitbucket Cloud OAuth consumer override (M28).
  'Bitbucket__OAuth__ClientId',
  'Bitbucket__OAuth__ClientSecret',
  // Optional: how often the database expiry sweep runs (FR-155).
  'Notifications__DatabaseExpirySweepInterval',
  // Optional: how often Jira/Linear connection expiry is checked (FR-165) and one tracker search/fetch (0.5.0 §9).
  // Trackers__Provider is deliberately NOT listed: Railway never uses Fake trackers, so a stray value is planned for
  // deletion (and fails CI's drift check) instead of being kept.
  'Notifications__ConnectionExpirySweepInterval',
  'Trackers__SearchTimeout',
  // Optional: email channel (FR-47).
  'Smtp__Host',
  'Smtp__Port',
  'Smtp__Username',
  'Smtp__Password',
  'Smtp__From',
  'Smtp__EnableSsl',
  'Smtp__Timeout',
  // Secret (FR-419, FR-429): Alpaca market data keys for the market research desk, set by Ben per environment (a paper
  // account's API keys). Without them the app starts and market research runs fail at `snapshot` with
  // MARKET_DATA_UNAVAILABLE. Optional: the feed (iex, the default, or sip; SPEC Q5).
  'MarketData__Alpaca__KeyId',
  'MarketData__Alpaca__SecretKey',
  'MarketData__Alpaca__Feed',
  // Optional (FR-408): Polymarket's public market data API for the forecasting desk; unset = the default Gamma URL.
  'MarketData__Polymarket__BaseUrl',
  // §9.5: the auth host's public base URL on `api`, shown by the UI in snippets (https://auth.tevrin.dev,
  // https://auth.tevrin.benfielder.com). Per environment, like App__PublicBaseUrl. Unset = the default
  // http://localhost:8081, which passes start-up validation (only the snippets are wrong until it is set).
  'App__AuthBaseUrl',
  // §9.5: the consumer API's public base URL on `api`, also shown in snippets (https://api.tevrin.dev,
  // https://api.tevrin.benfielder.com). Unset = the default http://localhost:8082, which passes start-up validation.
  'App__ConsumerBaseUrl',
  // FR-540: the web client's secret, a shared variable (not a service variable) that api and auth reference below. Listed
  // in case `variables.managed` covers shared variables too, so it is never planned for deletion.
  'TEVRIN_WEB_CLIENT_SECRET',
]

// FR-468, FR-469, §9.5: set per environment on `auth`, never in git (deploy/railway/variables.md,
// docs/operations/auth-certificates.md). Auth__Issuer and Auth__ConsumerAudience are the public URLs (they differ per
// environment); the certificates are secrets. Index 1 is the rotation slot: during a rotation both certificates are
// listed. `variables.ignore` is one list for the project, so these names sit next to the api ones. FR-489: `consumer-api`
// is set with the same two URL names (the same values as on auth), so they are listed once, here. FR-535: `api` is set
// with Auth__Issuer too (the same value), and auth may be given App__PublicBaseUrl (listed above for api; optional on
// auth, which falls back to the redirect URI's origin, D-1.0.0-85).
const operatorSetAuthVariables = [
  'Auth__Issuer',
  'Auth__ConsumerAudience',
  ...[0, 1].flatMap((index) =>
    ['Signing', 'Encryption'].flatMap((kind) =>
      ['Pfx', 'Password'].map((field) => `Auth__${kind}Certificates__${String(index)}__${field}`),
    ),
  ),
]

// FR-489, FR-495, §9.5: optional, set per environment on `consumer-api` only (Auth__Issuer and Auth__ConsumerAudience,
// which it also needs, are in the auth list above). Leave both unset on Railway: the discovery document then comes from
// the issuer's public https URL, and the rate limit is §4.113's 120. Auth__AllowHttpMetadata and Auth__AllowLoopbackHttp
// are deliberately NOT listed (Docker Desktop only), so a stray value is planned for deletion instead of being kept.
const operatorSetConsumerVariables = [
  'Auth__MetadataAddress',
  'Consumer__Limits__RequestsPerMinute',
  // FR-495, §4.113: the app quotas (defaults 10 active runs, 1,000 starts a UTC day, 10,000 workspaces per pack).
  'Consumer__Limits__ActiveRunsPerApp',
  'Consumer__Limits__RunStartsPerAppPerDay',
  'Consumer__Limits__WorkspacesPerAppPerPack',
]

export default defineRailway(() => {
  // Railway Postgres 18 (SPEC §3.5, D-V3-13). Railway always provisions a database from its template default
  // (postgres-ssl:18) and applies a different `image` only afterwards as an update. Postgres can't open a newer major's
  // data directory, so pinning 17 left the server unable to start (preview, 2026-10-24). The pin matches what Railway
  // creates, so a change to the template default can't silently change the major version. Local Kubernetes, compose,
  // CI and Testcontainers stay on 17.
  const db = database('postgres', 'postgres', {
    image: 'ghcr.io/railwayapp-templates/postgres-ssl:18',
    output: 'DATABASE_URL',
    defaultMountPath: '/var/lib/postgresql/data',
  })

  // Data Protection keys (/data/keys: they decrypt credentials stored in the DB) and Git working copies
  // (/data/workspaces). Each environment gets its own volume. 5000 MB is the Hobby plan's volume size (0.5 GB on Free/Trial
  // reported as "Max size of 500 MB on current plan", so Railway counts 1 GB as 1000 MB). Volumes grow live with no data
  // loss; shrinking isn't supported, so never lower this. Raised from 500 MB for the Hobby plan (0.9.0 release, 2026-12-02).
  // Region pinned to where Railway placed it (us-east, `iad`): leaving it unset plans a destructive volume change.
  const apiData = volume('api-data', { sizeMB: 5000, region: 'iad' })

  // No watchPatterns on either service: deploys are explicit `railway up` uploads from deploy.yml, and with watch paths
  // Railway skips the build when a commit only touches other paths (it skipped api's build, 2026-10-24). Note: omitting
  // the field doesn't clear existing patterns on apply; they were cleared once by applying `watchPatterns: []`.
  const api = service('api', {
    // Railway records a repo-less service with a root directory as source type "github" (no repo is connected:
    // deploys come from `railway up` in deploy.yml). Declared as Railway stores it, so plan shows no drift.
    source: { type: 'github', rootDirectory: 'backend' },
    build: { builder: 'DOCKERFILE', dockerfilePath: 'Dockerfile' },
    // FR-109: migrations before the new container starts; a failure stops the deploy and the old one keeps serving.
    // Railway runs Dockerfile commands in exec form (no variable expansion), so a shell expands the variable.
    preDeploy: `/bin/sh -c 'exec /app/efbundle --connection "$ConnectionStrings__Tevrin"'`,
    healthcheck: '/api/health/ready',
    replicas: 1,
    // preDeployTimeoutSeconds: a hung migration fails the deploy after 10 minutes instead of blocking it.
    // Restart policy is Railway's default (ON_FAILURE, 10 retries). Railway stores defaults as null, so declaring them
    // here would show as permanent drift.
    deploy: { preDeployTimeoutSeconds: 600 },
    // No `domains` and no generated domain: the API is reachable only on the private network (SPEC §8).
    volumeMounts: { '/data': apiData },
    env: {
      ASPNETCORE_ENVIRONMENT: 'Production',
      // Kestrel binds http://*:8080, i.e. IPv6Any in dual mode, so api.railway.internal works over IPv4 and IPv6.
      ASPNETCORE_HTTP_PORTS: '8080',
      // Railway healthchecks target $PORT; Kestrel itself ignores PORT.
      PORT: '8080',
      // FR-105: browser -> Railway edge -> web -> api. Two trusted X-Forwarded-For hops.
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true',
      ForwardedHeaders__ForwardLimit: '2',
      DataProtection__KeysPath: '/data/keys',
      // Kept as 'aide' (D-0.8.0-16): the Data Protection key ring is bound to it; changing it loses stored secrets.
      DataProtection__ApplicationName: 'aide',
      Auth__Cookie__SecurePolicy: 'Always',
      Seed__Enabled: 'false',
      Telemetry__ConsoleExporter: 'false',
      // D-V3-9, FR-325: one Npgsql connection string for the app and the migration bundle, over the private network.
      ConnectionStrings__Tevrin:
        'Host=${{postgres.PGHOST}};Port=${{postgres.PGPORT}};Database=${{postgres.PGDATABASE}};' +
        'Username=${{postgres.PGUSER}};Password=${{postgres.PGPASSWORD}}',
      // FR-157: only Anthropic and OpenAI on Railway. Ollama has no reachable default here (host.docker.internal
      // doesn't resolve) and Fake must never serve real users. Startup validation requires the default provider
      // (appsettings) to be enabled.
      Llm__Providers__Ollama__Enabled: 'false',
      Llm__Providers__Fake__Enabled: 'false',
      // SPEC §8: on Railway, private addresses (10/8, *.railway.internal, ...) are Tevrin's own services, so GitLab hosts
      // there are refused (SSRF). The backend default (true) suits Docker Desktop and the dev loop.
      GitLab__AllowPrivateNetworks: 'false',
      // FR-535, FR-540: api signs browsers in as the confidential client tevrin-web of auth; the secret is the shared
      // variable auth references too (header). Without it, or without the operator-set Auth__Issuer, api refuses to start.
      Auth__WebClient__ClientSecret: '${{shared.TEVRIN_WEB_CLIENT_SECRET}}',
    },
  })

  const web = service('web', {
    source: { type: 'github', rootDirectory: 'frontend' },
    build: { builder: 'DOCKERFILE', dockerfilePath: 'Dockerfile' },
    healthcheck: '/healthz',
    replicas: 1,
    // Public domains are set per environment in Railway, not here (D-V6-27): custom domain www.tevrin.dev in production and
    // tevrin.benfielder.com in preview (D-1.0.0-55; aide.benfielder.com until the move) (target port 8080), plus preview's generated *.up.railway.app domain. IaC is one
    // definition for both environments, so a per-environment custom domain can't be declared in it.
    env: {
      BACKEND_URL: 'http://${{api.RAILWAY_PRIVATE_DOMAIN}}:8080',
      PORT: '8080',
      NODE_ENV: 'production',
      // Railway's edge always sets X-Forwarded-Proto/Host; keep them for the API (FR-98, FR-105).
      TRUST_EDGE_FORWARDED: 'true',
    },
  })

  // FR-478: the auth host. The api image (same root directory and Dockerfile), started as Tevrin.Auth by
  // TEVRIN_HOST=auth (backend/entrypoint.sh). Public and stateless: no volume, no pre-deploy command (api's pre-deploy
  // runs the migrations for every host, D-1.0.0-17), readiness on /health/ready. Its public domain (custom
  // auth.tevrin.dev / auth.tevrin.benfielder.com, target port 8080) is added by hand, like web's (README, step 8).
  const auth = service('auth', {
    source: { type: 'github', rootDirectory: 'backend' },
    build: { builder: 'DOCKERFILE', dockerfilePath: 'Dockerfile' },
    healthcheck: '/health/ready',
    replicas: 1,
    env: {
      TEVRIN_HOST: 'auth',
      ASPNETCORE_ENVIRONMENT: 'Production',
      ASPNETCORE_HTTP_PORTS: '8080',
      PORT: '8080',
      // Browser or client -> Railway edge -> auth: one trusted X-Forwarded-* hop. The edge terminates TLS, so the host
      // sees https through X-Forwarded-Proto (OpenIddict requires HTTPS; the issuer itself is fixed, FR-468).
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true',
      ForwardedHeaders__ForwardLimit: '1',
      Telemetry__ConsoleExporter: 'false',
      // D-1.0.0-17: the same database as api, over the private network.
      ConnectionStrings__Tevrin:
        'Host=${{postgres.PGHOST}};Port=${{postgres.PGPORT}};Database=${{postgres.PGDATABASE}};' +
        'Username=${{postgres.PGUSER}};Password=${{postgres.PGPASSWORD}}',
      // FR-531, FR-540: the tevrin-web client, synced at start-up; outside Development auth refuses to start without its
      // secret and a redirect URI. The URIs are the web app's (api's App__PublicBaseUrl, no trailing slash), so they match
      // exactly what api sends ({App:PublicBaseUrl}/api/auth/oidc/callback, FR-535).
      Auth__WebClient__ClientSecret: '${{shared.TEVRIN_WEB_CLIENT_SECRET}}',
      Auth__WebClient__RedirectUris__0: '${{api.App__PublicBaseUrl}}/api/auth/oidc/callback',
      Auth__WebClient__PostLogoutRedirectUris__0: '${{api.App__PublicBaseUrl}}/',
    },
  })

  // FR-501: the consumer API. The api image again, started as Tevrin.ConsumerApi by TEVRIN_HOST=consumer. Public and
  // stateless: no volume (no Data Protection, FR-502), no job worker (runs execute on api), no pre-deploy command (api's
  // migrates the shared database), readiness on /health/ready. It validates the auth host's tokens with Auth__Issuer and
  // Auth__ConsumerAudience (operator-set). Its public domain (custom api.tevrin.dev / api.tevrin.benfielder.com, target
  // port 8080) is added by hand (README, "Turn on the consumer API"). The service is `consumer-api`, never `api`: api
  // stays private (FR-111).
  const consumerApi = service('consumer-api', {
    source: { type: 'github', rootDirectory: 'backend' },
    build: { builder: 'DOCKERFILE', dockerfilePath: 'Dockerfile' },
    healthcheck: '/health/ready',
    replicas: 1,
    env: {
      TEVRIN_HOST: 'consumer',
      ASPNETCORE_ENVIRONMENT: 'Production',
      ASPNETCORE_HTTP_PORTS: '8080',
      PORT: '8080',
      // App -> Railway edge -> consumer-api: one trusted X-Forwarded-* hop (the per-client limits key on the client id,
      // the request logs on the edge's client IP; absolute Location headers use https).
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true',
      ForwardedHeaders__ForwardLimit: '1',
      Telemetry__ConsoleExporter: 'false',
      // FR-157, FR-497: the same providers as api. App runs bound to a provider turned off here are refused
      // (PROVIDER_NOT_CONFIGURED), so these mirror api's literals above.
      Llm__Providers__Ollama__Enabled: 'false',
      Llm__Providers__Fake__Enabled: 'false',
      // D-1.0.0-17: the same database as api, over the private network.
      ConnectionStrings__Tevrin:
        'Host=${{postgres.PGHOST}};Port=${{postgres.PGPORT}};Database=${{postgres.PGDATABASE}};' +
        'Username=${{postgres.PGUSER}};Password=${{postgres.PGPASSWORD}}',
    },
  })

  return project('tevrin', {
    resources: [db, apiData, api, ...(authEnabled ? [auth] : []), web, ...(consumerEnabled ? [consumerApi] : [])],
    variables: { managed: true, ignore: [...operatorSetApiVariables, ...operatorSetAuthVariables, ...operatorSetConsumerVariables] },
  })
})
