# Tevrin on Railway (FR-107 to FR-112)

One Railway project, `tevrin` (named `aide` before 0.8.0, FR-327; see [the rename runbook](../../docs/operations/rename-to-tevrin.md)), with two environments: `preview` and `production`. Each environment has:

- **`web`:** the Next.js server from `frontend/Dockerfile`, with healthcheck `/healthz` and a public custom domain
  (D-V6-27): **`https://www.tevrin.dev`** in `production`, **`https://tevrin.benfielder.com`** in `preview` (which also
  keeps its generated `*.up.railway.app` domain; it was `https://aide.benfielder.com` until the D-1.0.0-55 move, step 9)
- **`api`:** the ASP.NET API from `backend/Dockerfile`, private only, with a 5 GB volume at `/data` (the Hobby plan's size), migrations as its
  pre-deploy command, and healthcheck `/api/health/ready`
- **`auth`** (1.0.0, FR-478, once turned on: step 8): the auth host (`Tevrin.Auth`, OpenIddict), the same image as
  `api` with `TEVRIN_HOST=auth`, public on **`https://auth.tevrin.dev`** (`production`) and
  **`https://auth.tevrin.benfielder.com`** (`preview`), no volume, no pre-deploy command, healthcheck `/health/ready`
- **`consumer-api`** (1.0.0, FR-501, once turned on: step 10): the consumer API (`Tevrin.ConsumerApi`, `/v1/*` for
  developer apps), the same image as `api` with `TEVRIN_HOST=consumer`, public on **`https://api.tevrin.dev`**
  (`production`) and **`https://api.tevrin.benfielder.com`** (`preview`), no volume, no pre-deploy command, healthcheck
  `/health/ready`. Not to be confused with `api`, which stays private
- **`postgres`:** Railway Postgres 18 (`postgres-ssl:18`, SPEC D-V3-13; local and CI run 18 too, D-V5-1)

The browser only talks to `web`, which proxies `/api` and the SignalR WebSockets to
`http://api.railway.internal:8080`.

| What | Where |
| --- | --- |
| Infrastructure as Code | [`.railway/railway.ts`](../../.railway/railway.ts) (`railway config plan` / `apply`) |
| Every variable | [`variables.md`](variables.md) |
| Smoke test | [`deploy/scripts/smoke-remote.sh`](../scripts/smoke-remote.sh) `<web-url> [auth-url]` (signs in through auth's pages with [`sign-in-via-auth.sh`](../scripts/sign-in-via-auth.sh), FR-540); auth: [`smoke-auth.sh`](../scripts/smoke-auth.sh) `<auth-url> <issuer>`; consumer API: [`smoke-consumer.sh`](../scripts/smoke-consumer.sh) `<consumer-url>` |
| Auth certificates | [`docs/operations/auth-certificates.md`](../../docs/operations/auth-certificates.md) (create, set, rotate) |
| Deploys | `.github/workflows/deploy.yml`: `preview` after green CI on `main`; `production` when a GitHub release `x.y.z` is published (FR-231) or by manual dispatch, with approval either way (FR-110) |

Agents follow STACK.md autonomy (`preview`). They can run `railway config plan` and deploy to `preview`. Production
deploys (including publishing a release, which starts one) and `config apply` against production happen only on Ben's explicit request. Nobody runs
`--confirm-destructive` without reviewing the exact destroys.

## Prerequisites

1. **A Railway account on the Hobby plan or higher** (Tevrin's account is on Hobby since 2026-12-02). The Free and Trial
   plans cap volumes at 0.5 GB, which is below `sizeMB: 5000` in `railway.ts` (apply fails), and keep old images for
   rollback for only 24 h.
2. **Railway CLI 5.49.1 or newer.** IaC needs at least 5.42.1, and 5.49.1 fixes pre-deploy handling. Install it with
   `npm i -g @railway/cli` (or see Railway's install docs), then check it with `railway --version`.
3. **`railway login`** opens a browser. Use `railway login --browserless` on a headless machine.
4. **Node 24 and the IaC package:** run `npm ci --prefix .railway`. The CLI evaluates `.railway/railway.ts` with Node
   and the `railway` package pinned in `.railway/package.json`. To type-check it, run
   `npm --prefix .railway run typecheck`.
5. **One project token per environment** (dashboard: Project → Settings → Tokens → choose the environment). Store each
   one as the `RAILWAY_TOKEN` secret of the matching GitHub environment (`preview`, `production`). A project token
   can deploy only in its own environment. Creating environments needs your login (or an account token), not a
   project token.
6. **A workspace token for the drift check** (dashboard: Account → Tokens → workspace "Ben Fielder's Projects"), stored
   as the `RAILWAY_API_TOKEN` secret of both GitHub environments. `railway config plan` (IaC) rejects project tokens
   with "Unauthorized" even when `railway status` works with them (found on the first preview deploy, 2026-10-24), so
   `deploy.yml` runs only the read-only plan with this token, scoped by `RAILWAY_PROJECT_ID` and `--environment`.
   Everything else (`railway up`, deployment, domain and TCP-proxy listing) uses the project token.
7. **The `production` GitHub environment** (FR-231). Before the first release, the `production` GitHub environment must exist (Settings → Environments → New environment `production`) with Ben as **required reviewer**, the `RAILWAY_TOKEN`, `RAILWAY_API_TOKEN`, `SMOKE_EMAIL` and `SMOKE_PASSWORD` secrets and the `RAILWAY_WEB_URL` variable, and **Deployment branches and tags** set to *Selected branches and tags*: branch `main` **and** tag `*.*.*`. A release run's ref is the tag, so a `main`-only rule rejects it. If the environment doesn't exist, publishing a release creates it with no reviewer. See
   [Releases](../../docs/operations/releases.md).

## First-time setup

Run these from the repo root. In each environment, finish all the steps before its first deploy.

### 1. Project and environments (FR-108)

```bash
railway init --name tevrin           # creates the project (or create it in the dashboard), links this folder
railway environment new preview     # empty environment; don't --duplicate production (that would copy its variables)
railway environment link production # Railway creates `production` with every new project
```

Each environment has its own Postgres, `/data` volume, `Approvals__SigningKey` and Data Protection key ring, because
every resource and variable is per environment. Both run the Production configuration (`ASPNETCORE_ENVIRONMENT=Production`,
`Seed__Enabled=false`, no Fake providers). Don't enable PR environments: they would fork `preview` with its secrets.

### 2. Apply the IaC to each environment

```bash
npm ci --prefix .railway
railway environment link preview
railway config plan                 # expect: create postgres, volume api-data, services api and web
railway config apply                # review the plan it shows, then confirm
railway environment link production
railway config plan && railway config apply
```

Run these from `.railway/`: `railway link` is stored per directory, and that's where the IaC lives.

**Windows (npm-installed CLI).** `railway/iac` 3.16 checks the CLI version by running `process.env._` (or plain `railway`)
with `execFileSync`. On Windows that only finds the npm shims (`railway.cmd`/`.ps1`), which it can't run, so the plan
fails with "requires Railway CLI 5.42.1 or newer" even on 5.71. In PowerShell, point `_` at the real binary first:

```powershell
$env:_ = "$env:APPDATA\npm\node_modules\@railway\cli\bin\railway.exe"
railway config plan
```

Git Bash can't do this: bash sets `_` to each command's own path. Use PowerShell. Linux and macOS (including CI) are unaffected.

**What the first apply on preview taught us (2026-10-24).** The early applies failed with
`Apply finished with status failed; failed changes: change ×N`. The human output lists every change as failed, because one
rejected change fails the whole batch. The cause was the `api-data` volume: 5 GB exceeds the current plan's 500 MB maximum.
Only `railway config apply --json --yes` shows it, under `applyResult.diagnostics` ("Max size of 500 MB on current plan").
To diagnose a failed apply, run that command and read the diagnostics. `railway.ts` now holds settings that keep the
plan drift-free after apply:

- **Volume:** `region: 'iad'` (and a `sizeMB` the plan allows: 500 then, 5000 on Hobby). Railway assigns a region, and leaving it unset plans a destructive change.
- **Services:** `source: { type: 'github', rootDirectory }` with no repo. That is how Railway records a repo-less service
  with a root directory. Nothing is connected to GitHub.
- **Build:** `dockerfilePath: 'Dockerfile'` next to `builder: 'DOCKERFILE'`. Without it Railway kept RAILPACK.
- **Restart policy:** omitted. Railway's default (ON_FAILURE, 10 retries) is stored as null, so declaring it drifts forever.

Plan and apply use the linked environment. In CI, plan uses the workspace token with `--environment <env>` (step 5, item 6). `railway.ts` doesn't
branch on the environment, so both environments get the same configuration. After the first apply, `railway config plan`
should report no changes (FR-107). CI checks that with `railway config plan --detailed-exit-code` before every deploy,
where exit 2 means drift and stops the deploy.

**Operator-set variables and `variables.ignore`.** IaC owns every variable on a service, so a variable that exists in
Railway but not in `railway.ts` is planned for **deletion**, which would also make CI's drift check fail. To keep one
file for both environments, `railway.ts` lists `App__PublicBaseUrl` (required, the environment's public URL, D-V6-27), `Approvals__SigningKey` and the **full optional set** from
[variables.md](variables.md) (`Llm__*`, `GitHub__App__*`, `GitHub__OAuth__*`, `GitLab__Instances__0__*`, `GitLab__RequestTimeout`,
`Bitbucket__OAuth__*`, `Notifications__DatabaseExpirySweepInterval`, `Smtp__*`, 41 names) in
`operatorSetApiVariables`, which is the project-level `variables.ignore`. IaC never touches an ignored name, whether it
is set or not, so setting any of them in either environment needs no code change. An ignored name may be set or unset,
which is why it is used instead of `preserve()`. `variables.ignore` is a CLI 5.71 feature that the `railway` 3.16 package doesn't type yet, hence a cast in `railway.ts`.

While a name is unset, `railway config plan` prints one warning per name:
`variables.ignore pattern "<name>" matches no variable`. That is expected and harmless. A variable set in Railway that is
neither declared in `railway.ts` nor in the ignore list is still planned for deletion.

**First-plan checklist** (each environment, before the first apply):

- [ ] The plan creates `postgres`, volume `api-data`, and services `api` and `web`, and destroys nothing.
- [ ] The plan shows no add, change or error for the ignored `App__PublicBaseUrl`, `Approvals__SigningKey`, `Llm__*`, `GitHub__*`, `GitLab__Instances__0__*`,
      `GitLab__RequestTimeout`, `Bitbucket__OAuth__*` and `Smtp__*` names. Only the "matches no variable" warnings for names you haven't set are expected.
- [ ] `api` shows the pre-deploy command, `preDeployTimeoutSeconds: 600`, healthcheck `/api/health/ready`, and no
      domain or TCP proxy.
- [ ] After the apply and the step 3 secrets, `railway config plan --detailed-exit-code` exits 0.
- [ ] On the first deploy run, the "api has no public domain or TCP proxy" step passes. With none, the CLI may print
      `No domains found for service …` / `No TCP proxies found for service …` instead of JSON, which the step treats as
      empty. Any other non-JSON output or error fails the step: check the CLI output format if that happens.

If the apply still fails on these names, `railway.ts` can instead use per-environment lists:
`export default defineRailway((ctx) => …)`, spreading only the names that environment actually uses. Adding a secret to
one environment is then: set the value in Railway, add its name to that environment's list, and plan (no destroys, no
changes).

### 3. One-time dashboard or CLI steps (not expressible in IaC)

Do these per environment, with that environment linked:

| Step | How |
| --- | --- |
| **Web domain** (D-V6-27) | `web` → Settings → Networking → **Custom Domain**, target port 8080: `www.tevrin.dev` in `production`, `tevrin.benfielder.com` in `preview` (was `aide.benfielder.com`: step 9). Add the DNS records Railway shows at the domain's DNS provider and wait until Railway shows the domain as verified. For production that's a `CNAME www → <target Railway shows>` at IONOS. The bare `tevrin.dev` can't take a CNAME at IONOS, so it isn't a Railway domain: an IONOS HTTP redirect ("Arbitrary URL", `www` not included) sends it to `https://www.tevrin.dev`, keeping the path (IONOS answers 302). Never set a redirect on `www` itself: it would replace the CNAME. Domains are not part of IaC |
| **Public URL** | `railway variable set App__PublicBaseUrl=https://www.tevrin.dev --service api --environment production --skip-deploys` (`https://tevrin.benfielder.com` for `preview`). No trailing slash. It's in `operatorSetApiVariables`, so IaC leaves it alone |
| **GitHub environment URL** | Set the variable `RAILWAY_WEB_URL` of the matching GitHub environment to the same URL. The smoke test runs against it |
| **No api domain** | Check `api` → Settings → Networking shows no public domain and no TCP proxy. Never generate one. Every deploy fails if one exists (FR-111) |
| **Signing key** | `openssl rand -hex 32 \| railway variable set Approvals__SigningKey --stdin --service api --environment <env> --skip-deploys` (64 characters, read from stdin so it never appears in argv or shell history). Use a new value for each environment. Don't echo it anywhere else |
| **Optional secrets** | LLM, GitHub App/OAuth, GitLab instance, Bitbucket OAuth and SMTP values: see [variables.md](variables.md). Set them the same way (`--stdin` for secrets). Their names are already in `operatorSetApiVariables` (`variables.ignore`) in `railway.ts`. A name not in that list must be added there first, or the next plan deletes it |
| **Postgres backups** | `postgres` → Backups → schedule **Daily + Weekly** in `production`. Optional in `preview` |
| **Volume backups** | `api` → Backups (the `api-data` volume) → **Daily + Weekly** in `production`. See [Backups](#backups) |
| **Volume size** | 5 GB (`sizeMB: 5000`), the Hobby plan's size, raised from 500 MB on 2026-12-02. Railway grows a volume live with no downtime; an apply after the change resizes it. Shrinking isn't supported |
| **Source** | Don't connect the GitHub repo to `web` or `api`. Deploys come from GitHub Actions with `railway up` (D-V3-7). `railway.ts` declares `source` with a root directory and no repo, so nothing is connected. The watch paths in `railway.ts` (`/frontend/**`, `/backend/**`) only matter if a repo is connected later |

`App__PublicBaseUrl` is set per environment (D-V6-27), because each environment has its own custom domain and IaC is
one definition for both. The API validates it at start-up, so set it, and the domain, before the first deploy. To move
an environment to another domain, add the new custom domain, change `App__PublicBaseUrl` and `RAILWAY_WEB_URL`, then
update the GitHub App and OAuth URLs (step 7).

### 4. First deploy

Normally the deploy workflow does this. By hand (preview only, unless Ben asks for production):

```bash
railway up --service api --environment preview --ci   # from the repo root: Railway builds from the service root dir
railway deployment list --service api --environment preview   # repeat until the new deployment is SUCCESS
railway up --service web --environment preview --ci
railway deployment list --service web --environment preview   # until SUCCESS
deploy/scripts/smoke-remote.sh https://<web-domain>
```

`railway up --ci` streams the build log and exits once the image is built. It doesn't wait for the pre-deploy
migration or the healthcheck, so wait for `SUCCESS` (or `FAILED`/`CRASHED`) before the next step. Deploy `api` first. Its pre-deploy command runs the migration bundle
(`/bin/sh -c 'exec /app/efbundle --connection "$ConnectionStrings__Tevrin"'`). The shell is needed because Railway runs
Dockerfile commands in exec form, which doesn't expand variables.

Check that the build log shows the `backend` (or `frontend`) Dockerfile. If Railway can't find a Dockerfile, the upload
didn't honour the root directory. In that case, deploy with `railway up backend --path-as-root --service api` (and
`frontend` for `web`) and remove `rootDirectory` from `railway.ts`.

### 5. First Admin: straight after the first deploy (FR-3)

The **first account registered becomes Admin**, and the URL is public. Seeding is off on Railway, so there is no
`admin@aide.local`. Immediately after an environment's first successful deploy, before the URL is shared or the smoke
account is created:

1. Open `https://<web-domain>/register` and create your admin account.
2. Check Admin is reachable in the menu.

If someone else got there first, they are Admin and can't be demoted by a non-admin. Treat the environment as
compromised: before anything else is stored there, decide with the project owner whether to reset its database (this
deletes its data), then register again. To keep a later mistake recoverable, give a second trusted person Admin
(Admin → Users → role) once they have registered.

### 6. The smoke account

The smoke test signs in with a **normal (non-admin) user**. Since 1.0.0 (FR-540) it signs in the way a browser does,
through the auth host's Sign in page ([`sign-in-via-auth.sh`](../scripts/sign-in-via-auth.sh): curl and a cookie jar,
`/api/auth/signin` → `auth/account/signin` → `/api/auth/oidc/callback`). If the Sign in page refuses the credentials, it
creates the account on auth's Create an account page and carries on (`SMOKE_REGISTER=0` turns that off). The first
account of an empty database becomes Admin (FR-3), so register the first Admin (step 5) before the first smoke test
with credentials. After that, per environment:

1. Pick `smoke+preview@<your-domain>` (and `smoke+production@…`) and a long random password. Register it at `/register`
   (which goes to auth's Create an account page), or let the first smoke test create it.
2. Store them as the GitHub environment secrets `SMOKE_EMAIL` and `SMOKE_PASSWORD` (environments `preview` and
   `production`).
3. Store the web URL as the GitHub environment variable `RAILWAY_WEB_URL`.

The smoke test runs `GET /api/projects`, opens the live-updates WebSocket as this user and signs out (ending the auth
session too). It changes nothing else. A refused password is never retried, so it can't lock the account out.

### 7. GitHub App and OAuth against the Railway URL

URLs are per environment, so register a separate GitHub App (or OAuth App) for `preview` and for `production`.

- **Tevrin GitHub App (recommended):** sign in as Admin, then go to Admin → Integrations → GitHub → Register. The manifest
  uses `App__PublicBaseUrl`, so its callback and setup URLs point at this environment's domain. The App's keys are
  stored encrypted with this environment's Data Protection keys.
- **OAuth App (0.1.0 sign-in, only while no GitHub App exists):**
  - Homepage URL: `https://<web-domain>`
  - Callback URL: `https://<web-domain>/api/auth/github/callback`
  - Set `GitHub__OAuth__ClientId` and the `GitHub__OAuth__ClientSecret` secret in Railway for that environment (both
    are in `operatorSetApiVariables` in `railway.ts`).
- **Changing the domain:** re-register the App, or edit its URLs, after changing `App__PublicBaseUrl`. Production's
  App is registered against `https://www.tevrin.dev`, preview's against `https://tevrin.benfielder.com` (moved from
  `https://aide.benfielder.com` in step 9).

### 8. Turn on the auth service (1.0.0 FR-478; SPEC Q2, Q8)

`railway.ts` declares `auth` only when `TEVRIN_AUTH_ENABLED=true`, and the deploy workflow passes the GitHub
environment variable `AUTH_ENABLED` to it. **Since 1.0.0 PR 8 auth is required** (FR-540): the web app signs in only
through it, so a deploy to an environment whose `AUTH_ENABLED` isn't `true` is refused before anything is uploaded (the
job summary says why). Do this per environment, `preview` first. Production only on Ben's explicit request (STACK.md
autonomy). Then do step 8a.

1. **Plan (Q8).** One more always-on container per environment (see [Costs](#costs-and-limits-to-watch)); the consumer
   API (PR 6) adds another. Check the workspace plan and usage limits first. Make the certificates now too (Q2,
   [Auth certificates](../../docs/operations/auth-certificates.md), "Create a pair"); they're set in step 3.
2. **Create the service.** The service must exist before its variables can be set. Review, then apply (it must show
   only `+ Create service auth` and no destroys):

   ```bash
   TEVRIN_AUTH_ENABLED=true railway config plan --environment preview
   TEVRIN_AUTH_ENABLED=true railway config apply --environment preview
   ```

   On Windows, run them from PowerShell (`$env:TEVRIN_AUTH_ENABLED='true'`): the IaC package can't find the CLI from
   Git Bash. The apply only creates the service and its literal variables: no repo or image is connected (deploys
   come from `railway up`), so nothing is built or started. If Railway does show a deployment for it, it fails at
   start-up without the certificates, which is harmless: nothing routes to `auth` yet, and with `AUTH_ENABLED` unset
   the workflow refuses to deploy anything to that environment (FR-540). Check Railway → `auth` → Deployments after the apply to confirm.
3. **Variables on `auth`** (operator-set, [variables.md](variables.md#auth-tevrinauth-public-100-fr-478)), all with
   `--skip-deploys`: the four `Auth__*Certificates__0__*` secrets
   ([Auth certificates](../../docs/operations/auth-certificates.md), "Set them on Railway"; in Production auth
   refuses to start without both kinds, FR-469), and the two required URLs:

   ```bash
   railway variable set Auth__Issuer=https://auth.tevrin.benfielder.com/ Auth__ConsumerAudience=https://api.tevrin.benfielder.com/ \
     --service auth --environment preview --skip-deploys
   railway variable set App__AuthBaseUrl=https://auth.tevrin.benfielder.com App__ConsumerBaseUrl=https://api.tevrin.benfielder.com \
     --service api --environment preview --skip-deploys
   ```

   Production: `https://auth.tevrin.dev/`, `https://api.tevrin.dev/`, then `https://auth.tevrin.dev` and
   `https://api.tevrin.dev` on `api` (no trailing slash there; unset, `api` still starts with localhost defaults and only
   the Apps page snippets are wrong). The issuer keeps its
   trailing slash and must match exactly: the deploy checks it. Never set `Auth__AllowLoopbackHttp` on Railway.
4. **Domain and DNS (D-1.0.0-43).** `auth` → Settings → Networking → **Custom Domain**, target port 8080:
   `auth.tevrin.benfielder.com` (preview) or `auth.tevrin.dev` (production). Add the `CNAME` Railway shows at the DNS
   provider (`auth` under `tevrin.benfielder.com` / `tevrin.dev`) and wait until Railway shows it verified. Don't
   generate a `*.up.railway.app` domain for `auth`. The consumer API's `api.tevrin.benfielder.com` / `api.tevrin.dev`
   records go on its own service, `consumer-api` (step 10), never on `api`, which stays private.
5. **Turn it on.** GitHub → Settings → Environments → `preview` → Variables: `AUTH_ENABLED` = `true`. Then run
   Deploy (Actions → Deploy → Run workflow, `preview`). It deploys `api`, then `auth`, then `web`, checks `auth` has a
   public domain and `api` none, and runs `smoke-auth.sh` (discovery `issuer` = `Auth__Issuer`).
6. **Record it.** Add the domain to the DNS table below.

auth can't be paused any more: with `AUTH_ENABLED` other than `true` every deploy is refused (FR-540), and a plan
without `TEVRIN_AUTH_ENABLED=true` would delete `auth` (never apply it).

### 8a. Web sign-in through auth (1.0.0 PR 8; FR-531, FR-535, FR-540)

From PR 8, `api` is the OpenID Connect client `tevrin-web` of `auth` (§4.123), and the old `/api/auth/login` is gone.
Both hosts refuse to start in Production without the client's settings, so do this **before the first deploy of PR 8**
to an environment, `preview` first (SPEC §9.5: auth must be live on preview before PR 8 merges). Every user signs in
once more after that deploy. **Timing:** apply it just before merging PR 8. Once these variables exist on Railway, a
`main` deploy from before PR 8 fails the drift check (its `railway.ts` would plan deleting the `Auth__WebClient__*`
variables); nothing is uploaded then, but the deploy is blocked until PR 8 merges.

1. **The shared secret.** Railway → project → Settings → **Shared Variables** → environment `preview` → add
   `TEVRIN_WEB_CLIENT_SECRET` with a new random value (`openssl rand -hex 32`; a different one per environment, never
   reused, never in git). `railway.ts` references it on both services as `Auth__WebClient__ClientSecret`
   (`${{shared.TEVRIN_WEB_CLIENT_SECRET}}`), so `api` and `auth` always agree. To rotate it, change it here and redeploy
   both; only sign-ins in progress fail.
2. **`Auth__Issuer` on `api`** (operator-set, the same value as on `auth`, trailing slash included):

   ```bash
   railway variable set Auth__Issuer=https://auth.tevrin.benfielder.com/ --service api --environment preview --skip-deploys
   ```

   Production: `https://auth.tevrin.dev/`. Leave `Auth__MetadataAddress` unset on `api`: discovery, keys and the code
   exchange then use the issuer's public https URL (D-1.0.0-63; a private `http://auth.railway.internal` address is
   refused, auth accepts plain http only on loopback). Never set `Auth__AllowHttpMetadata` or `Auth__AllowLoopbackHttp`.
3. **Apply the IaC** (from PowerShell on Windows, as in step 8). The plan must show exactly these four changes and no
   destroys (with `TEVRIN_CONSUMER_ENABLED` too once `consumer-api` exists):

   ```powershell
   $env:TEVRIN_AUTH_ENABLED='true'; $env:TEVRIN_CONSUMER_ENABLED='true'
   railway config plan --environment preview
   #   + Set variable api.Auth__WebClient__ClientSecret
   #   + Set variable auth.Auth__WebClient__ClientSecret
   #   + Set variable auth.Auth__WebClient__PostLogoutRedirectUris__0
   #   + Set variable auth.Auth__WebClient__RedirectUris__0
   railway config apply --environment preview
   ```

   auth's redirect URIs are `${{api.App__PublicBaseUrl}}/api/auth/oidc/callback` and `${{api.App__PublicBaseUrl}}/`,
   so they follow the web domain (step 9 moves preview's). `App__PublicBaseUrl` must have no trailing slash.
4. **Optional:** `App__PublicBaseUrl` on `auth` (the same value as on `api`). Unset, auth uses the redirect URI's origin
   for the "Go to Tevrin" link and its CSP `form-action` (D-1.0.0-85), which is the same thing.
5. **Deploy** (Actions → Deploy → `preview`, or merge PR 8). Order: `api`, `auth`, `web`, then `consumer-api`. The smoke
   test signs in through auth's pages and checks the Sign in page's CSP (`form-action 'self' <web origin>`).
6. **Production**, only when Ben asks: the same with `https://auth.tevrin.dev/` and its own `TEVRIN_WEB_CLIENT_SECRET`,
   before the release that ships PR 8.

The Git-host OAuth apps keep their callback URLs (FR-537).

| Environment | Service | Custom domain | DNS record |
| --- | --- | --- | --- |
| production | `web` | `www.tevrin.dev` | `CNAME www` at IONOS (step 3) |
| production | `auth` | `auth.tevrin.dev` | `CNAME auth` → the target Railway shows (added 2026-12-06, active) |
| preview | `web` | `tevrin.benfielder.com` | the record Railway shows (to add, step 9) |
| preview | `auth` | `auth.tevrin.benfielder.com` | `CNAME auth.tevrin` → the target Railway shows (added 2026-12-06, active) |
| production | `consumer-api` | `api.tevrin.dev` | `CNAME api` → the target Railway shows (to add, step 10) |
| preview | `consumer-api` | `api.tevrin.benfielder.com` | `CNAME api.tevrin` → the target Railway shows (to add, step 10) |

### 9. Move the preview web domain (D-1.0.0-55)

Preview `web` moves from `aide.benfielder.com` to `tevrin.benfielder.com`, so preview's domains all sit under
`tevrin.benfielder.com`. In this order, so preview never breaks:

1. `web` (preview) → Settings → Networking → **Custom Domain** `tevrin.benfielder.com`, target port 8080. Add the
   record Railway shows at the DNS provider (an apex-of-subdomain name: a `CNAME tevrin` under `benfielder.com`) and wait
   until it is verified. Keep `aide.benfielder.com` for now.
2. `railway variable set App__PublicBaseUrl=https://tevrin.benfielder.com --service api --environment preview` (this
   redeploys `api`; sign-in cookies are host-only, so users sign in again on the new domain).
3. GitHub → Environments → `preview` → variable `RAILWAY_WEB_URL` = `https://tevrin.benfielder.com`.
4. The preview GitHub App (and any OAuth App): homepage `https://tevrin.benfielder.com`, callback
   `https://tevrin.benfielder.com/api/auth/github/callback` and setup URL on the same domain (step 7). GitLab and
   Bitbucket OAuth apps for preview, if any: their callback URLs too (step 7a).
5. Run Deploy for `preview` (or `deploy/scripts/smoke-remote.sh https://tevrin.benfielder.com`). When the smoke test
   passes on the new domain, remove `aide.benfielder.com` from `web` and its DNS record.

### 10. Turn on the consumer API (1.0.0 FR-501; SPEC Q8)

The same pattern as auth (step 8). `railway.ts` declares `consumer-api` only when `TEVRIN_CONSUMER_ENABLED=true`, and the
deploy workflow passes the GitHub environment variable `CONSUMER_ENABLED` to it. Until it is `true` in a GitHub
environment, deploys there skip `consumer-api` (a warning in the job summary) and the drift check doesn't expect it.
Turn auth on first: without it no app can get a token. `preview` first; production only on Ben's explicit request.

1. **Plan (Q8).** One more always-on container per environment (see [Costs](#costs-and-limits-to-watch)).
2. **Create the service.** Review, then apply (it must show only `+ Create service consumer-api` and no destroys). Keep
   `TEVRIN_AUTH_ENABLED=true` set too once auth exists, or the plan deletes `auth`:

   ```bash
   TEVRIN_AUTH_ENABLED=true TEVRIN_CONSUMER_ENABLED=true railway config plan --environment preview
   TEVRIN_AUTH_ENABLED=true TEVRIN_CONSUMER_ENABLED=true railway config apply --environment preview
   ```

   On Windows, from PowerShell (`$env:TEVRIN_CONSUMER_ENABLED='true'`, and `$env:TEVRIN_AUTH_ENABLED='true'`). As with
   auth, nothing is built or started by the apply; a deployment Railway might show fails at start-up without the
   variables below, which is harmless.
3. **Variables on `consumer-api`** (operator-set,
   [variables.md](variables.md#consumer-api-tevrinconsumerapi-public-100-fr-501)), with `--skip-deploys`. The issuer
   and the audience are exactly auth's (trailing slashes included): tokens whose `iss` or `aud` differ are refused.

   ```bash
   railway variable set Auth__Issuer=https://auth.tevrin.benfielder.com/ Auth__ConsumerAudience=https://api.tevrin.benfielder.com/ \
     --service consumer-api --environment preview --skip-deploys
   ```

   Production: `https://auth.tevrin.dev/` and `https://api.tevrin.dev/`. In Production the host exits 1 at start-up,
   naming the setting, when either is missing or `http`. Leave `Auth__MetadataAddress` unset: the discovery document
   and keys then come from the issuer's public https URL. (A private-network address such as
   `http://auth.railway.internal:8080/...` doesn't work on Railway: auth accepts only https requests, and
   `Auth__AllowHttpMetadata` is Docker Desktop only.) Never set `Auth__AllowLoopbackHttp` or `Auth__AllowHttpMetadata`
   on Railway. **Reminder:** `App__ConsumerBaseUrl` on `api` (step 8, item 3: `https://api.tevrin.benfielder.com`,
   `https://api.tevrin.dev`, no trailing slash) is what the Apps page snippets show; set it now if it isn't.
4. **Domain and DNS (§9.5).** `consumer-api` → Settings → Networking → **Custom Domain**, target port 8080:
   `api.tevrin.benfielder.com` (preview) or `api.tevrin.dev` (production). Add the `CNAME` Railway shows (`api.tevrin`
   under `benfielder.com` / `api` under `tevrin.dev`) and wait until it is verified. No `*.up.railway.app` domain.
5. **Turn it on.** GitHub → Settings → Environments → `preview` → Variables: `CONSUMER_ENABLED` = `true`, and
   `RAILWAY_CONSUMER_URL` = `https://api.tevrin.benfielder.com` (production: `https://api.tevrin.dev`; unset, the
   workflow uses those same §9.5 URLs). Run Deploy for `preview`. It deploys `api`, `auth`, `web`, then `consumer-api`,
   checks `consumer-api` has a public domain, and runs `smoke-consumer.sh` (health, and `GET /v1/workflows` without a
   token is 401 with `WWW-Authenticate: Bearer`).
6. **Quick start (optional, preview only).** To also run §3.7's quick start on every preview deploy (token → discover
   → start a run → read it), register a smoke app on preview (Apps page) owned by an account with an LLM key, give it
   access to a small seeded pack, and set in the `preview` GitHub environment: secrets `SMOKE_CONSUMER_CLIENT_ID` and
   `SMOKE_CONSUMER_CLIENT_SECRET`, variable `SMOKE_CONSUMER_SLUG` (optional: `SMOKE_CONSUMER_PIPELINE`,
   `SMOKE_CONSUMER_INPUTS` as a JSON object). Each deploy then starts one real run with the owner's keys. Unset, only the
   basic checks run. Locally: the same `SMOKE_CONSUMER_*` variables plus `SMOKE_CONSUMER_AUTH_URL` (header of
   `smoke-consumer.sh`).
7. **Record it.** Mark the domain active in the DNS table (step 8).

To pause it, set `CONSUMER_ENABLED` to `false`: the next drift check then plans deleting `consumer-api` and stops the
deploy, so also remove the service by hand if it should go.

### 7a. GitLab against the Railway URL (FR-130)

GitLab has no manifest flow, so register an OAuth application yourself, once per environment (the redirect URI is
per environment):

- **Where:** on gitlab.com (User or Group settings → Applications), or on the self-managed instance (Admin area →
  Applications, or a group's Applications).
- **Redirect URI:** `https://<web-domain>/api/auth/gitlab/callback`, where `<web-domain>` is that environment's `web`
  domain (`App__PublicBaseUrl` + `/api/auth/gitlab/callback`). Admin → Integrations → Git hosts shows the exact URL and
  the scopes to tick (SPEC §4.19).
- **Then either** add the instance in Admin → Integrations → Git hosts (stored encrypted in the DB), **or** set
  `GitLab__Instances__0__Name`, `__BaseUrl` (empty = gitlab.com), `__ClientId` and the `__ClientSecret` secret in
  Railway for `api` ([variables.md](variables.md); all are in `operatorSetApiVariables`). Config-defined instances
  override a DB-registered instance with the same host and are validated at start-up, so a bad value stops `api`.
- **Private-network GitLab hosts are refused on Railway.** `GitLab__AllowPrivateNetworks=false` (literal in
  `railway.ts`, SPEC §8): a host resolving to 10/8, 172.16/12, 192.168/16, fc00::/7 or `*.railway.internal` is
  rejected, because those addresses are Tevrin's own services. Loopback, link-local and metadata addresses are refused
  everywhere. A self-managed GitLab used from Railway must be reachable on a public address.
- **Bitbucket Cloud (M28):** the same pattern with callback `https://<web-domain>/api/auth/bitbucket/callback` and
  `Bitbucket__OAuth__ClientId` / the `Bitbucket__OAuth__ClientSecret` secret.

## Deploys and the smoke test

`.github/workflows/deploy.yml` (FR-110) runs these steps for each environment through the reusable `.github/workflows/deploy-environment.yml` (FR-438), using that environment's project token:

1. `railway config plan --detailed-exit-code`: any drift stops the deploy (CI never applies).
2. `railway up --service api --environment <env> --ci`, then poll `railway deployment list --service api --json` for
   the deployment that upload created until it is `SUCCESS` (pre-deploy migration and `/api/health/ready` passed).
   `FAILED`, `CRASHED`, `REMOVED` or `SKIPPED`, or 15 minutes without success, fails the run and names a failed
   migration as the likely cause.
3. The same for `web` (healthcheck `/healthz`, 10 minutes), only after `api` is live.
4. `railway domain list` and `railway tcp-proxy list` for `api` (read-only): any domain or TCP proxy fails the run
   (FR-111, the API must not be public).
5. `deploy/scripts/smoke-remote.sh "$RAILWAY_WEB_URL" "<auth origin>"` (the sign-in goes through auth's pages, FR-540)

`AUTH_ENABLED` must be `true` (step 8, FR-540); otherwise the deploy stops before step 1 and nothing is uploaded. Then
(FR-478): the drift check expects `auth`; `auth` deploys between `api` and `web` (`/health/ready`, 10 minutes);
`railway domain list --service auth` must show at least one domain; and `deploy/scripts/smoke-auth.sh` fetches
`https://auth.<domain>/.well-known/openid-configuration` and requires `issuer` to be exactly
`https://auth.tevrin.benfielder.com/` (preview) or `https://auth.tevrin.dev/` (production), plus `/health/*` and the
JWKS.

With `CONSUMER_ENABLED=true` (step 10), also (FR-501): the drift check expects `consumer-api`; it deploys last, after
`web` (`/health/ready`, 10 minutes); `railway domain list --service consumer-api` must show at least one domain; and
`deploy/scripts/smoke-consumer.sh` checks `RAILWAY_CONSUMER_URL` (default `https://api.tevrin.benfielder.com` /
`https://api.tevrin.dev`): `/health/*`, and `GET /v1/workflows` without a token is 401 with `WWW-Authenticate: Bearer`.
On preview, with the `SMOKE_CONSUMER_*` settings, it also runs §3.7's quick start (step 10, item 6). Without
`CONSUMER_ENABLED`, the job summary warns that `consumer-api` was skipped.

`railway up --ci` itself only streams the build log and exits once the image is built, so step 2's wait is what
catches a failed migration or healthcheck. When a deployment fails, the previous deployment of that service keeps
serving (FR-109). After a timeout, the deployment may still go live later: check Railway before re-running.

A `workflow_run` for a commit older than the newest main commit with green CI is skipped with a notice, so CI runs that
finish out of order never roll `preview` back.

Smoke test by hand:

```bash
deploy/scripts/smoke-remote.sh https://<web-domain> https://<auth-domain>             # read-only checks (+ auth page CSP)
SMOKE_EMAIL=… SMOKE_PASSWORD=… deploy/scripts/smoke-remote.sh https://<web-domain> https://<auth-domain>  # + sign-in through auth
API_PUBLIC_URL=https://<suspected-api-url> deploy/scripts/smoke-remote.sh https://<web-domain>  # assert not served
```

It retries for up to 3 minutes (`SMOKE_TIMEOUT`), prints PASS, FAIL or SKIP per check, and exits 1 naming the failed
checks. A wrong smoke password fails at once (no retries, so no lockout).

## Backups

Two things hold state, and you need **both** to recover:

- **Postgres:** all application data. Turn on the Daily and Weekly schedules (`postgres` → Backups). Daily backups are
  kept for 6 days and weekly ones for 27. For an off-platform copy, use
  `pg_dump "$DATABASE_PUBLIC_URL"` through a temporary TCP proxy. Remove the proxy afterwards.
- **The `api-data` volume (`/data`):**
  - `/data/keys` is the **Data Protection key ring**. It encrypts the secrets stored in the database: the registered
    GitHub App's client secret and private key, users' LLM keys, and Vercel and GitHub tokens. **If you lose
    `/data/keys`, those values can't be decrypted**, even from a perfect database backup. Users must re-enter their
    keys, and the GitHub App must be re-registered.
  - `/data/workspaces` holds Git working copies, which can be cloned again.

  Turn on the Daily and Weekly schedules on `api`'s volume (`api` → Backups). A manual backup is limited to 50% of the
  volume's size (2.5 GB of the 5 GB volume).

Restore Postgres and `/data` from the **same point in time**. Restoring a volume backup in Railway mounts a new volume
and keeps the old one unmounted; click **Deploy** to finish. Never delete the old volume until the app is verified.

## Rollback

Migrations are **forward-only**. The pre-deploy bundle applies new migrations and never reverts them.

1. **Bad release, same schema** (the usual case): in `web` or `api` → Deployments, open a previous successful deployment →
   **Rollback**. Railway reuses the old image and its variables, with no rebuild. Old images are kept for 72 h on Hobby
   and 120 h on Pro. After that, **Redeploy** rebuilds from that deployment's source. Roll back `web` and `api`
   together if both changed.
2. **The bad release included a migration:** an older `api` usually runs fine on a newer schema when the migration was
   additive (rule: API changes are additive). Its pre-deploy step finds nothing to apply, because EF bundles never
   downgrade. Roll back `api` only if the old code tolerates the new schema. Otherwise ship a fix forward.
3. **The schema or data is broken:** restore the Postgres backup (and `/data` from the same time), then roll back to a
   deployment that matches that schema.
4. **Failed migration:** the deploy is marked failed and the previous deployment keeps serving with
   `/api/health/ready` at 200. Fix the migration in a new commit. Never edit a committed migration.

Each rollback is a deployment, so run `deploy/scripts/smoke-remote.sh` afterwards.

## Costs and limits to watch

| Item | Note |
| --- | --- |
| Plan | Hobby is $5/month including $5 of usage; Pro is $20/month. Two environments double the usage |
| Usage | Each environment runs 3 always-on containers (web, api, postgres). RAM ($10/GB/month) dominates: .NET + Next.js + Postgres use roughly 0.6–1 GB per environment. Set usage limits and alerts (Workspace → Usage) |
| Volumes | $0.15/GB/month. `api-data` is 5 GB, the Hobby plan's size (Pro self-serves up to 1 TB). Watch the size: Data Protection keys are small, but `/data/workspaces` (Git working copies) can fill it |
| Backups | Billed as volume storage |
| Egress | $0.05/GB. LLM calls, Git clones and issue-tracker imports count. Keep Postgres private (no TCP proxy). 0.5.0 issue imports call `*.atlassian.net` (Jira site check only), `api.atlassian.com`, `api.linear.app`, plus the GitHub and GitLab hosts already used; Railway doesn't restrict egress, so nothing to open |
| Downtime on deploy | A service with a volume can't overlap deployments, so each `api` deploy has a short gap. SignalR clients reconnect. `web` deploys have no gap |
| Replicas | `api` must stay at 1 (volume, and the 0.1.0 job leases assume one worker). `web` can scale later |
| Image retention | Rollback without a rebuild only within 72 h (Hobby) or 120 h (Pro) |
| `auth` (1.0.0) | One more always-on container per environment once turned on (step 8): a small .NET host, roughly 0.15–0.3 GB RAM, no volume. Decide the plan first (SPEC Q8) |
| `consumer-api` (1.0.0) | Another, once turned on (step 10): a similar .NET host with the official packs loaded, no volume. The optional preview quick-start smoke starts one real run per deploy (the smoke app owner's LLM keys) |
| Region | Choose one region for all three services (latency: §8 p95 < 500 ms for the project list) |

## Troubleshooting

| Symptom | Check |
| --- | --- |
| `railway config plan` says "requires Railway CLI 5.42.1 or newer" on Windows | `railway/iac` can't execute the npm shim. Set `$env:_` to `railway.exe` in PowerShell (step 2) |
| `api` deploy fails in pre-deploy | Deploy logs show the bundle error. `ConnectionStrings__Tevrin` should resolve: postgres running, and `PG*` references spelt with the service name `postgres` |
| `api` healthcheck fails (503) | DB unreachable, or migrations pending. `railway logs --service api` |
| `api` exits at start with an `App:PublicBaseUrl` validation error | `App__PublicBaseUrl` isn't set in this environment, or isn't an absolute `http(s)://` URL (step 3). It must be `https://` and the environment's custom domain: an `http://` value starts but breaks OAuth callbacks and links |
| `/api/...` returns 502 `UPSTREAM_ERROR` | `web` can't reach `api.railway.internal:8080`: `api` down, or `BACKEND_URL` wrong. Kestrel listens on IPv4 and IPv6, so legacy IPv6-only private networks work |
| Cookies not `Secure`, or the live WebSocket refused (403) | `TRUST_EDGE_FORWARDED=true` missing on `web`, or `ForwardedHeaders__ForwardLimit` not 2 on `api` |
| Every user shares one login rate-limit bucket | `ForwardedHeaders__ForwardLimit` is not 2 |
| `railway config apply` fails: `Apply finished with status failed; failed changes: change ×N` | One rejected change fails the whole batch. Run `railway config apply --json --yes` and read `applyResult.diagnostics`. Seen: "Max size of 500 MB on current plan" for the `api-data` volume on the Free plan. `sizeMB` must fit the plan: 5000 needs Hobby |
| GitLab instance refused ("private network") or `api` won't start after setting `GitLab__Instances__*` | Railway refuses GitLab hosts on private addresses (`GitLab__AllowPrivateNetworks=false`, SPEC §8). Use a publicly reachable host. A start-up validation error names the bad `GitLab:Instances:<n>` key: fix or unset it |
| Plan warns `variables.ignore pattern "<name>" matches no variable` | Expected and harmless: that operator-set variable isn't set in this environment yet |
| `consumer-api` deploy fails; its log says "The consumer API won't start: Auth:Issuer …" | `Auth__Issuer` or `Auth__ConsumerAudience` is missing on `consumer-api`, or is `http` (step 10). The log names the setting, never its value |
| Quick-start smoke: token 200 but `/v1/workflows` 401 | `Auth__Issuer` / `Auth__ConsumerAudience` on `consumer-api` differ from auth's (a missing trailing slash counts), or the discovery document is unreachable from `consumer-api` (leave `Auth__MetadataAddress` unset) |
| Plan wants to delete a variable (CI: "Railway config drift") | It exists in Railway but not in `railway.ts`. Add its name to `operatorSetApiVariables` (`variables.ignore`) in `railway.ts`, then plan again. Never apply a plan that deletes secrets, and don't pass `--confirm-destructive` |
| Deploy fails "api is publicly reachable" | `api` has a service domain, custom domain or TCP proxy. Remove it in `api` → Settings → Networking |
| Deploy fails waiting for `api` (`FAILED`) | Usually the pre-deploy migration: `railway logs <deployment-id> --service api --environment <env> --deployment` |
| Deploy step runs until the job times out; build log ends with "no changes detected in watch paths, build will skip" | A service has `watchPatterns`, so Railway skipped the build and `railway up --ci` never exited. The services have none (deploys are explicit). To clear patterns set in the dashboard, apply `watchPatterns: []` once: omitting the field doesn't clear them. `deploy.yml` caps `railway up` at 1200 s and then reports the deployment status (`SKIPPED`) |
| Plan wants to replace postgres | The image differs from `postgres-ssl:18`. Stop and reconcile. Never accept a database destroy |
| Postgres logs "This image runs PostgreSQL 17 but the data directory holds major version 18"; the API times out connecting | The image was changed after Railway created the database. Railway always provisions from its template default (18) and applies a pinned image only afterwards. Keep the pin at the version Railway creates (18). Never change a database's major version through the image tag: use Railway's major-version upgrade |
| Plan wants to change or destroy volume `api-data` | `region` is unset in `railway.ts`. Railway assigns one (`iad`). Declare `region: 'iad'`. Don't accept a destructive volume change |
| Plan wants to change `builder` from RAILPACK to DOCKERFILE after apply | `build.dockerfilePath: 'Dockerfile'` is missing next to `builder: 'DOCKERFILE'` in `railway.ts` |
| Plan shows a restart-policy change every time | The policy is declared in `railway.ts`. Remove it: Railway's default (ON_FAILURE, 10) is stored as null |
