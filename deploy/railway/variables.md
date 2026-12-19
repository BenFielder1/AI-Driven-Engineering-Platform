# Railway variables (FR-112)

Every variable per Railway service, for both environments (`preview` and `production`). Sources:

- **Literal:** fixed value in [`.railway/railway.ts`](../../.railway/railway.ts), applied by `railway config apply`.
- **Reference:** Railway reference syntax `${{service.VAR}}`, also in `railway.ts`. Railway resolves it at deploy time.
- **Secret:** set by an operator per environment in Railway (dashboard **Variables**, or
  `… | railway variable set <NAME> --stdin --service api --environment <env> --skip-deploys`, so the value never
  appears in argv). Never in git, in `railway.ts` or in CI logs. Each environment gets its **own** values. Ignored by
  IaC (`variables.ignore`) in `railway.ts`.
- **Operator-set:** a non-secret optional value, set in Railway per environment only when used. Ignored by IaC
  (`variables.ignore`) in `railway.ts`, so it differs per environment with no code change.
- **Railway:** injected by Railway. Don't set it.

Configuration keys use `__` for `:` (`Auth__Cookie__SecurePolicy` = `Auth:Cookie:SecurePolicy`). Defaults and the meaning
of every API key are in the [README configuration reference](../../README.md#configuration-reference).

## `api` (ASP.NET Core, private only)

| Variable | Source | Value | Required | Notes |
| --- | --- | --- | --- | --- |
| `ASPNETCORE_ENVIRONMENT` | literal | `Production` | yes | Both environments (FR-108). Production config: no seed, no Fake providers |
| `ASPNETCORE_HTTP_PORTS` | literal | `8080` | yes | Kestrel binds `http://*:8080`, which is IPv6Any in dual mode. So `api.railway.internal` works whether it resolves to IPv4, IPv6 or both. No `ASPNETCORE_URLS` needed |
| `PORT` | literal | `8080` | yes | Railway healthchecks target `$PORT`. Kestrel ignores it |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | literal | `true` | yes | FR-105 |
| `ForwardedHeaders__ForwardLimit` | literal | `2` | yes | Browser → Railway edge → web → api. The rate limits see the client IP the edge appended |
| `DataProtection__KeysPath` | literal | `/data/keys` | yes | On the `api-data` volume. **Back it up** (see README) |
| `DataProtection__ApplicationName` | literal | `aide` | yes | Never change it: the key ring is bound to it. Kept as `aide` through the 0.8.0 rename (D-0.8.0-16) |
| `Auth__Cookie__SecurePolicy` | literal | `Always` | yes | §8 security |
| `Tools__Http__AllowPrivateNetworks` | literal | unset (`false`) | no | 1.0.0 FR-456: keep unset. `true` lets user-pack HTTP tools call private addresses; only `appsettings.Development.json` sets it |
| `Tools__Http__DeniedHosts__0` … | literal | unset | no | 1.0.0 FR-456: extra hosts user-pack HTTP tools may not call, one per index |
| `Packs__Official__<packId>__Secrets__<NAME>` | **secret** (ignored in IaC) | unset | no | 1.0.0 FR-517: an official pack's data source secret. Keep unset: the desks fall back to the `MarketData__Polymarket__BaseUrl` and `MarketData__Alpaca__*` variables below, so no deployed variable changes. Never logged, recorded or returned |
| `Auth__RateLimits__RuleTestPerMinute` | literal | unset (`60`) | no | 1.0.0 FR-514: pack rule tests per user per minute; keep unset unless the Rules page's tester needs a different rate |
| `Auth__RateLimits__MarketplaceSearchPerMinute` | literal | unset (`120`) | no | 1.0.0 FR-485: marketplace searches per user per minute (`GET /api/marketplace`); keep unset |
| `Auth__RateLimits__VerifyEmailPerMinute` | literal | unset (`3`) | no | 1.0.0 FR-483: verification emails asked for per user per minute (`POST /api/auth/verify-email`); keep unset |
| `Auth__RateLimits__VerifyEmailConfirmPerMinute` | literal | unset (`10`) | no | 1.0.0 FR-483: verification link confirmations per client IP per minute (anonymous `POST /api/auth/verify-email/confirm`); keep unset |
| `Auth__RateLimits__PackInvitePerMinute` | literal | unset (`30`) | no | 1.0.0 FR-482: invite-list additions per user per minute (`POST …/pack/invites`, which may email new addresses); keep unset |
| `Auth__EmailVerification__MaxPerDay` | literal | unset (`5`) | no | 1.0.0 FR-483: verification emails per account in any 24 hours (1–100); past it `POST /api/auth/verify-email` is 429 `RATE_LIMITED`; keep unset |
| `Seed__Enabled` | literal | `false` | yes | FR-108. No seed admin on Railway: register the first Admin yourself |
| `Telemetry__ConsoleExporter` | literal | `false` | yes | JSON logs only |
| `ConnectionStrings__Tevrin` | reference | `Host=${{postgres.PGHOST}};Port=${{postgres.PGPORT}};Database=${{postgres.PGDATABASE}};Username=${{postgres.PGUSER}};Password=${{postgres.PGPASSWORD}}` | yes | D-V3-9. Private network. Used by the app and by the pre-deploy migration bundle. Since 0.9.0 the app no longer reads the pre-0.8.0 name and refuses to start if only that name is set (FR-368); `railway config plan` shows a leftover one for removal |
| `App__PublicBaseUrl` | operator-set (ignored in IaC) | `https://www.tevrin.dev` (production), `https://tevrin.benfielder.com` (preview; `https://aide.benfielder.com` until the D-1.0.0-55 move, README step 9) | yes | D-V6-27. The environment's custom domain, with no trailing slash. Links in emails and notifications, OAuth callbacks and the GitHub App manifest use it. Validated at start-up, so set it before the first deploy. Since 1.0.0 PR 8 also the web sign-in's redirect URI, `{App__PublicBaseUrl}/api/auth/oidc/callback` (FR-535), which `auth`'s `Auth__WebClient__RedirectUris__0` references |
| `Auth__Issuer` | operator-set (ignored in IaC) | `https://auth.tevrin.dev/` (production), `https://auth.tevrin.benfielder.com/` (preview) | yes | 1.0.0 FR-535. `api` signs browsers in as the OIDC client `tevrin-web` of this issuer: exactly auth's `Auth__Issuer`, **trailing slash included**. Required in Production (api exits naming it). The same name as on `auth`, so it is listed once in `variables.ignore` (README step 8a) |
| `Auth__WebClient__ClientSecret` | reference | `${{shared.TEVRIN_WEB_CLIENT_SECRET}}` | yes | 1.0.0 FR-535, FR-540. The `tevrin-web` client secret, the same shared variable `auth` references. Required in Production (api exits naming it). Never set it on the service itself |
| `Auth__MetadataAddress` | operator-set (ignored in IaC) | **unset** | no | 1.0.0 FR-535, D-1.0.0-63. Unset = discovery, keys and the code exchange over the issuer's public https URL: keep it unset on Railway (auth refuses plain http from the private network). Set only on Docker Desktop (`http://auth:8081/…` with `Auth__AllowHttpMetadata`) |
| `Auth__WebClient__ClientId` | literal | unset (`tevrin-web`) | no | 1.0.0 FR-535. Keep unset: it must match auth's |
| `App__AuthBaseUrl` | operator-set (ignored in IaC) | `https://auth.tevrin.dev` (production), `https://auth.tevrin.benfielder.com` (preview) | with auth | 1.0.0 §9.5. The auth host's public URL, no trailing slash; the UI shows it in snippets (token and registration endpoints). Validated at start-up as an absolute http(s) URL; unset = `http://localhost:8081`, which passes, so `api` starts before it is set (only the snippets are wrong). Set it when `auth` is turned on (README step 8) |
| `App__ConsumerBaseUrl` | operator-set (ignored in IaC) | `https://api.tevrin.dev` (production), `https://api.tevrin.benfielder.com` (preview) | with auth | 1.0.0 §9.5. The consumer API's public URL (the `consumer-api` service, FR-501), no trailing slash; shown in snippets. Same validation and default rule (`http://localhost:8082`). Set it at the latest when `consumer-api` is turned on (README step 10) |
| `Llm__Providers__Ollama__Enabled` | literal | `false` | yes | FR-157. Ollama has no reachable endpoint on Railway (the default `host.docker.internal:11434` doesn't resolve, and Tevrin doesn't host an Ollama service), so it is turned off and hidden from every provider list |
| `Llm__Providers__Fake__Enabled` | literal | `false` | yes | FR-157. The Fake LLM never serves real users. Projects still bound to Fake from before 0.4.0 fail their next run with `LLM_PROVIDER_UNAVAILABLE` |
| `GitLab__AllowPrivateNetworks` | literal | `false` | yes | SPEC §8 SSRF guard. On Railway private addresses (10/8, 172.16/12, 192.168/16, fc00::/7, `*.railway.internal`) are Tevrin's own services, so GitLab hosts resolving there are refused. Backend default `true` (Docker Desktop, dev loop) |
| `Approvals__SigningKey` | **secret** | 64 random characters | yes | One-click approval links (FR-48). Different per environment. Ignored in IaC (`railway.ts`). Under 32 characters means no approval links |
| `Llm__AllowSystemKeys` | operator-set (ignored in IaC) | `true` | no | Only if system LLM keys should be used (FR-79). Default `false` |
| `Llm__Providers__Anthropic__ApiKey` | **secret** (ignored in IaC) | | no | System key, used only with `Llm__AllowSystemKeys=true` |
| `Llm__Providers__OpenAI__ApiKey` | **secret** (ignored in IaC) | | no | Same as above |
| `Llm__MaxOutputTokensCeiling` | operator-set (ignored in IaC) | integer ≥ 1 | no | FR-160. Caps every call's resolved max output tokens (`min(catalog/discovered, ceiling)`). Unset = no ceiling |
| `Llm__StreamIdleTimeout` | operator-set (ignored in IaC) | `00:02:00` | no | FR-161. Fails a streaming call that receives no data for this long. Default `00:02:00` |
| `Llm__RequestTimeout` | operator-set (ignored in IaC) | `00:30:00` | no | FR-161. Whole-call ceiling for one LLM call. Default `00:30:00` (was shorter before 0.4.0) |
| `Llm__Providers__<P>__Catalog__<n>__Id`, `__Name`, `__MaxOutputTokens`, `__ContextTokens`, `__Recommended` | operator-set (ignored in IaC for the next index only: Anthropic `7`, OpenAI `2`) | | no | §4.24. Extends the model catalog shipped in `appsettings.json` for `Anthropic` or `OpenAI`. `<n>` continues after the shipped entries (a lower index overrides that shipped entry). `railway.ts` lists exact names, because whether `variables.ignore` takes wildcards isn't established: any other index must be added to `catalogExtensionVariables` there before it is set, or the next plan deletes it |
| `Llm__Providers__Anthropic__Models__StackAnalyst`, `Llm__Providers__OpenAI__Models__StackAnalyst` | retired (still ignored in IaC) | **unset** | no | Retired in 1.1.0 (FR-606): every agent uses the project's default model unless a user picks another for that agent in project settings, and the API ignores any `Llm__Providers__<P>__Models__<Agent>` value. Deleting them (dashboard **Variables** on `api`) is optional cleanup, not a pre-deploy step: `railway.ts` keeps them in `variables.ignore`, so a leftover value doesn't affect the drift check. They leave the ignore list in a later release |
| `Llm__Providers__Ollama__BaseUrl` | — | **unset** | — | Ollama is disabled on Railway (FR-157), so it is no longer in `variables.ignore`. If an environment still has it, the next plan deletes it (not a secret; harmless) |
| `GitHub__App__AppId`, `GitHub__App__ClientId`, `GitHub__App__Slug` | operator-set (ignored in IaC) | | no | Only to override the App registered in Admin → Integrations. Set all five `GitHub__App__*` values or none |
| `GitHub__App__ClientSecret`, `GitHub__App__PrivateKey` | **secret** (ignored in IaC) | | no | Same as above. PEM with `\n` escapes |
| `GitHub__OAuth__ClientId` | operator-set (ignored in IaC) | | no | 0.1.0 GitHub sign-in, used only while no GitHub App exists |
| `GitHub__OAuth__ClientSecret` | **secret** (ignored in IaC) | | no | Same as above |
| `GitLab__Instances__0__Name` | operator-set (ignored in IaC) | e.g. `gitlab.com` | no | FR-130. Optional config-defined GitLab instance. Overrides a DB-registered instance (Admin → Integrations → Git hosts) with the same host. Validated at start-up: a bad instance stops `api` from starting. Set Name, ClientId and ClientSecret together. More instances (`__1__*`, ...) must be added to `operatorSetApiVariables` by exact name first |
| `GitLab__Instances__0__BaseUrl` | operator-set (ignored in IaC) | empty or `https://gitlab.example.com` | no | Empty or unset = `https://gitlab.com`. A host resolving to a private address is refused on Railway (`GitLab__AllowPrivateNetworks=false`), as are loopback, link-local and metadata addresses everywhere |
| `GitLab__Instances__0__ClientId` | operator-set (ignored in IaC) | | no | GitLab OAuth application id. Register the application with the redirect URI `https://<web-domain>/api/auth/gitlab/callback` for **this** environment (see README step 7) |
| `GitLab__Instances__0__ClientSecret` | **secret** (ignored in IaC) | | no | GitLab OAuth application secret. Set with `--stdin` |
| `GitLab__Instances__0__AllowInsecureHttp` | operator-set (ignored in IaC) | `false` | no | Default `false`. Only for a self-managed instance on plain `http`. Leave unset on Railway |
| `GitLab__RequestTimeout` | operator-set (ignored in IaC) | `00:00:20` | no | One GitLab API request. Default `00:00:20` |
| `Bitbucket__OAuth__ClientId` | operator-set (ignored in IaC) | | no | M28. Optional Bitbucket Cloud OAuth consumer, overriding the one registered in Admin → Integrations. Callback `https://<web-domain>/api/auth/bitbucket/callback` |
| `Bitbucket__OAuth__ClientSecret` | **secret** (ignored in IaC) | | no | Same as above. Set with `--stdin` |
| `Notifications__DatabaseExpirySweepInterval` | operator-set (ignored in IaC) | `01:00:00` | no | FR-155. How often the database expiry sweep runs. The default suits Railway: leave it unset |
| `Notifications__ConnectionExpirySweepInterval` | operator-set (ignored in IaC) | `01:00:00` | no | FR-165. How often Jira and Linear connections are checked for a user-entered expiry within 14 days (no provider calls). Positive. The default suits Railway: leave it unset |
| `Trackers__SearchTimeout` | operator-set (ignored in IaC) | `00:00:15` | no | 0.5.0 §9. One issue-tracker search or fetch (Jira, Linear, GitHub, GitLab); over it the call fails with `UPSTREAM_ERROR`. Greater than zero and at most `00:02:00`, or `api` doesn't start. Default `00:00:15` |
| `Smtp__Host`, `Smtp__Username`, `Smtp__From`, `Smtp__Port`, `Smtp__EnableSsl`, `Smtp__Timeout` | operator-set (ignored in IaC) | | no | Email channel (FR-47). Leave a key out rather than blank: a blank number fails binding |
| `Smtp__Password` | **secret** (ignored in IaC) | | no | |
| `MarketData__Alpaca__KeyId` | **secret** (ignored in IaC) | Alpaca paper account API key id | no | FR-419, FR-429. The market research desk's daily bars and asset lookup ([Market data](../../docs/operations/market-data.md)). Use a paper account's API keys. Set by Ben per environment with `--stdin`. Without both keys `api` still starts, and market research runs fail at `snapshot` with `MARKET_DATA_UNAVAILABLE`. Never logged, prompted or stored |
| `MarketData__Alpaca__SecretKey` | **secret** (ignored in IaC) | Alpaca paper account API secret key | no | Same as above. Set with `--stdin` |
| `MarketData__Alpaca__Feed` | operator-set (ignored in IaC) | `iex` or `sip` | no | SPEC Q5. Default `iex` (the free feed). `sip` needs a paid data plan. Any other value stops `api` at start-up |
| `MarketData__Polymarket__BaseUrl` | operator-set (ignored in IaC) | `https://gamma-api.polymarket.com` | no | FR-408. The forecasting desk's public, read-only market data API; needs no key. Unset = the default. Leave it unset |
| `Deployments__AllowFake`, `Deployments__Provider=Fake`, `Databases__Provider=Fake`, `Git__Local__ImportRoot` | — | **unset** | — | Never on Railway (FR-108) |
| `Trackers__Provider` | — | **unset** | — | 0.5.0 §9. Unset = real issue trackers. Never `Fake` on Railway (it would also need `Deployments__AllowFake`). Not in `variables.ignore`, so a value set in Railway shows as a planned deletion. Any value other than `Real` or `Fake` stops `api` at start-up |
| `Llm__Providers__Anthropic__Enabled`, `Llm__Providers__OpenAI__Enabled` | — | **unset** | — | Default `true`. Never disable both: startup fails unless at least one provider is enabled and `Llm:DefaultProvider` (default `anthropic`) is enabled (FR-157) |
| `RAILWAY_RUN_UID` | — | **unset** | — | The image starts as root and its entrypoint drops to `$APP_UID` (FR-106, D-V3-10) |
| `RAILWAY_PRIVATE_DOMAIN`, `RAILWAY_ENVIRONMENT`, … | Railway | | | Injected |

**Using an optional variable:** `railway config plan` / `apply` treat a variable that exists in Railway but not in
`railway.ts` as a deletion (and CI's drift check fails). Every optional variable above is already listed in
`operatorSetApiVariables` in `railway.ts` (the project's `variables.ignore`), so an environment starts using one by
setting it in Railway. Nothing else changes. For a name **not** in this table, add it to `operatorSetApiVariables`
first (or declare a literal, if it's the same non-secret value in both environments). `railway config plan` must then
show no changes and no destroys. While a listed name is unset, the plan prints
`variables.ignore pattern "<name>" matches no variable`: expected and harmless.

## Shared variables (per environment)

| Variable | Source | Value | Required | Notes |
| --- | --- | --- | --- | --- |
| `TEVRIN_WEB_CLIENT_SECRET` | **secret** (Railway shared variable, set by Ben; listed in `variables.ignore`) | `openssl rand -hex 32`, different per environment | yes (1.0.0 PR 8) | FR-531, FR-540. The `tevrin-web` client secret, referenced by `api` and `auth` as `Auth__WebClient__ClientSecret`, so they always agree. Project → Settings → Shared Variables. Rotating it only fails sign-ins in progress (redeploy both services). README step 8a |

## `auth` (Tevrin.Auth, public; 1.0.0 FR-478)

Exists only once turned on per environment (`AUTH_ENABLED`, README "Turn on the auth service"); required since 1.0.0 PR 8
(FR-540: the web app signs in only through it, and deploys are refused without it). The same image as `api`;
no volume, no pre-deploy command (api's pre-deploy migrates the shared database, D-1.0.0-17), healthcheck `/health/ready`.
Public domain: `auth.tevrin.dev` (production), `auth.tevrin.benfielder.com` (preview), target port 8080.

| Variable | Source | Value | Required | Notes |
| --- | --- | --- | --- | --- |
| `TEVRIN_HOST` | literal | `auth` | yes | FR-478. `backend/entrypoint.sh` starts `Tevrin.Auth` from `/app/hosts/auth`. Unset means `api`; any other value stops the container |
| `ASPNETCORE_ENVIRONMENT` | literal | `Production` | yes | Production never uses ephemeral keys: auth stops at start-up without its certificates (FR-469) |
| `ASPNETCORE_HTTP_PORTS`, `PORT` | literal | `8080` | yes | As on `api` |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | literal | `true` | yes | The Railway edge terminates TLS; the host sees `https` through `X-Forwarded-Proto` |
| `ForwardedHeaders__ForwardLimit` | literal | `1` | yes | Client → Railway edge → auth: one hop (rate limits per IP, FR-477) |
| `Telemetry__ConsoleExporter` | literal | `false` | yes | JSON logs only |
| `ConnectionStrings__Tevrin` | reference | same as `api` | yes | D-1.0.0-17: one database for every host |
| `Auth__Issuer` | operator-set (ignored in IaC) | `https://auth.tevrin.dev/` (production), `https://auth.tevrin.benfielder.com/` (preview) | yes | FR-468. Fixed, never inferred from the request; **trailing slash included**. The deploy's smoke test requires the discovery `issuer` to equal exactly this value |
| `Auth__ConsumerAudience` | operator-set (ignored in IaC) | `https://api.tevrin.dev/` (production), `https://api.tevrin.benfielder.com/` (preview) | yes | FR-469. The `aud` of every access token: the consumer API (1.0.0 PR 6) |
| `Auth__SigningCertificates__0__Pfx` | **secret** (ignored in IaC) | base64 of an RSA PFX | yes | FR-469. Signs access tokens. Made by Ben per environment ([Auth certificates](../../docs/operations/auth-certificates.md)). Set with `--stdin` |
| `Auth__SigningCertificates__0__Password` | **secret** (ignored in IaC) | the PFX password | yes | Same as above |
| `Auth__EncryptionCertificates__0__Pfx`, `__Password` | **secret** (ignored in IaC) | base64 PFX, password | yes | FR-469. OpenIddict's encryption credential (access tokens themselves are signed, not encrypted) |
| `Auth__SigningCertificates__1__*`, `Auth__EncryptionCertificates__1__*` | **secret** (ignored in IaC) | | during a rotation | The rotation slot: both certificates are listed while tokens signed by the old one can still be presented. Index 2 and up must be added to `operatorSetAuthVariables` in `railway.ts` first |
| `Auth__WebClient__ClientSecret` | reference | `${{shared.TEVRIN_WEB_CLIENT_SECRET}}` | yes | 1.0.0 FR-531. The `tevrin-web` client's secret, the same shared variable `api` references. Outside Development auth refuses to start without it |
| `Auth__WebClient__RedirectUris__0` | reference | `${{api.App__PublicBaseUrl}}/api/auth/oidc/callback` | yes | 1.0.0 FR-531, FR-540. Exactly the redirect URI `api` sends (`https://www.tevrin.dev/api/auth/oidc/callback`, `https://tevrin.benfielder.com/…`); exact match, https. Outside Development auth refuses to start without one |
| `Auth__WebClient__PostLogoutRedirectUris__0` | reference | `${{api.App__PublicBaseUrl}}/` | yes | 1.0.0 FR-531, FR-536. Where `/connect/endsession` may send the browser after sign-out: the web app's home |
| `App__PublicBaseUrl` | operator-set (ignored in IaC) | **unset**, or the same as on `api` | no | 1.0.0 FR-532. The web app the sign-in pages link to and their CSP `form-action` names (FR-540). Unset = the origin of `Auth__WebClient__RedirectUris__0` (D-1.0.0-85), the same value |
| `Auth__RateLimits__SignInPerIpPerMinute`, `__AccountRegisterPerIpPerMinute`, `__WebTokenPerIpPerMinute` | literal | unset (`5`, `5`, `600`) | no | 1.0.0 FR-533, FR-531. Keep unset |
| `Auth__AllowLoopbackHttp` | — | **unset** (`false`) | — | Local Docker Desktop only (loopback http issuer). Never on Railway: the issuer is https |
| `RAILWAY_RUN_UID` | — | **unset** | — | The entrypoint drops to `$APP_UID` (FR-106) |

## `consumer-api` (Tevrin.ConsumerApi, public; 1.0.0 FR-501)

Exists only once turned on per environment (`CONSUMER_ENABLED`, README "Turn on the consumer API", step 10). The same
image as `api`; no volume (no Data Protection keys, FR-502), no job worker, no pre-deploy command, healthcheck
`/health/ready`. Public domain: `api.tevrin.dev` (production), `api.tevrin.benfielder.com` (preview), target port 8080.

| Variable | Source | Value | Required | Notes |
| --- | --- | --- | --- | --- |
| `TEVRIN_HOST` | literal | `consumer` | yes | FR-501. `backend/entrypoint.sh` starts `Tevrin.ConsumerApi` from `/app/hosts/consumer` |
| `ASPNETCORE_ENVIRONMENT` | literal | `Production` | yes | FR-489: the issuer and audience must be https, or the host exits 1 at start-up naming the setting |
| `ASPNETCORE_HTTP_PORTS`, `PORT` | literal | `8080` | yes | As on `api` |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | literal | `true` | yes | The Railway edge terminates TLS; the host sees `https` through `X-Forwarded-Proto` |
| `ForwardedHeaders__ForwardLimit` | literal | `1` | yes | App → Railway edge → consumer-api: one hop |
| `Telemetry__ConsoleExporter` | literal | `false` | yes | JSON logs only |
| `ConnectionStrings__Tevrin` | reference | same as `api` | yes | D-1.0.0-17: one database for every host |
| `Auth__Issuer` | operator-set (ignored in IaC) | `https://auth.tevrin.dev/` (production), `https://auth.tevrin.benfielder.com/` (preview) | yes | FR-489. Exactly auth's `Auth__Issuer`, **trailing slash included**: tokens with another `iss` are refused. The same name as on `auth`, so it is listed once in `variables.ignore` (`operatorSetAuthVariables`) |
| `Auth__ConsumerAudience` | operator-set (ignored in IaC) | `https://api.tevrin.dev/` (production), `https://api.tevrin.benfielder.com/` (preview) | yes | FR-489. Exactly auth's `Auth__ConsumerAudience`: the `aud` tokens must carry. Listed once, as above |
| `Auth__MetadataAddress` | operator-set (ignored in IaC) | **unset** | no | FR-489. Where the discovery document (and, on the same origin, the JWKS) is fetched. Unset = `{Auth__Issuer}.well-known/openid-configuration` over public https: keep it unset on Railway. A private `http://auth.railway.internal:8080/…` address doesn't work there (auth accepts only https requests) |
| `Consumer__Limits__RequestsPerMinute` | operator-set (ignored in IaC) | unset (`120`) | no | FR-495, §4.113: requests per client per minute across `/v1`; over it 429 `RATE_LIMITED`. 1 to 1,000,000, else the host doesn't start. Keep unset |
| `Consumer__Limits__ActiveRunsPerApp`, `__RunStartsPerAppPerDay`, `__WorkspacesPerAppPerPack` | operator-set (ignored in IaC) | unset (`10`, `1000`, `10000`) | no | FR-495, §4.113: an app's run and workspace quotas; over one, 429 `QUOTA_EXCEEDED` with `reason` and `Retry-After`. Keep unset |
| `Llm__Providers__Ollama__Enabled`, `Llm__Providers__Fake__Enabled` | literal | `false` | yes | FR-157, FR-497: the same as `api`. The consumer refuses a run bound to a provider turned off here (`PROVIDER_NOT_CONFIGURED`), so a change on `api` is made here too |
| `Auth__AllowLoopbackHttp`, `Auth__AllowHttpMetadata` | — | **unset** (`false`) | — | Docker Desktop only (loopback http issuer, http metadata on the cluster network). Not in `variables.ignore`, so a value set on Railway shows as a planned deletion |
| `RAILWAY_RUN_UID` | — | **unset** | — | The entrypoint drops to `$APP_UID` (FR-106) |

## `web` (Next.js custom server, public)

| Variable | Source | Value | Required | Notes |
| --- | --- | --- | --- | --- |
| `BACKEND_URL` | reference | `http://${{api.RAILWAY_PRIVATE_DOMAIN}}:8080` | yes | Server-only, read at runtime (never `NEXT_PUBLIC_*`). `/api` and the SignalR WebSockets go there |
| `PORT` | literal | `8080` | yes | Listen port, healthcheck port and the generated domain's target port |
| `NODE_ENV` | literal | `production` | yes | Also set in the image |
| `TRUST_EDGE_FORWARDED` | literal | `true` | yes | Keeps the `X-Forwarded-Proto`/`-Host` values Railway's edge sets, for the API's Secure cookies and the Live origin check (FR-98). Not set in Kubernetes |

## `postgres` (Railway Postgres 18)

Railway manages these (`PGHOST`, `PGPORT`, `PGDATABASE`, `PGUSER`, `PGPASSWORD`, `DATABASE_URL`, `DATABASE_PUBLIC_URL`,
`POSTGRES_*`). Don't edit them. The API only uses the five `PG*` values, through `ConnectionStrings__Tevrin`.
`DATABASE_PUBLIC_URL` exists only if a TCP proxy is enabled. Keep it disabled.

## GitHub Actions (deploy workflow, FR-110)

| Name | Kind | Where | Notes |
| --- | --- | --- | --- |
| `RAILWAY_TOKEN` | secret | GitHub environment `preview`, and GitHub environment `production` | A Railway **project token** scoped to that Railway environment. Used by `railway up` and the read-only deployment, domain and TCP-proxy queries |
| `RAILWAY_API_TOKEN` | secret | both GitHub environments | A Railway **workspace token**. Used only by the read-only `railway config plan` drift check, because IaC rejects project tokens ("Unauthorized") |
| `SMOKE_EMAIL`, `SMOKE_PASSWORD` | secret | both GitHub environments | The per-environment smoke account (README step 6). Optional: without them only the read-only checks run. Since 1.0.0 the smoke test signs in through auth's pages and creates the account there if it doesn't exist yet (FR-540) |
| `RAILWAY_WEB_URL` | variable | both GitHub environments | `https://<web domain>`. The smoke test base URL. Preview: `https://tevrin.benfielder.com` after the D-1.0.0-55 move (was `https://aide.benfielder.com`) |
| `AUTH_ENABLED` | variable | both GitHub environments | FR-478, FR-540. Must be `true`: the deploy declares `auth` in the drift check (`TEVRIN_AUTH_ENABLED`), deploys it after `api`, requires it to have a public domain, smoke-tests its discovery issuer (`https://auth.tevrin.benfielder.com/` preview, `https://auth.tevrin.dev/` production, fixed in `deploy-environment.yml`) and signs the smoke account in through it. Since 1.0.0 PR 8, unset or anything else **refuses the deploy** before anything is uploaded (the web app can't sign in without auth). Set it after `TEVRIN_AUTH_ENABLED=true railway config apply` created the service and its variables are set (README steps 8 and 8a) |
| `CONSUMER_ENABLED` | variable | both GitHub environments | FR-501 deploy guard, as `AUTH_ENABLED`. `true`: the deploy declares `consumer-api` in the drift check (`TEVRIN_CONSUMER_ENABLED`), deploys it last (after `web`), requires it to have a public domain and smoke-tests it (`deploy/scripts/smoke-consumer.sh`). Unset or anything else: skipped with a warning in the job summary. Set it only after `TEVRIN_CONSUMER_ENABLED=true railway config apply` created the service and its variables are set (README step 10) |
| `RAILWAY_CONSUMER_URL` | variable | both GitHub environments | FR-501. The consumer API's https origin for the smoke test: `https://api.tevrin.benfielder.com` (preview), `https://api.tevrin.dev` (production). Optional: unset = those same §9.5 URLs |
| `SMOKE_CONSUMER_CLIENT_ID`, `SMOKE_CONSUMER_CLIENT_SECRET` | secret | `preview` only | Optional (FR-501). A smoke app's credentials: with `SMOKE_CONSUMER_SLUG` (and `AUTH_ENABLED`), each preview deploy runs §3.7's quick start (token, discover, start a run, read it). Starts one real run with the app owner's LLM keys. Never set in `production` (ignored there) |
| `SMOKE_CONSUMER_SLUG` | variable | `preview` only | Optional. The seeded pack the smoke app has access to. `SMOKE_CONSUMER_PIPELINE` (default: its first pipeline) and `SMOKE_CONSUMER_INPUTS` (a JSON object) are optional variables too |
