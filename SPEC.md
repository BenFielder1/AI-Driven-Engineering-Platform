# Tevrin — Specification (1.1.0)

2026-12-16 · Ben Fielder · **1.1.0**, built on 1.0.0. Earlier versions: [`docs/0.1.0/SPEC.md`](docs/0.1.0/SPEC.md) … [`docs/1.0.0/SPEC.md`](docs/1.0.0/SPEC.md). Stack: [`STACK.md`](STACK.md). Sources:
- Ben's brief (2026-12-16). §12.2 maps every point in it to requirements.
- Two interview rounds on 2026-12-16 (D-1.1.0-1 to D-1.1.0-8).
- What 1.0.0 left for 1.1.0: D-1.0.0-45, -89, -101, -103, -104, -105 and -117, and its open questions Q7, Q11, Q12, Q16 and Q17.
- Research on 2026-12-16: LLM models and APIs (§8.1), MCP and agent skills (§8.2), agent context and parallel steps (§8.3), marketplaces and modern app UI (§8.4). A survey of the code (§9.2).

> **How this spec relates to 0.1.0–1.0.0.** 1.1.0 is an increment on 1.0.0. **Everything in the earlier specs stays in force unless this document amends it** (§3.0). Requirements continue from **FR-576**, domain rules from **§4.128**, decisions use **`D-1.1.0-n`**, and milestones continue from **M118**. Earlier tests stay green unless an amendment changes what they assert. When one does, update the test and name the amendment in it.

**Words used here** (1.0.0's words still apply)

| Word | Meaning |
| --- | --- |
| **Project copy** | An engine project's own editable copy of a pack it was created from |
| **Origin** | The official or marketplace pack that a project copy or an installed pack came from |
| **Reuse policy** | What a publisher lets other users do with their pack in engine projects: `none`, `use`, `edit` or `edit_and_publish` (§4.131) |
| **Built-in** | A named check or handler still written in C#. It lives in `Tevrin.Packs` |
| **Step pack** | The part of the spec and plan an execution agent is given for one step (§4.135) |
| **Continuation** | A fresh agent conversation that carries on a step from its edits and a short hand-off note (§4.136) |
| **MCP server (tool source)** | A remote server whose tools a pack's agents may call |
| **Tevrin MCP server** | The server Tevrin hosts for developers' coding agents (§4.144) |
| **Workflow contract** | What a Build project's agents are told about a linked workflow (§4.145) |

## 1. Overview

1.0.0 made the engine a product. 1.1.0 makes it smaller inside and more open outside:

1. **A smaller codebase.** Build projects keep their state in one place. All official packs live in one project, `Tevrin.Packs`, mostly as data. Fifty migrations become one baseline.
2. **Packs you can change.** An engine project made from an official pack can be edited in the pack builder. Publishers choose how far others may reuse their packs.
3. **More models, chosen per agent.** Gemini, Grok, Mistral and OpenRouter join Anthropic and OpenAI. Any agent can use a different provider. Everything else uses the project's default.
4. **Cheaper, steadier execution in Tevrin Build.** Prompt caching, smaller context, edits that survive a limit, and independent steps in parallel when the Owner turns it on.
5. **A stack recommendation** in place of "no stack".
6. **Run controls:** approval dial, budgets, pause, take over, retry and rerun.
7. **MCP both ways.** Agents can call tools on remote MCP servers. Developers' coding agents can connect to Tevrin's own MCP server and integration skill.
8. **Build and Engine joined.** A Build project can be linked to a developer app, so its agents build against the real workflow.
9. **Sign in with Tevrin** for developer apps, and fuller client management.
10. **A calmer app.** Softer shapes, collapsible navigation, a proper Settings area and publisher pages.

Success means:
- No `Tevrin.Pack.*` project exists, and adding a sixth official pack needs no new .NET project.
- The SDLC characterisation snapshots still match after the state store change (PR 4), with no snapshot edited.
- A user creates an engine project from the careers pack, changes an agent's prompt, and runs it. The official pack and every other project are unchanged, and the copy can't be published.
- One Build project runs its planner on one provider and its code generator on another. An agent with no choice of its own always uses the default, including refinement.
- On the benchmark of FR-639, an execution step's **uncached** input tokens (cache writes included, D-1.1.0-58) fall by at least 60% against 1.0.0, and at least 90% of steps finish without a failed attempt caused by the tool limit.
- No code supplied by a user or an MCP server ever runs on Tevrin.
- A coding agent given only the integration skill and the Tevrin MCP server connects a sample app to a workflow.
- A user who isn't an admin sees no system role anywhere.
- Every §4 worked example is a unit test.

**In scope:** §3.1 to §3.11.

**Out of scope:**
- **Moving execution, review and release logic into engine constructs,** and replacing `state_transitions` (D-1.1.0-1). Both would need the snapshots re-recorded.
- **Local (stdio) MCP servers, MCP sampling, roots, elicitation and tasks.** They run code, or aren't needed.
- **OAuth sign-in to a third party's MCP server.** 1.1.0 supports no sign-in and a secret header (Q1).
- **Approving gates through the Tevrin MCP server.** An agent must not approve its own run (D-1.1.0-5).
- **Meta's Muse API** (D-1.1.0-4). Its terms forbid sharing a key with a third party without written permission.
- **Azure OpenAI, Bedrock, DeepSeek direct, Groq, Cohere, Kimi, Qwen and GLM direct** (§8.1). OpenRouter and Mistral reach several of them.
- **Running a step's code or tests on Tevrin.** The build check stays on the host's CI.
- **Billing, reviews, ratings, followers and download rankings.**
- **Publisher pages or marketplace listings without sign-in** (D-1.1.0-8). Changing an account's email address.
- **Calling the consumer API with a user's token.** "Sign in with Tevrin" gives an app a user's identity only (§4.143).
- **mTLS and DPoP.** Consolidating the Git host UI and API, and moving persistence to its own project (1.0.0 Q7), stay candidates.

## 2. Users and permissions

System roles (User, Admin) and project roles (Viewer, Contributor, Owner) are unchanged. The **system role is shown only to admins** (FR-595).

| Action | Who | Unauthorised |
| --- | --- | --- |
| Edit own profile, picture, preferences, notification rules and personal channels | The signed-in user, browser session | 401 `UNAUTHENTICATED`; 403 `FORBIDDEN` with a PAT |
| Change or set a password | The user, on `auth`, after signing in again | the sign-in page |
| Choose the default model and each Build agent's model | Owner | 403 `FORBIDDEN` |
| Choose a pack agent's model | Contributor and up (it is part of the pack) | 403 `FORBIDDEN` |
| Turn on parallel steps; change the step tool limit | Owner of the Build project | 403 `FORBIDDEN` |
| Edit a project copy | Contributor and up, when the origin's reuse policy allows it (§4.131) | 403 `PACK_REUSE_NOT_ALLOWED` |
| Publish a project copy | Owner, only when the policy is `edit_and_publish` | 409 `PACK_NOT_PUBLISHABLE` |
| Discard a copy's changes and follow the official pack again | Owner (it removes the copy's secrets) | 403 `FORBIDDEN` |
| Set the reuse policy | Owner of the pack's engine project | 403 `FORBIDDEN` |
| Install a marketplace pack into an engine project | Any user who may see the listing (1.0.0 §4.108) and whose policy isn't `none` | 404 `NOT_FOUND`; 403 `PACK_REUSE_NOT_ALLOWED` |
| Add an MCP server, refresh or allow its tools | Contributor; setting its secret: Owner | 403 `FORBIDDEN` |
| Set the approval mode and budget of a run; pause, resume; decide, take over or continue past a budget | Owner | 403 `FORBIDDEN` |
| Retry a failed stage; rerun with the same inputs | Contributor and up | 403 `FORBIDDEN` |
| Open a publisher page | Any signed-in user, when the page is on | 404 `NOT_FOUND` |
| Edit a publisher page | Its user | 404 `NOT_FOUND` |
| Hide a publisher page, or force a new handle | Admin, audited | 403 `FORBIDDEN` |
| Consent to an app; see and remove connected apps | The signed-in user | the sign-in page |
| Read, change or delete a client registration (RFC 7592) | Holder of that client's registration access token | 401 `invalid_token` |
| Tevrin MCP docs tools | Anyone | — |
| Tevrin MCP account tools | A user's token for the MCP audience (§4.144). They act only on that user's apps | 401; 403 `insufficient_scope` |
| Link a developer app to a Build project | A user who is Owner of the project **and** owner of the app | 404 `NOT_FOUND` |
| Send an app's credentials to a deployment host | The same user, browser session, after confirming | 403 `FORBIDDEN` |

The 1.0.0 rules on what publishers and consumers may read of each other stay. A pack used under `use` hides its prompts, tool addresses and schemas from the user, as it does from a consumer app.

## 3. Functional requirements

### 3.0 Amended earlier requirements

| Earlier | What changes | Where |
| --- | --- | --- |
| CLAUDE.md rule 5 (never edit a committed migration) | One exception: the 1.1.0 baseline replaces every migration up to 1.0.0 | FR-577, §4.128 |
| 1.0.0 FR-433 (one project per pack, `Tevrin.Packs.Hosting`), 0.7.0 `Tevrin.Pack.Sdlc`, and the architecture rule "no pack references another pack" | One project, `Tevrin.Packs`. The rule is checked by folder and namespace instead | FR-579–FR-581 |
| 1.0.0 §4.121 parity rule, D-1.0.0-58 and Q12 | Parity is relaxed: same decisions and values, but wording and order may change | FR-621, §4.130 |
| 1.0.0 D-1.0.0-49 (no template language) | A template rule renders documents | FR-618, §4.129 |
| 1.0.0 FR-451 (official pack projects have no builder pages) and `PROJECT_KIND_MISMATCH` on `/pack/*` | They have the builder, through a project copy | FR-624 |
| 1.0.0 §4.105 (a user pack's pipeline id can't equal an official one) | A project copy keeps its origin's pipeline ids, resolved inside the project only | FR-624 |
| 1.0.0 D-1.0.0-44 (no marketplace packs in engine projects) | Allowed as far as the publisher's reuse policy says | FR-662–FR-665 |
| 1.0.0 out of scope "MCP servers as tools" | Remote MCP servers are a second kind of tool source | FR-657–FR-661 |
| 0.1.0 FR-22 (a default model per agent from configuration) and 0.8.0 stack analyst default | No agent has a model of its own unless a user chose one | FR-606 |
| 0.2.0 FR-79 (one provider per project) | One connection per provider per project | FR-607 |
| 0.2.0 FR-71 (25 tool calls, 400 KB, 28 turns) and 0.1.0 FR-31, FR-33 (the code generator gets the whole spec and plan, returns complete files, and retries from nothing) | Larger, configurable limits; a step pack; edits are made through tools and kept | FR-628–FR-634 |
| 0.1.0 FR-31 (one execution step at a time) | Up to three when turned on | FR-636 |
| 0.4.0 FR-114 "No stack (general)" | Replaced by "Recommend a stack" for new projects. Existing general projects are unchanged | FR-641 |
| 0.1.0 `/api/projects/{id}/gates`, `/api/projects/{id}/runs` | **Breaking:** removed for the engine's routes | FR-611, FR-612 |
| 1.0.0 FR-530, D-1.0.0-73 (code flow for `tevrin-web` only, no refresh tokens) | Open to developer apps and registered coding agents | FR-669–FR-671 |
| 1.0.0 FR-474 (registration profile) | Adds redirect URIs, key-pair authentication and RFC 7592 | FR-673, FR-674 |
| 1.0.0 FR-489 (the consumer host serves only `/v1`) | It also serves `/mcp` and `/mcp/docs` | FR-678, FR-679 |
| 0.6.0 FR-205, FR-206 and 1.0.0 FR-554, FR-564 (shape, shell) | Larger radii, collapsible groups | FR-583, FR-584 |
| 1.0.0 nav "Connections", `/connections`, `/account` | They move under `/settings`, with redirects | FR-586 |
| 1.0.0 §3.15 "Waiting for you" covers gates only | It also covers pending inputs | FR-651 |

### 3.1 Foundations (PR 1: M118–M120)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-576 | **Start 1.1.0.** The three version sources say `1.1.0`, the changelog entry has `date: null`, and CLAUDE.md and STACK.md say the version is being built | docs + backend + frontend |
| FR-577 | **One baseline migration.** The migrations up to 1.0.0 are replaced by one, under the rules of §4.128. A database on 1.0.0 is untouched, an empty one gets the full schema, and an older one is refused with a clear message | data |
| FR-578 | **Proof of the baseline.** A one-off CI job builds one database with the 1.0.0 migrations and one with the baseline, and compares `pg_dump --schema-only` output and every row the old migrations inserted. They must be equal. `check-migrations-renamed.sh` and its test are removed, and the committed-migration hook allows this change only | data + CI |
| FR-579 | **One packs project.** `Tevrin.Packs` holds the five official packs, each in its own folder `Packs/<pack>/` (definitions, schemas, prompts, rules, and any built-ins), plus what `Tevrin.Packs.Hosting` did. The loader finds packs by folder, so a new pack is a new folder. `Tevrin.Pack.{Coach,Careers,Studio,Forecasting,Markets}` and `Tevrin.Packs.Hosting` are deleted | backend |
| FR-580 | **One packs test project.** `Tevrin.Packs.Tests` replaces the five pack test projects, with one folder per pack. Every existing test moves with its assertions unchanged. A shared test loads every pack folder and checks its definition, schemas and rule examples, so a new pack is covered without new code | backend + CI |
| FR-581 | **The SDLC pack joins the SDLC code.** `Tevrin.Pack.Sdlc` is deleted. Its definition and constants move to `Tevrin.Domain/Sdlc/`. The generic `notification` job type moves to the engine. The market data interfaces move to `Tevrin.Packs`, or to the engine if `Tevrin.Infrastructure` would otherwise reference packs | backend |
| FR-582 | **Proof of no behaviour change.** After PR 1, `api.json`, `consumer-api.json`, every definition hash, every characterisation snapshot and every golden file are unchanged. Architecture tests check: no project named `Tevrin.Pack.*`; no pack folder uses another pack's namespace; no engine project references `Tevrin.Packs`; `Tevrin.Packs` references no product project | backend + CI |

**FR-576–FR-582 acceptance**
- Given each row of §4.128's table, then the migration bundle behaves as listed (FR-577).
- Given a column default changed by hand in the baseline, then the comparison job fails and names the table (FR-578).
- Given the solution after PR 1, then `Tevrin.slnx`, the Dockerfile and `ci.yml` name no `Tevrin.Pack.*` project (FR-579, FR-580).
- Given a test-only folder `Packs/sample/` with a definition and a prompt, when the registry loads, then `sample` is registered with no other code change (FR-579).
- Given PR 1's head, then `check-version.sh`, `check-generated.sh`, `check-snapshots-frozen.sh` and the hash tests pass with nothing re-recorded (FR-576, FR-581, FR-582).

### 3.2 Settings, navigation and look (PR 2: M121–M123)

Agents load `agent-app-ui` and `ai-brand-direction`.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-583 | **Softer shapes.** The base radius goes from 8 to 10 px, with the scale of §7.2. Surfaces on the page keep hairline borders and no shadow; only floating layers (menus, dialogs, toasts) have one. Tables get a rounded container with square rows. Status badges and avatars stay round. The `auth` pages and marketing site use the same tokens. Colours, type and the one indigo signal are unchanged | frontend + backend |
| FR-584 | **Collapsible app navigation.** Sidebar groups open and close under §7.3: Workspace, Lifecycle, Build project, Engine project, Pack builder, Settings and Admin. The group holding the current page is always open when the page loads. State is remembered per browser without a flash on load. The command palette still reaches every page | frontend |
| FR-585 | **Marketing navigation.** The header groups pages into **Product** (Engine, Build, Packs, Marketplace), **Developers** and **Resources** (How it works, Integrations, Security, FAQ, Changelog, Docs), with Pricing as a plain link. Each item in a panel has a one-line description. Below `lg`, a sheet shows the same groups as accordions with Sign in and Get started always visible. The `/` bundle budget still holds | frontend |
| FR-586 | **Settings area.** `/settings` has its own navigation: **Account** (Profile, Security, Appearance), **Notifications**, **Connections**, **API tokens** and **Publisher page** (from PR 8). Old addresses redirect (§7.1), keeping their query, so the new project wizard's return to Connections still works. Connections leaves the sidebar's Workspace group | frontend |
| FR-587 | **Profile.** The user edits their display name (1–80 characters after trimming, no control characters). Email is read-only with its verification state. The commit credit choice is here | backend + frontend |
| FR-588 | **Password.** Security links to `/account/password` on `auth`, so no password reaches the web domain. A user with a password gives the current one; a user who signs in through a Git host can set a first one. Both must have signed in within 10 minutes. On success every other session and refresh token of the user ends, an audit event is written, and an email is sent if SMTP is configured | backend + frontend |
| FR-589 | **Profile picture.** Upload JPEG, PNG or WebP up to 2 MB and 4096 × 4096 px. The server checks the real type, applies the orientation, crops to a square, re-encodes to 256 × 256 WebP and drops all metadata. Animated images, SVG and anything that doesn't decode are `AVATAR_INVALID`. Pictures are stored in the database behind an interface, and served from a content-hash address with `nosniff` and long caching. With none, initials are shown | backend + frontend + data |
| FR-590 | **Appearance and preferences.** Theme (light, dark, system) is set in Settings → Appearance and leaves the user menu. Theme and timeline verbosity are stored per user and follow them between browsers. The public pages keep their own theme control | backend + frontend + data |
| FR-591 | **Notification rules.** Settings → Notifications shows events by channel, grouped (Waiting for you, Runs, Releases and deployments, Connections and account), with the defaults of §4.142. It replaces the mute list, whose choices are kept. It links to each project's own channel settings, which are unchanged | backend + frontend + data |
| FR-592 | **Personal channels.** A user may add up to 5 general channels (email, Slack, Teams or webhook) that receive the events they choose from every project they belong to. Addresses follow the same checks and secret storage as project channels. A test button sends one message. One event never reaches the same address twice, even when a project channel also has it (§4.142) | backend + frontend + data |
| FR-593 | **Connections page.** Every section is one card in the same layout: LLM providers, Source control, Deployment platforms, Databases, Issue trackers. **Source control is a single card** with GitHub, GitLab and Bitbucket as rows. Every provider row shows its icon, name, connections and one action | frontend |
| FR-594 | **One icon set.** The app and the marketing site share one set of provider icons as inline SVG, from official brand sources. The six drawn lookalikes (Vercel, Netlify, Cloudflare, Render, Railway, Supabase) are replaced. GitHub's mark appears wherever GitHub is named on the Connections and Integrations pages. Bitbucket, every LLM provider, Slack and Teams get theirs where the owner's terms allow it, or a neutral icon where they don't. Marks work in both themes | frontend |
| FR-595 | **System role hidden.** Only an admin sees a system role, and only on admin pages and their own profile. It leaves the user menu. "Admin (not a member)" appears only to that admin | frontend |
| FR-596 | **No Ollama on the marketing site.** Integrations, FAQ, product pages and the changelog don't mention it. The app offers Ollama only where the instance enables it. The docs describe it as a local development option | frontend + docs |
| FR-597 | **UI skill.** `.claude/skills/tevrin-app-ui` records the shape scale, navigation, settings and icon rules with a review checklist, for agents building later PRs | docs |

**FR-583–FR-597 acceptance**
- Given the token tests, then they assert §7.2's scale in the app, `auth.css` and the marketing site, and the contrast and axe checks pass in both themes (FR-583).
- Given the Admin group closed, when an admin opens `/admin/users` directly, then the group is open on first paint and exactly one link has `aria-current="page"` (FR-584).
- Given a keyboard user in the marketing header, then Enter opens Product, Escape closes it and returns focus to its button (FR-585).
- Given `/connections?return=/build/new`, then it redirects to `/settings/connections?return=/build/new` (FR-586).
- Given a name of 81 characters or only spaces, then 400 `VALIDATION` (FR-587).
- Given a user with two sessions, when they change their password in one, then the other gets 401 on its next request. Given a sign-in 11 minutes old, then they are asked to sign in again first (FR-588).
- Given a file named `me.png` holding SVG, or a 5000 px image, then `AVATAR_INVALID` and nothing is stored. Given a JPEG with GPS data, then the served picture has no metadata (FR-589).
- Given dark chosen in one browser, when the user signs in on another, then it opens dark, and the user menu has no theme control (FR-590).
- Given each row of §4.142's examples, then the deliveries are as listed (FR-591, FR-592).
- Given the Connections page, then Source control is one card with three rows, each with its icon (FR-593, FR-594).
- Given a user who isn't an admin, then no page they can open contains the text "Role: User" or "System role" (FR-595).
- Given the built marketing pages, then a test finds no "Ollama" in them (FR-596).
- Given `.claude/skills/tevrin-app-ui/SKILL.md`, then its radius values equal the token file's (FR-597).

### 3.3 Models and providers (PR 3: M124–M126)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-598 | **Provider layer.** Providers are `anthropic`, `openai`, `gemini`, `xai`, `mistral` and `openrouter`, plus `ollama` and `fake` where enabled. Each adapter sits behind the existing `ILlmProvider` contracts and supports streaming, tool calls, a forced final answer, usage with cached tokens, and cancellation. A provider's reasoning items are passed back unchanged within a tool loop when its API needs them. One contract test suite runs against every adapter on recorded responses; no test calls a real API | backend |
| FR-599 | **OpenAI on the Responses API.** The OpenAI adapter moves from Chat Completions to `/v1/responses`, because current models restrict tool calling on the older API. Responses aren't stored at OpenAI (`store: false`) | backend |
| FR-600 | **Gemini.** A native adapter for the Gemini API with a Google AI Studio key, sent in the `x-goog-api-key` header and never in the URL | backend |
| FR-601 | **Grok, Mistral and OpenRouter.** Grok uses the Responses wire format. Mistral and OpenRouter use the Chat Completions format. Base addresses are fixed per provider. OpenRouter requests ask only for endpoints that support every parameter sent | backend |
| FR-602 | **Model catalog.** The catalog holds §4.133's models with context and output limits, prices (input, cached input, cache write, output, and any long-prompt tier) and a retirement date where one is known. The build re-checks every value against the provider's own pages and records the date. A model with no price shows "cost unknown", never 0 | backend |
| FR-603 | **Keeping models current.** `GET /api/me/connections/llm/{id}/models` returns the models a key can use: catalog models first, then others by id. It is cached for an hour. Pickers offer it with search, which OpenRouter needs. A model retiring within 30 days, or already retired, is flagged in pickers, project settings and the pack builder. Tevrin never switches a model by itself. A scheduled GitHub workflow compares the catalog with the providers' lists weekly and opens an issue when they differ | backend + frontend + CI |
| FR-604 | **Prompt caching.** Every adapter lays out its request under §4.134, so the stable part comes first and repeats are read from the provider's cache. Anthropic requests set cache markers; OpenAI and Grok set a stable cache key; the others rely on automatic caching | backend |
| FR-605 | **Usage and cost.** Each agent run stores uncached input, cached input, cache-write and output tokens, and its cost under §4.134. Run pages show the split and the cached share. Token budgets count every token, as today | backend + frontend + data |
| FR-606 | **One default.** Each project has a default provider, connection and model. **Every agent uses it unless a user chose another for that agent.** The configured per-agent defaults are removed, so refinement, tracker import and stack agents follow the project. The migration deletes stored per-agent choices that equal the old configured value, and the upgrade page says so | backend + data |
| FR-607 | **A model per Build agent, from any provider.** In a Build project's LLM settings and in the wizard's advanced section, each agent has **Use project default** or a provider and model. Only providers the Owner has a valid key for are offered, with a link to add one. The project binds one connection per provider. Resolution is §4.132 | backend + frontend + data |
| FR-608 | **Engine project LLM settings** show the default provider, connection and model, and the connections for any other provider its agents use. The per-agent list of Build agents is gone | frontend + backend |
| FR-609 | **A model per pack agent.** The agent editor has an **LLM** field: project default, or a provider and model. The choice is part of the pack. It is written to the snapshot and definition only when set, so existing hashes don't change. Validator, veto and branch agents follow their own agent's choice. The free-text model field is removed, and saved values are matched to a provider by the catalog or kept with a warning | backend + frontend + data |
| FR-610 | **Checked before a run starts.** A start is refused with 409 `PROVIDER_NOT_CONFIGURED` naming the agents and providers with no usable connection, or `MODEL_UNAVAILABLE` naming a model past its retirement date. App runs and installed packs fall back as §4.132 says | backend + frontend |

**FR-598–FR-610 acceptance**
- Given the contract suite, then each of the six hosted adapters streams text, completes a two-call tool loop, forces a final answer, reports cached tokens and maps 401, 429 and 5xx to the existing codes (FR-598–FR-601).
- Given §4.133, then a test fails when a catalog model has no price and isn't marked as unknown (FR-602).
- Given an OpenRouter key, when the picker opens, then searching "glm" filters its list. Given a model retiring in 20 days, then every picker and the project's settings show the date (FR-603).
- Given two turns of one loop, then the second request starts with exactly the bytes of the first up to its last stable block (FR-604, §4.134).
- Given §4.134's usage, then the stored cost is `0.38` (FR-605).
- Given a new project on `claude-opus-5-5` with nothing else chosen, then the refinement agent runs on `claude-opus-5-5`; after the default changes, its next run uses the new one (FR-606).
- Given the planner set to a Gemini model and the rest on the default, then the plan run records `gemini` and execution records the default provider (FR-607).
- Given an engine project's LLM settings, then no Build agent is listed (FR-608).
- Given a 1.0.0 pack whose agents have no provider choice, then its content hash and definition hashes are unchanged (FR-609).
- Given each row of §4.132's table, then the provider, model and connection are as listed (FR-607, FR-609, FR-610).

### 3.4 One state store for Build projects (PR 4: M127–M128)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-611 | **One set of gate routes.** Build projects use `/api/pipeline-runs/{runId}/gates…` and the shared gate inbox. `/api/projects/{id}/gates…` is removed. Email approval links keep working. Permissions, error codes and effects don't change | backend + frontend |
| FR-612 | **One set of run routes.** Agent runs of Build projects are read from the engine's run and timeline routes, extended with any field the Agent runs page needs. `/api/projects/{id}/runs` is removed | backend + frontend |
| FR-613 | **Gate reminders for every gate.** Approval emails with one-time links, the 24-hour reminder and the overdue notice move behind an engine hook and also work for engine project gates. App gates notify the app's owner | backend |
| FR-614 | **The pipeline run is the only state.** Phase, status, checkpoint, approval mode and review counts of a Build project are read from and written to its `pipeline_runs` row. `PipelineRunSyncInterceptor`, its lazy backfill and the matching columns' readers and writers are removed. Concurrency conflicts still give 409 `CONFLICT`. DTOs keep their fields | backend + data |
| FR-615 | **Removing the columns safely.** PR 4 stops using the old `projects` columns and leaves them in place, nullable, so the previous release can be rolled back. A migration in PR 7 drops them. A check at start-up in PR 4 reports any Build project with no run before that | data |
| FR-616 | **What is left is named.** `Tevrin.Api/Agents` keeps only SDLC hooks, the execution handler and repo tools. Folders, classes and endpoints with no remaining caller are deleted. §9.2's table is updated with the lines removed | backend |
| FR-617 | **Proof.** All characterisation snapshots and golden prompts pass unedited. The snapshot recorder may read a column from the run row instead of the project row, and nothing else in it changes. Every transition test passes | backend + CI |

**FR-611–FR-617 acceptance**
- Given a Build project at `spec_approval`, when its Owner approves from the gate inbox, the run page and an email link in three separate runs, then the three outcomes are identical (FR-611).
- Given the Agent runs page, then it shows the same rows, tokens and filters as 1.0.0 (FR-612).
- Given an engine project gate pending for 24 hours, then its Owners get one reminder (FR-613).
- Given a search of the code after M128, then nothing outside migrations reads the retired `Project` columns, and `PipelineRunSyncInterceptor` doesn't exist (FR-614).
- Given two Owners advancing one project at once, then one succeeds and the other gets 409 `CONFLICT` (FR-614).
- Given the PR 4 release running, when the previous image is deployed again, then it starts. Moves made since PR 4 are copied back by the documented rollback script (FR-615).
- Given `check-snapshots-frozen.sh`, then it passes with its base commit unchanged (FR-617).
- Given `Tevrin.Api/Agents` after M128, then no file in it is without a caller, and PROGRESS.md lists the lines removed per folder (FR-616).

### 3.5 Packs as data, and packs you can edit (PR 5: M129–M131)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-618 | **Template rules.** A new rule type `render` builds a Markdown or text artefact from a template under §4.129. The Rules page edits one with a live preview from examples. The canvas gets a Render node | backend + frontend |
| FR-619 | **Rule additions.** The rule language gains what the remaining official checks need (§4.130): `from_runs` with run id, start time, chosen statuses and a window anchor; a parse error input; `numbers_grounded` that quotes the number as written; `group_by` and `week_start`; a case-insensitive comparison; `fail_when` and a fallback request on data sources; several fixed hosts in one data source; a larger step budget per check rule. All are open to user packs | backend + frontend |
| FR-620 | **Fetch and compute in one stage.** A computation may name data sources as inputs, so a daily follow-up can fetch, then wait or record outcomes with a note | backend |
| FR-621 | **Convert the official packs.** Each of the 21 items in §4.130 becomes data under relaxed parity, or a built-in where that section says so. Its tests keep every case. Assertions on message text and order may change, listed in the commit | backend |
| FR-622 | **Built-ins.** What stays in C# is registered by name in `Tevrin.Packs`, with a title, a description and its inputs. A project copy of that official pack may keep using it, and the builder shows it as a locked part. Any other user pack naming one gets `DEF_USER_PACK_CODE`, as today | backend + frontend |
| FR-623 | **Official packs in the pack format.** Each pack folder is the 1.0.0 import format (`tevrin-pack.yaml`, agents with titles and descriptions, schemas, rules, pipelines). One reader loads official and user packs. Definitions that change get a new version, and the earlier ones stay for pinned runs (FR-627) | backend |
| FR-624 | **Edit an official pack in your project.** An engine project made from an official pack has every pack builder page from the start. The first saved change makes a **project copy**; until then the project follows the official pack as Tevrin updates it. The copy keeps its pipelines' ids, so triggers, project artefacts and history carry on. The official pack and other projects never change. The Overview shows "Edited copy of …", what differs, and **Discard changes and follow the official pack again** (§4.131) | backend + frontend + data |
| FR-625 | **Copies can't be published.** A copy of an official pack can't be published, listed or exported: 409 `PACK_NOT_PUBLISHABLE`. The Publish page says why | backend + frontend |
| FR-626 | **Pack page for every pack.** `/engine/{id}/pack` summarises any pack from its current content: purpose, pipelines with their graph, agents as role cards (purpose, model, tools, artefacts), gates and what each decides, inputs, artefacts, rules in words, tools with the hosts they reach, and secrets needed. It updates as the pack is edited, without a reload. It shows an incomplete draft with what is missing. The publisher's preview of the listing uses the same parts | backend + frontend |
| FR-627 | **Old runs still finish.** Runs pinned to a 0.9.0 or 1.0.0 definition of an official pack, including follow-ups up to 400 days out, resolve through aliases to the new rules or built-ins | backend |

**FR-618–FR-627 acceptance**
- Given each row of §4.129's table, then the output or error is as listed (FR-618).
- Given a user pack with a rule using `from_runs` with `statuses: [completed, vetoed]`, then it lists both with their run ids (FR-619).
- Given a follow-up computation whose data source says the market is still open, then it records `Waiting` and asks again the next day (FR-620).
- Given each item of §4.130, then its existing cases give the same pass or fail, and the same values after the stated rounding (FR-621).
- Given the official careers pack folder, when its files are zipped, then the import reader parses them with no problems other than its built-ins and reserved ids (FR-623).
- Given two projects made from `careers`, when one edits the `cv_writer` prompt, then its next run uses the new prompt, the other project's next run and the official definition hash are unchanged, and a schedule on the first still starts it (FR-624).
- Given a copy, when its Owner publishes or exports, then 409 `PACK_NOT_PUBLISHABLE` (FR-625).
- Given the Pack page open in one tab, when an agent's description is saved in another, then the page shows it without a reload (FR-626).
- Given a forecast pinned to 1.0.0 whose market resolves after the upgrade, then its outcomes are recorded once (FR-627).
- Given a built-in in a careers copy, then the builder shows it as locked with its description; given the same name in a blank pack, then `DEF_USER_PACK_CODE` (FR-622).

### 3.6 Tevrin Build: execution and stack (PR 6: M132–M134)

Today each step resends the whole request, spec, plan and every tool result on every turn, with no caching, and stops at 25 tool calls (§9.2). FR-604 fixes the caching. This section fixes the rest.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-628 | **Step packs.** An execution agent gets the step pack of §4.135 instead of the whole spec and plan: an index of everything, and the full text of only what its step covers | backend |
| FR-629 | **Read more on demand.** Two tools, `read_spec_section` and `read_plan_step`, return any other part. `read_file` takes a line range and returns 200 lines by default. `search_code` groups matches by file. A new `outline_file` lists a file's top-level declarations. Reads in one turn run together | backend |
| FR-630 | **Edits are tool calls.** The code generator writes with `write_file`, `edit_file` (replace one exact, unique passage) and `delete_file`, in the step's own checkout. Only files the step declares can be changed; anything else is refused with a reason. The final answer is short notes, not whole files. The Guardian checks the resulting change as today. Nothing is run | backend |
| FR-631 | **Higher, visible limits.** A step may make 80 tool calls and 60 turns by default, and the Owner can set 40–200 calls in project settings. Other agents get 50 calls and 40 turns. Each tool result tells the agent what it has left. Limits are options, validated at start-up (§4.136) | backend + frontend |
| FR-632 | **Carry on instead of starting again.** When a step reaches a limit, its edits are kept and a continuation starts, up to two per attempt (§4.136). A crash or lost worker resumes from the same edits | backend + data |
| FR-633 | **Retries keep the work.** After a Guardian rejection, the next attempt starts from the rejected edits plus the findings, not from nothing. The last attempt starts clean | backend |
| FR-634 | **Trim old tool results.** When a conversation passes 100,000 tokens, results older than the last 10 turns are replaced by a one-line note, in one batch. Where a provider offers this on its side without breaking its reasoning items, that is used | backend |
| FR-635 | **Plans made for small steps.** Each plan step also names its `sections` (spec headings), the files to `read`, and `shared` resources (lockfile, migration, generated code, shared registration). The plan validator checks that they exist, that `covers` is set, and that two steps changing one file depend on each other. Old plans stay valid and run one step at a time | backend + frontend |
| FR-636 | **Parallel steps (off by default).** The Owner can set 1, 2 or 3 steps at once in project settings. Ready steps start under §4.137, each in its own git worktree | backend + frontend + data |
| FR-637 | **Joining parallel work.** Finished steps join the project branch one at a time, as one commit each, after the Guardian checks them against the newest branch. A step that no longer fits is run once more on the new branch, then alone (§4.137) | backend |
| FR-638 | **Seeing it.** The Execution page shows every running step, why a ready step is waiting, and per step the tokens (with cached share), tool calls used and continuations. The API's `currentStepNumber` stays as the lowest running step, and `runningStepNumbers` is added | backend + frontend |
| FR-639 | **Measure it.** A committed benchmark plan of 12 steps runs by hand on a real provider for 1.0.0 and 1.1.0, one step at a time and in parallel. PROGRESS.md records tokens (cached and not), cost, time, limit hits and rejected attempts. Whether parallel becomes the default later depends on it | docs + backend |
| FR-640 | **Re-recording, kept apart.** The golden prompt of the code generator, the plan generator's in M133 (D-1.1.0-57), and the characterisation snapshots changed by FR-628 to FR-637, are re-recorded in commits of their own: one in M132, and one in M133 only if parallel steps change a file again. Each is reviewed file by file and needs Ben's go-ahead in the session (D-1.1.0-3). Every other snapshot and golden file stays byte for byte | backend + CI |
| FR-641 | **Recommend a stack.** For a project with no existing code, the wizard's stack step offers **Recommend a stack (recommended)** and **Choose the stack**. "No stack (general)" is gone for new projects in the wizard (D-1.1.0-50). With an imported repository, **Infer from the repository** stays first | frontend + backend |
| FR-642 | **The Stack Advisor.** A new agent reads the project brief and picks one option per layer from the current stack catalog, with a reason for each, up to two alternatives, and any part of the brief no option covers. Its answer must name only catalog options that fit together, with one corrective attempt, else `STACK_PROFILE_INVALID` | backend |
| FR-643 | **It knows your connections.** The advisor is told which deployment, database and Git connections the Owner has that are valid, by provider name only. It prefers those when they can run the stack, under §4.138. The preference is checked by code, not left to the model | backend |
| FR-644 | **Agree before continuing.** The project opens on the Analysis page, which shows the recommendation, the reasons, what it will need, and which connections exist or are missing. The Owner changes any layer, adds a missing connection and returns to the same place, then approves it as the project's `stack_profile`. Refinement starts after that. A missing deployment connection is a warning, not a block | backend + frontend |
| FR-645 | **Same path as inference.** The recommendation uses the existing analysis stage, `stack_profile` artefact, gate and page. Asking again makes a new version. The existing snapshots for projects that don't use it are unchanged | backend |

**FR-628–FR-645 acceptance**
- Given §4.135's example, then the prompt contains FR-3 in full, only the titles of the rest, and no other step's task (FR-628, FR-629).
- Given an agent editing an undeclared file, then the tool refuses it and the file is unchanged. Given an `edit_file` passage found twice, then it is refused, naming the count (FR-630).
- Given §4.136's example, then the step completes in one attempt with one continuation, and its first edits are kept (FR-631, FR-632).
- Given a rejected attempt with one finding in one of four files, then the next attempt starts with all four files as left (FR-633).
- Given a conversation at 101,000 tokens on turn 25, then results from turns 1 to 15 are replaced in one request (FR-634).
- Given a plan where two steps modify one file with no dependency, then the validator names both steps and the file (FR-635).
- Given §4.137's example, then steps start in the listed order for 1 and for 3 at once (FR-636).
- Given two parallel steps finishing together, then the branch has two commits, one after the other, each with its step trailer (FR-637).
- Given the parallel setting at 1, then one execution job per project runs, as in 1.0.0 (FR-636).
- Given a re-recording commit, then it changes only files FR-640 allows, and `check-snapshots-frozen.sh` names it as the new base (FR-640).
- Given two steps running and one held back, then the Execution page shows both, says which step the third waits for, and the API returns `runningStepNumbers` with two numbers (FR-638).
- Given M133's head, then PROGRESS.md has the benchmark table for 1.0.0, 1.1.0 at 1 step and 1.1.0 at 3 steps (FR-639).
- Given an approved recommendation, when the Owner asks again, then a second `stack_profile` version exists, and once approved it is the current one (FR-645, D-1.1.0-51).
- Given each row of §4.138's table, then the host is as listed (FR-643).
- Given a new project with **Recommend a stack**, then it opens on Analysis, and after approval the plan uses only the specialists of that stack (FR-641, FR-642, FR-644).

### 3.7 Run controls and run facts (PR 7: M135–M136)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-646 | **Facts on runs and gates.** The run DTO gives its approval mode; gates give the decider's display name; the timeline gives each agent run's provider. App runs still show no prompts | backend + frontend |
| FR-647 | **A true Why panel.** Each stage attempt records the exact input versions it read and every check that ran, passed or not. The Why panel shows these instead of guessing | backend + frontend + data |
| FR-648 | **Role data.** Definitions and pack DTOs give each agent's title, purpose, provider and model, and tools, including validator, veto and branch agents. Marketplace listings show role cards without prompts. Build agent runs show them too | backend + frontend |
| FR-649 | **Retry a failed run.** A failed run can be reopened at its failed stage. Earlier artefacts and the pinned pack version are kept, and the failed attempt stays in history | backend + frontend |
| FR-650 | **Run again with the same inputs.** A finished run offers this. The new run copies the source run's input artefacts, uses the current pack version unless the old one is chosen, and links to its source | backend + frontend |
| FR-651 | **Everything waiting on you.** The gate inbox, its count and Home also list runs waiting for an input the viewer may give. `GET /api/waiting` returns both kinds | backend + frontend |
| FR-652 | **Approval dial.** Each engine pipeline shows its allowed modes (strict, advisory, autonomous) as a three-position control, with what each does. The Owner sets the project's default, and may change a live run; the change applies to gates not yet reached and is audited (§4.139) | backend + frontend + data |
| FR-653 | **Run budgets.** The Owner may set a token or cost limit for a pipeline's runs, or for one run. The run header shows a meter. Reaching the limit opens a `budget` gate instead of failing (§4.139) | backend + frontend + data |
| FR-654 | **Pause and resume.** An Owner can pause a live engine run. Work already sent finishes and is kept; nothing new starts. The page says which is which (§4.139) | backend + frontend + data |
| FR-655 | **Take over.** On a gate that approves an artefact, an Owner may edit the artefact and approve that version in one step. It is recorded as written by them, and the same schema and checks apply (§4.139) | backend + frontend |
| FR-656 | **Build gates know their stage.** Build escalation events record their stage, so timeline entries link to the gate card | backend + frontend |

The consumer API gains `approvalMode` and `budget` on starting a run, and `paused` as a run status. Both are additive. A consumer app can pause, resume and take over through the same rules (§6).

**FR-646–FR-656 acceptance**
- Given a gate approved by Sam, then another member sees "Approved by Sam" (FR-646).
- Given a stage whose three checks passed on its second attempt, then the Why panel shows the input versions, both attempts and all checks of each (FR-647).
- Given the careers listing, then each agent has a role card with purpose and tools, and no response holds prompt text (FR-648).
- Given a run failed at stage 3 of 5, when it is retried, then stages 1 and 2 don't run again (FR-649).
- Given a run with an uploaded CV, when run again, then the new run starts with the same CV content and shows "Run again from …" (FR-650).
- Given one pending gate and one pending input, then Home and the count show 2 (FR-651).
- Given each row of §4.139's tables, then the run behaves as listed (FR-652–FR-655).
- Given a blocked Build step, then its timeline entry links to the escalation gate's card (FR-656).
- Given the M135 migration, then the retired `projects` columns are gone and the snapshots still pass (FR-615).

### 3.8 MCP tools, pack reuse and publisher pages (PR 8: M137–M139)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-657 | **MCP servers in a pack.** Beside HTTP tools, a pack may name up to 5 remote MCP servers: `key`, `title`, an `https` address, and either no sign-in or a header holding a pack secret. Only the Streamable HTTP transport is used | backend + frontend + data |
| FR-658 | **Choosing and pinning tools.** **Load tools** lists what the server offers. The author allows individual tools; none is allowed by default. Each allowed tool is stored in the pack with its description, schemas and a hash of its whole definition, so it is part of the snapshot. Its tier starts at `destructive` (asks for approval). The author may lower it. What the server says about a tool being read-only is shown as a hint only (§4.140) | backend + frontend + data |
| FR-659 | **Calling MCP tools.** They run through the same path as HTTP tools: the address check of 1.0.0 §4.107, host confirmation for secrets, tiers and approval gates, size and time caps, redaction, and results marked as untrusted data. Before a stage starts, the server's definitions are compared with the pinned hashes. A change stops the stage with `MCP_TOOL_CHANGED` until the author reviews it | backend |
| FR-660 | **No outside code.** Tevrin never starts a process for a tool. An architecture test bans the SDK's stdio transport and `Process.Start` in the engine, packs and hosts, apart from the named Git wrapper | backend |
| FR-661 | **In the builder.** The Tools page has HTTP tools and MCP servers as two sections, with a test call for both. The marketplace listing's "Sends data to" includes MCP hosts. Import and export carry servers as `mcp/*.mcp.json`, without secret values | frontend + backend |
| FR-662 | **Reuse policy.** On the Publish page the Owner sets what others may do with the pack in their engine projects: **Not allowed** (default, also for packs already listed), **Use only**, **Use and edit**, or **Use, edit and publish changes**. The listing shows it. §4.131 gives each one's meaning and what happens when it changes | backend + frontend + data |
| FR-663 | **Use a marketplace pack in an engine project.** New engine project, and the listing page, offer packs the user may see and reuse. The project pins a published version. Updating to a newer one is the user's action and shows the release notes. Runs use the project's own models and keys | backend + frontend + data |
| FR-664 | **Editing it.** With `edit` or `edit_and_publish`, the project has the builder, and the first change makes a project copy as FR-624. **A publisher's secret value is never available to a copy**: its Owner supplies their own (§4.131) | backend + frontend |
| FR-665 | **Publishing changes.** With `edit_and_publish`, a copy can be published as a new pack with its own name. Its listing always says "Based on {pack} by {publisher}", with a link for people who may see the original | backend + frontend + data |
| FR-666 | **Publisher profile.** In Settings → Publisher page a user picks a handle (§4.141), a display name, a bio of up to 300 characters of plain text, up to 4 `https` links, up to 3 pinned packs and an accent from a fixed set. A preview shows the page before it is turned on. It is off by default | backend + frontend + data |
| FR-667 | **Publisher page.** `/u/{handle}` shows the profile, the month they joined, pinned packs and their listed packs with search and tags. A viewer sees exactly the packs the marketplace would show them: public ones, and private ones they are invited to. The page never says that others exist (§4.141). Listings link to the publisher only when the page is on. Official packs show "Tevrin" and an Official badge, which no one else can have | backend + frontend |
| FR-668 | **Reports and admin actions.** A signed-in user can report a page or a listing with a reason (5 a day). Admins see reports, and can hide a page or force a new handle. Both are audited, and the user is told why | backend + frontend + data |

**FR-657–FR-668 acceptance**
- Given each row of §4.140's table, then the outcome is as listed (FR-657–FR-659).
- Given a reference to `StdioClientTransport` anywhere in `backend/src`, then the architecture test fails (FR-660).
- Given a pack with the MCP server `mcp.acme.test`, then its listing shows "Sends data to: mcp.acme.test", and its export holds no secret value (FR-661).
- Given each row of §4.131's table, then the actions are allowed or refused as listed (FR-662–FR-665).
- Given a pack at `use` with a publisher-provided `GEO_KEY`, then an installed run uses it. Given `edit` and a changed copy, then the run is refused with `SECRET_REQUIRED` until the copy's Owner sets their own (FR-663, FR-664).
- Given each row of §4.141's tables, then the handle or page result is as listed (FR-666, FR-667).
- Given a hidden page, then `/u/{handle}` is 404 for everyone but its user and admins, and listings show a plain name (FR-668).

### 3.9 Sign in with Tevrin and client management (PR 9: M140–M141)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-669 | **Sign in with Tevrin.** A developer app can turn on user sign-in with up to 10 redirect addresses, and use the authorization code flow with PKCE on `auth`. Scopes are `openid`, `profile`, `email` and `offline_access`. Addresses match exactly, and must be `https` unless they are loopback. Apps are confidential clients, or public ones with no secret (§4.143) | backend + frontend + data |
| FR-670 | **Consent.** The first sign-in shows a consent page on `auth`: the app's name, its owner, its website's host, and each thing it will receive in plain words. Declining returns `access_denied`. Consent is remembered until removed, and asked again when an app wants more. `tevrin-web` never asks | backend |
| FR-671 | **Refresh tokens.** Issued only with `offline_access`, for 30 days, replaced on every use. Reusing an old one ends the whole chain. Password change, removing the app, and disabling the app or account end them | backend + data |
| FR-672 | **Connected apps.** Settings → Security lists apps and coding agents with access to the account, what they can see and when they last used it, with **Remove access** | backend + frontend |
| FR-673 | **Manage a registration (RFC 7592).** `POST /connect/register` also returns a registration access token and a management address, where the client's registration can be read, replaced or deleted. The profile accepts redirect addresses and key-pair authentication. The token is stored as a hash and replaced on every change. Owners can revoke it on the app page | backend + data |
| FR-674 | **Key-pair authentication (`private_key_jwt`).** An app may register up to 2 public keys (RSA 2048 or larger, or P-256), pasted as a JWKS, and sign in with a signed assertion instead of a secret. An assertion lasts at most 5 minutes and works once. Private keys in an upload are refused. A `jwks_uri` isn't supported | backend + frontend + data |
| FR-675 | **Discovery and hardening.** The discovery document and the OAuth server metadata address list only what is enabled. Responses carry `iss`. The 1.0.0 rate limits cover the new endpoints, and consent, refusal, refresh reuse and key changes are audited | backend |

**FR-669–FR-675 acceptance**
- Given each row of §4.143's table, then `auth` answers as listed (FR-669, FR-671, FR-674).
- Given a first sign-in asking for `openid email`, then the consent page says the app will see the user's email address. A second sign-in doesn't ask; one that adds `profile` does (FR-670).
- Given a connected app, when access is removed, then its refresh token gets `invalid_grant` and the next sign-in asks again (FR-672).
- Given a registration access token, when the client is updated with it, then the response has a new one and the old one gets 401 `invalid_token` (FR-673).
- Given the discovery document, then `code_challenge_methods_supported` is `["S256"]` and `token_endpoint_auth_methods_supported` includes `private_key_jwt` (FR-674, FR-675).

### 3.10 Help for developers, and Build linked to apps (PR 10: M142–M143)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-676 | **The integration skill.** `tevrin-engine-integration` follows the Agent Skills format. It teaches a coding agent to get a token, start a run safely, follow it by webhook or polling, show and decide gates, send inputs, read artefacts, verify webhooks, handle every error code and test the result. It is under 500 lines, with reference files and short samples in TypeScript, C# and Python. It tells the agent never to put a secret in code or in a browser | docs |
| FR-677 | **Where to get it.** The web host serves the skill with a digest at `/.well-known/agent-skills/index.json` and at the older `/.well-known/skills/` address, so `npx skills add www.tevrin.dev` works. `llms.txt` and a Markdown version of each docs page are published on the docs site. A CI check keeps the skill's routes and error codes equal to `consumer-api.json` | docs + frontend + CI |
| FR-678 | **Tevrin MCP server: docs.** The consumer host serves `/mcp/docs` with no sign-in: `search_docs`, `get_doc` and `get_skill`. It reads docs built into the image, and is rate-limited by address | backend + deploy |
| FR-679 | **Tevrin MCP server: account.** `/mcp` needs a user's sign-in, and offers the tools of §4.144: list apps and their workflows, read a workflow's contract, read runs and artefacts, validate an input, and start a **test run**. No tool approves a gate, reads a secret or changes access | backend |
| FR-680 | **Signing in a coding agent.** Claude Code, Codex, Cursor and VS Code are registered as public clients, each with a documented client id. The server publishes its resource metadata. Tokens are issued for the MCP address only, and are never passed on to the consumer API. Open registration is not offered | backend + deploy |
| FR-681 | **Copy setup prompt.** The app page and the marketplace's **Use in an app** panel offer a prompt for the user's coding agent, filled in with the workflow, the app's client id, its scope, the skill and the MCP address. It never holds a secret | frontend |
| FR-682 | **Link a Build project to an app.** In the new project wizard and in project settings, the user links one of their developer apps and chooses which of its workflows the project uses (up to 5). Unlinking changes nothing in the app | backend + frontend + data |
| FR-683 | **Workflow contract.** Linking writes a `workflow_contract` artefact from the published version: pipelines, input and output schemas, gates and what they decide, secrets the consumer must give, scope, addresses and webhook events (§4.145). It has no prompts, tool addresses or credentials | backend |
| FR-684 | **Build uses it.** Refinement, specification, planning, execution and review agents get the contract and the integration skill, each in the part it needs. The specification must have a "Tevrin workflow integration" section covering runs, gates, inputs, artefacts, errors and webhooks. The plan must have steps for it. Review checks the code's calls against the contract. Prompts of projects with no linked app don't change | backend |
| FR-685 | **Credentials on the host.** When a linked project deploys, the user may choose **Set Tevrin credentials**. After a confirmation that names the app, the hosts and the fact that the app's current secret stops working, Tevrin makes a new secret and sets `TEVRIN_CLIENT_ID`, `TEVRIN_CLIENT_SECRET`, `TEVRIN_TOKEN_URL`, `TEVRIN_API_URL` and `TEVRIN_SCOPE` on the chosen deployment targets. The secret isn't stored by Tevrin or shown to an agent. It is never set as a browser-visible variable | backend + frontend |
| FR-686 | **When the workflow changes.** A newer published version shows a notice on the Build project with the differences in the contract. Accepting it updates the artefact, and the next iteration's refinement is told what changed. If access ends, the project says so | backend + frontend |

**FR-676–FR-686 acceptance**
- Given a new error code in `consumer-api.json` that the skill doesn't list, then CI fails (FR-677).
- Given the skill's samples, then CI runs each against a local stack on the Fake provider and reads the artefact. Given the skill checker, then its format and 500-line limit pass (FR-676).
- Given a user who doesn't own the app, when they link it, then 404. Given a linked app with a sixth workflow chosen, then 409 `LIMIT_EXCEEDED` (FR-682).
- Given the docs server, when an agent asks for "verify a webhook signature", then the first result is the webhook section of the integration guide (FR-678).
- Given each row of §4.144's table, then the server answers as listed (FR-679, FR-680).
- Given a copied setup prompt, then it holds the client id and scope and no secret (FR-681).
- Given §4.145's example, then the contract is as shown, and the specification prompt contains it (FR-683, FR-684).
- Given a linked project's specification without the integration section, then it is returned to the agent with `MISSING_SECTIONS` (FR-684).
- Given **Set Tevrin credentials** confirmed for preview and production, then both hosts have the same new secret, the old one gets `invalid_client`, and no log, event or agent input contains it (FR-685).
- Given the host rejects the variable, then the user is told which targets failed and is offered another try with a new secret (FR-685).
- Given a workflow that adds a required input in a new version, then the notice names that input (FR-686).

### 3.11 Docs and release (each PR, then M144 and the release PR: M145)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-687 | **Docs with each PR.** Each build PR updates the pages it changes. M144 fills the gaps: guides for settings and notifications, models per agent, editing official packs, templates, MCP servers, reuse and publisher pages, Sign in with Tevrin, coding agents, linking a Build project, the stack recommendation and parallel steps. Error codes, configuration and OAuth references are complete | docs |
| FR-688 | **Marketing site.** Integrations lists the six hosted providers and MCP. The Engine, Build, Developers and Marketplace pages show the new features, with the honest-proof rules of 1.0.0 FR-560 | frontend |
| FR-689 | **Upgrading to 1.1.0.** The page covers: being on 1.0.0 first, the removed API routes, refinement's model change, moved pages, the new provider settings, the MCP address, and how to roll back each PR | docs |
| FR-690 | **Release 1.1.0** as CLAUDE.md "Releases" | docs + deploy |

**FR-687–FR-690 acceptance**
- Given the docs build, then the link and terms checks pass, and every error code in §6 is in the reference (FR-687).
- Given the upgrade page, then it names both removed routes, the refinement change and the rollback steps for each PR (FR-689).
- Given the Integrations page, then it names each provider in the catalog and no other (FR-688).
- Given the release PR, then `check-version.sh 1.1.0` passes and `docs/1.1.0/SPEC.md` exists with no root `SPEC.md` (FR-690).

## 4. Domain rules

### 4.128 The baseline migration

- The baseline **reuses the id of the last 1.0.0 migration**, `20261212115240_M109SignInTickets`. A database on 1.0.0 already has that id in `__ef_migrations_history`, so nothing runs. Old rows for deleted migrations stay and are ignored.
- Its first statement stops with an error if any Tevrin table exists, so a database older than 1.0.0 can't be half-built.
- It keeps every hand-written statement of the old migrations that still matters (extensions, citext, partial indexes, triggers, inserted rows).
- Both Railway environments must be on 1.0.0 before PR 1 deploys. Production has been since 2026-12-15.

| Database before | Result |
| --- | --- |
| empty | full schema; one history row |
| 1.0.0 (history ends with `M109SignInTickets`) | no change |
| 0.9.0 | fails before any change: "Upgrade this database to Tevrin 1.0.0 first." The deploy stops and the old version keeps running |
| 1.0.0, then a 1.1.0 migration | only the new migration runs |

### 4.129 Template rules

A `render` rule has `inputs` (as any rule), optional `let`, `format` (`markdown` or `text`) and `template`.

- `{{ formula }}` inserts a value. `null` inserts nothing. A list or map is an error.
- `{{#if formula}} … {{else}} … {{/if}}` and `{{#each formula as name}} … {{else}} … {{/each}}`; inside `each`, `name_index` counts from 0. Blocks nest up to 8 deep.
- A block tag alone on its line leaves no blank line.
- In `markdown`, inserted text has Markdown control characters and HTML escaped, and line breaks become spaces. `{{ md(formula) }}` inserts Markdown as it is, without raw HTML. Links keep only `https`, `http` and `mailto`.
- No includes, no user functions, no I/O. Limits: template ≤ 60,000 characters, output ≤ 1 MB, the rule's step budget, 10,000 items per `each`.
- Errors: `FORMULA_SYNTAX` when saved, `RENDER_FAILED` at run time (the stage fails).

| Template | Inputs | Output |
| --- | --- | --- |
| `Hi {{ name }}` | `name = "Sam"` | `Hi Sam` |
| `{{#each xs as x}}- {{ x }}\n{{/each}}` | `xs = ["a", "b"]` | `- a\n- b\n` |
| `{{#if n > 3}}many{{else}}few{{/if}}` | `n = 2` | `few` |
| `{{ t }}` (markdown) | `t = "*x* <b>"` | `\*x\* &lt;b&gt;` |
| `{{ m }}` | `m = { "a": 1 }` | `RENDER_FAILED` |
| `{{#if x}}` | | `FORMULA_SYNTAX` (block not closed) |

### 4.130 Converting the rest, and relaxed parity

**Relaxed parity** (D-1.1.0-2). For every existing test case:
1. The decision is the same: pass, reject, veto or wait.
2. The same problems are reported, by check id and item. Wording, order and punctuation may differ.
3. Numbers are equal after rounding to the places the artefact already shows. Where today's code uses doubles, a difference in the last shown place is accepted and listed in the commit.
4. A rendered document has the same headings, facts and order of sections. Whitespace may differ. Its golden file is replaced once.

A case that fails 1 or 2 means the item isn't converted: it becomes a built-in.

| Pack | Item | Plan | Uses |
| --- | --- | --- | --- |
| careers | duplicate posting | Convert (check) | extended `from_runs` |
| careers | fit evidence | Convert (check) | parse error input |
| careers | CV traceability; letter traceability | Convert (check) | numbers quoted as written |
| careers | render application | Convert (render) | §4.129 |
| careers | digest stats | Convert (compute) | extended `from_runs` |
| coach | velocity load rules | Try (check) | `group_by`, `week_start` |
| studio | repeat topic | Convert (check) | extended `from_runs` |
| studio | research grounding; package rules | Convert (check) | case-insensitive comparison |
| studio | script traceability | Convert (check) | larger step budget |
| studio | render | Convert (render) | §4.129 |
| forecasting | news grounding | Convert (check) | numbers quoted as written |
| forecasting | market snapshot; market price | Convert (fetch) | fallback request, `fail_when` |
| forecasting | resolve | Convert (fetch and compute) | FR-620 |
| forecasting | calibration stats | Convert (compute) | extended `from_runs` |
| markets | price snapshot | Try (fetch and compute) | several hosts, existing `stdev`, `ln` |
| markets | case grounding; risk limits | Convert (check) | parse error input |
| markets | grade | Try (fetch and compute) | counts the returned daily bars as sessions |

A **Try** item may end as a built-in. When a desk's data sources all convert, its adapter in `Tevrin.Infrastructure/MarketData` is deleted. The pack inputs sources go when nothing uses them. Validator agents take the general job type.

New function behaviour:

| Call | Result |
| --- | --- |
| `week_start("2026-12-16")` | `"2026-12-14"` (Monday) |
| `group_by([{k:"a",v:1},{k:"b",v:2},{k:"a",v:3}], "k")` | `{ "a": [{k:"a",v:1},{k:"a",v:3}], "b": [{k:"b",v:2}] }` |
| `equals_ignore_case("Straße", "STRASSE")` | `false` (ordinal) |
| `numbers_grounded` on "Cut costs by 45%" with sources `[40]` | finding value `45%` |

A check rule's step budget is 1,000,000, shared by its checks; the 10,000,000-unit work limit still applies.

### 4.131 Project copies and reuse policy

| Action in another user's engine project | `none` | `use` | `edit` | `edit_and_publish` | Official pack |
| --- | --- | --- | --- | --- | --- |
| Install and run | 403 `PACK_REUSE_NOT_ALLOWED` | yes | yes | yes | yes |
| See prompts, tools and rules | no | no (the Pack page shows purpose, gates, inputs and hosts) | yes | yes | yes |
| Edit (makes a project copy) | no | 403 `PACK_REUSE_NOT_ALLOWED` | yes | yes | yes |
| Publish or export the copy | no | no | 409 `PACK_NOT_PUBLISHABLE` | yes, "Based on …" | 409 `PACK_NOT_PUBLISHABLE` |

The pack's own engine project isn't affected by the policy. Apps aren't either: access for apps stays as 1.0.0 §4.109.

- **Making a copy.** The first save writes the origin's current content and the change together. A copy stores its origin pack, origin version and publisher.
- **Following.** An unchanged official project follows the official pack. An installed marketplace pack stays on its pinned version until the user updates it.
- **Updating a copy.** A newer origin version shows a notice with the differences by component. Nothing merges by itself. The user keeps the copy, or discards it and takes the new version.
- **Discarding** removes the copy's components after a confirmation. Runs already started keep their pinned snapshot.
- **Copy of a copy.** Policy limits carry down: a copy published under `edit_and_publish` may set its own policy, and "Based on" names its direct origin.
- **Policy made stricter.** New installs and new copies follow the new policy. Copies and installs that exist keep running and stay editable. Publishing a new version of a copy needs `edit_and_publish` at that moment.
- **Withdrawn or lost access.** An installed pack can't start new runs (`PACK_VERSION_UNAVAILABLE`); active runs finish. An edited copy carries on.
- **Secrets.** Under `use`, 1.0.0 §4.122 applies with the engine project in place of the app workspace. **A copy never reads the publisher's value**, whatever `provided_by` says, because its Owner can change what the tools and agents do.

### 4.132 Choosing a provider, model and connection

First match wins:

| # | Project | Rule |
| --- | --- | --- |
| 1 | Build | The agent's own choice in project settings (`build_fix` uses `code_review`'s) |
| 2 | Engine: own pack or copy | The agent's own choice in the pack |
| 3 | Engine: installed pack (`use`); app workspace | The agent's choice, if the project or app binding has a usable connection for that provider and its catalog or key offers the model; otherwise rule 4 |
| 4 | Any | The project's (or app binding's) default provider and model |

The connection is the one the project binds for that provider. In rules 1 and 2 a missing connection refuses the start (`PROVIDER_NOT_CONFIGURED`); it never falls back in silence.

Project default `anthropic` / `claude-opus-5-5`, bound connections: Anthropic and Gemini.

| Case | Runs on |
| --- | --- |
| Build, refinement, no choice | `anthropic` / `claude-opus-5-5` |
| Build, planner set to `gemini` / `gemini-4-carbon` | Gemini |
| Build, code review set to `openai` / `gpt-6.2-sol` | refused: `PROVIDER_NOT_CONFIGURED`, naming Code review and OpenAI |
| Build, build fix, code review set to Gemini | Gemini |
| Own pack, agent set to `gemini` | Gemini |
| Installed pack, agent set to `xai` | the default |

### 4.133 Model catalog

USD per million tokens, **checked at each provider's own pages on 2026-12-17** (M124; the sources are recorded in the catalog). The recommended model is marked ★. "Write" is the cache-write price: Anthropic's five-minute write (one hour in brackets), OpenAI's 30-minute write.

| Provider | Model | Context | Max output | Input | Cached | Write | Output | Notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Anthropic | `claude-opus-5-5` ★ | 1M | 128K | 4 | 0.20 | 5 (8) | 20 | retires not before 2027-09-22 |
| | `claude-fable-5-2` | 1M | 128K | 8 | 0.20 | 10 (16) | 40 | not before 2027-11-09 |
| | `claude-sonnet-5-5` | 1M | 128K | 2 | 0.10 | 2.50 (4) | 10 | not before 2027-09-28 |
| | `claude-haiku-5-5` | 1M | 128K | 0.10 | 0.01 | 0.125 (0.20) | 0.50 | prompts over 100K: 0.50 / 0.05 / 0.625 (1) / 2.50; not before 2027-10-07 |
| OpenAI | `gpt-6.3-astra` | 1.05M (input 922K) | 128K | 8 | 0.40 | 10 | 40 | over 272K input: 16 / 0.80 / 60 |
| | `gpt-6.2-sol` ★ | as above | 128K | 2 | 0.10 | 2.50 | 10 | over 272K: 4 / 0.20 / 15 |
| | `gpt-6.1-terra` | as above | 128K | 1 | 0.05 | 1.25 | 5 | over 272K: 2 / 0.10 / 7.50 |
| | `gpt-6-luna` | as above | 128K | 0.10 | 0.01 | 0.125 | 0.50 | over 272K: 0.20 / 0.02 / 0.75 |
| Gemini | `gemini-4-carbon` ★ | 1M | from the API | 4 | 0.20 | — | 20 | implicit caching only (4,096-token minimum); cache writes cost 1.25× input from 2027-01-12 |
| | `gemini-4-neon` | 1M | from the API | 3 | 0.15 | — | 15 | as above |
| | `gemini-4-hydrogen` | 1M | from the API | 1.50 | 0.075 | — | 7.50 | as above |
| | `gemini-3.8-flash` | 1M | from the API | 0.75 | 0.075 | — | 3.75 | prices double on 2027-01-01 |
| xAI | `grok-4.7` ★ | 500K | not stated | 2 | 0.50 | — | 6 | 200K and over: 4 / 1 / 12 |
| | `grok-4.3` | 1M | not stated | 1.25 | 0.20 | — | 2.50 | 200K and over: 2.50 / 0.40 / 5 |
| Mistral | `mistral-large-4-0` ★ | 1M | not stated | 0.70 | 0.07 | — | 2.10 | |
| OpenRouter | from its own list | — | — | — | — | — | — | prices from its API (USD per token, converted); the user picks, no default |

- The older entries leave the picker. They keep a price, so projects that use them still run and show cost: `claude-fable-5-1` 10 / 0.25 / 12.50 / 50 (not before 2027-09-01), `claude-opus-5` 5 / 0.50 / 6.25 / 25 (not before 2027-07-24), `claude-sonnet-5` 2 / 0.20 / 2.50 / 10 (not before 2027-06-30), `claude-haiku-4-5` 1 / 0.10 / 1.25 / 5 (200K context, 64K output), `gpt-6-astra` 10 / 1 / unknown / 50 (over 272K: 20 / 2 / 75), `gpt-6.1-sol` 2 / 0.10 / 2.50 / 10 (over 272K: 4 / 0.20 / 15).
- An OpenAI or Anthropic cache write is billed at the write price instead of the input price. A price that wasn't found is stored as unknown, and the cost then shows "cost unknown" (FR-602).
- Retirement dates are the providers' "not sooner than" dates; OpenAI, Google, xAI and Mistral announce none for these models. A long-prompt tier applies to the whole request.
- Prices may have a start date, so a known change (Gemini above) applies on the day.
- Maximum output comes from the provider's models endpoint where it gives one, else from the catalog.

### 4.134 Prompt layout, caching and cost

**Layout.** Every request is built in this order, and each part is byte-identical between turns: (1) tools, in a fixed order; (2) system text: role, rules, stack skills; (3) project material that is the same for every step: specification index, plan outline, rules; (4) the step's or stage's own material; (5) the conversation, only ever added to. Times, counters and remaining limits go only in the newest message.

**Markers.** Anthropic: one after part 2, one after part 3, one after part 4, and one on the newest message. OpenAI: part 2 is the first developer message, not `instructions`. OpenAI and Grok: the cache key is a hash of project and agent. Parallel steps share parts 1 to 3. An agent whose prompt is frozen by a golden file keeps its text and order, and only gets markers; the code generator moves to this layout in PR 6.

**Cost** = uncached × input + cached × cached price + written × write price + output × output price. A long-prompt tier applies to the whole request when its total input passes the threshold.

**Example.** `claude-sonnet-5-5` (input 2, cached 0.10, five-minute write 2.50, output 10): 20,000 uncached, 400,000 cached, 100,000 written, 5,000 output → 0.04 + 0.04 + 0.25 + 0.05 = **0.38**. Without caching, the same 520,000 input tokens would cost 1.04, so 1.09 in all.

### 4.135 Step packs

An execution agent's prompt holds, beside its role, rules and stack skills:

| Part | Content |
| --- | --- |
| Project | A summary of the brief, at most 2,000 characters, and the project rules |
| Specification index | Every heading, and every requirement's id and title |
| Plan outline | One line per step: number, title, status, dependencies |
| This step | Its whole entry: task, files, shared resources, user instructions |
| Covered requirements | The full text and acceptance criteria of every id in `covers` |
| Sections | The full text of every heading in `sections`. With none named: Data for a data step, API for a backend step, Pages for a frontend step |
| Earlier work | For each direct dependency: title, files it changed, and its notes |
| Files | The current text of files to change (≤ 100 KB each) and of `read` files (≤ 40 KB in all) |
| Feedback | Findings from a rejected attempt |

- A step with no `covers` and no `sections` gets the whole specification, as today.
- If covered text passes 60,000 characters, the sections are listed by title and read on demand. Covered requirements are never cut.
- The codebase summary is included only for a project that started from existing code.

**Example.** The specification has FR-1 to FR-12. Step 4, "Invoice endpoint", agent backend engineer, covers FR-3, names no sections and depends on step 2. Its pack holds FR-3 in full, the titles of the other eleven, the API section, step 2's files and notes, and one line for each other step.

### 4.136 Limits and continuations

| Limit | Execution | Other agents |
| --- | --- | --- |
| Tool calls per conversation | 80 (Owner may set 40–200) | 50 |
| Turns per conversation | 60 | 40 |
| Tool output per conversation | 800 KB | 500 KB |
| Continuations per attempt | 2 | 0 |

- Every tool result ends with what is left, for example `[12 of 80 calls left]`. At 10 left, it adds "finish or leave a hand-off".
- Several reads in one turn count as separate calls but one turn.
- **At a limit** the agent gets one last turn with no tools, to write a hand-off of at most 4,000 characters: done, left, and what it learned. If all declared work is done, it gives its final notes instead and the step goes to the Guardian.
- **A continuation** is a new conversation: the step pack, the current text of the files, and the hand-off. Its counts start again. It isn't a retry and doesn't use one.
- After two continuations the edits go to the Guardian as they are. Its findings say what is missing, and the next attempt starts from them (FR-633).
- The project's token budget is checked between turns, as today.

**Example.** A step needs 100 calls. Call 80 is reached with three of four files written. The agent writes a hand-off. The continuation starts with the three files in place and writes the fourth in 15 calls. The run page shows one attempt, one continuation, 95 calls.

### 4.137 Parallel steps

Let `n` be the project's setting (1 to 3). A step is **ready** when it is pending or rejected, and all its dependencies are complete.

Two steps **clash** when they declare a common file to change, or both name the same shared resource, or one changes a file the other lists in `read`. Lockfiles, migrations, generated folders and registration files that the stack's skill lists count as shared even when a step doesn't say so. A step with no declared files clashes with every other.

**Start:** while fewer than `n` steps run and no step is blocked, start the first ready step that clashes with none running: rejected before pending, then by lowest number.

**Join** (one at a time per project):
1. The Guardian checks the step's change against the branch's newest commit.
2. The change is applied as one commit with its `Tevrin-Step-Id`, and pushed.
3. If it doesn't apply, the step is run again from the newest branch. A second failure makes it run alone. Neither uses up a Guardian retry.

A blocked step lets running steps finish, and nothing new starts. Cancelling or rolling back stops every running step and removes its worktree. Worktrees are removed after joining, and left-over ones are cleaned up when the host starts. A provider rate limit pauses new starts until it passes.

**Example.** Steps 2, 3 and 4 depend on 1. Steps 3 and 4 both change `App.tsx`. Step 5 depends on 2, 3 and 4.

| Setting | Order |
| --- | --- |
| 1 | 1, 2, 3, 4, 5 |
| 3 | 1; then 2 and 3 together (4 waits: "shares App.tsx with step 3"); 4 when 3 has joined; 5 when 2 and 4 have joined |

(The plan validator of FR-635 asks for a dependency between 3 and 4. Clash rules still hold for older plans.)

### 4.138 Stack recommendation

1. The advisor picks frontend, backend, data, hosts and origin model from the catalog, for the brief.
2. The catalog resolver rejects combinations that don't fit, as it does for a hand-picked stack.
3. **Hosts are then settled by code.** For each host layer, take the platforms the catalog allows for the chosen stack. If the Owner has a valid connection to one or more, use the advisor's favourite among those. If not, use the advisor's choice and mark it "needs a connection".
4. The advisor may not change the frontend or backend just to fit a connection, but must say when a different stack would let the user avoid a new one.
5. An option of `none` is allowed for a layer the brief doesn't need. If nothing in the catalog fits the brief, the page says so and offers **Choose the stack**.

| Brief and advisor's pick | Connections | Host |
| --- | --- | --- |
| Next.js app, host Vercel | Netlify | Netlify |
| Next.js app, host Vercel | Vercel, Netlify | Vercel |
| ASP.NET API, host Render | Vercel only (can't run it) | Render, "needs a connection" |
| ASP.NET API, host Render | Railway | Railway |
| Static site, host GitHub Pages | a connection that has expired | GitHub Pages (an invalid connection doesn't count) |

### 4.139 Approval dial, budgets, pause and take over

**Dial.** Order of choice for a run: the start request, the project's default for that pipeline, the pack's default. Only modes the pipeline declares can be picked. Changing a live run affects gates not yet opened. An open gate stays open. Tool approvals and budget gates are never skipped in any mode.

**Budget.** Tokens or cost, for one run. Checked before each stage and between agent turns. Cost counts only models with known prices; with an unknown one, only a token budget can be set.

| Event | Result |
| --- | --- |
| 80% used | one notification to Owners |
| Limit reached in an agent stage | the conversation is kept, as a tool approval keeps it; a `budget` gate opens |
| Approve, adding 50,000 tokens | the stage carries on from the same turn |
| Reject | the run is cancelled; finished artefacts stay |
| Limit of 100,000 and a single reply takes the run to 104,000 | allowed to finish, then the gate opens |

App runs have no budget unless the app sets one. The project's lifetime token budget still fails the stage, as today.

**Pause.** Paused is a flag on an active run, shown as its own status word.

| When paused during | What happens |
| --- | --- |
| an agent reply or tool call | it finishes and is stored; the next turn waits |
| a waiting gate | it can still be decided; the next stage waits for resume |
| a follow-up | the check due is skipped until resume, then runs once |
| a finished run | 409 `RUN_NOT_ACTIVE` |

Resuming a run that isn't paused, or pausing one that is, changes nothing and returns 200. A run paused for 30 days sends a reminder.

**Take over.** Allowed on a pending gate that approves an artefact, and not in an app run's hidden packs unless the artefact is an output. The new version has `author: user`, the schema and the stage's checks run on it, and a finding stops the approval with `INPUT_INVALID`. On success the gate approves the new version. A newer version made meanwhile gives 409 `CONFLICT`.

### 4.140 MCP tools

- Transport is Streamable HTTP over `https`, port 443, with the 1.0.0 §4.107 address check on **every** connection, no redirects and no proxy. Timeout 30 s per call, response up to 256 KB, at most 100 tools read per server.
- A tool's name for the model is `<server key>__<tool name>`, so two servers can't shadow each other.
- The **hash** is SHA-256 of the canonical JSON of name, title, description, input schema, output schema and annotations.
- Schemas with a remote `$ref` are refused. Descriptions over 4,000 characters are refused.
- Tevrin offers servers no sampling, roots or elicitation. A server asking for input gets a refusal, and the tool result says so.
- Text, JSON and resource text in a result are passed on as untrusted data. Images, audio and embedded files are replaced by a note.
- Tevrin sends only the configured header. It never sends a Tevrin token.

| # | Case | Outcome |
| --- | --- | --- |
| 1 | `http://mcp.acme.test` or `https://10.0.0.4/mcp` | 400 `VALIDATION` when saved |
| 2 | The address resolves to a private one at run time | stage error `TOOL_CALL_BLOCKED` |
| 3 | An allowed tool at tier `destructive` | approval gate, then the call |
| 4 | The tool says it is read-only | hint shown; tier unchanged |
| 5 | A description changed since it was allowed | stage error `MCP_TOOL_CHANGED` before any model call |
| 6 | A new tool appears on the server | ignored by runs; shown as new in the builder |
| 7 | An allowed tool is gone, or the server is down | stage error `MCP_SERVER_UNAVAILABLE`; the stage can be retried |
| 8 | The server answers with an error result | given to the model as a failed call |

### 4.141 Publisher handles and pages

**Handle:** `^[a-z0-9](?:[a-z0-9-]{1,28})[a-z0-9]$`, no `--`, unique ignoring case. Reserved: the pack slugs reserved in 1.0.0 §4.103, every top-level route name, and provider brand names. It can change once in 30 days. The old one redirects for good and is never given to anyone else. An admin's forced change doesn't count towards the 30 days.

| Handle | Result |
| --- | --- |
| `ben-fielder` | accepted |
| `Ben` | saved as `ben` |
| `ab`, `-ben`, `a--b` | 400 `VALIDATION` |
| `settings`, `tevrin`, `openai` | 409 `HANDLE_TAKEN` |
| a second change within 30 days | 409 `HANDLE_CHANGE_TOO_SOON`, naming the date |
| someone's old handle | 409 `HANDLE_TAKEN` |

**What a viewer sees.** Ana's page is on. She has one public pack, one private pack that invites `raj@acme.test`, and one unlisted pack.

| Viewer | Sees |
| --- | --- |
| Raj, verified email | public and private |
| Eve | public only, with no hint of more |
| Ana, or an admin | public and private, each labelled |
| anyone, page off or user deleted | 404 |
| signed out | the sign-in page, with no sign of whether the handle exists |

Links get `rel="nofollow ugc noopener"`. The bio is plain text. Pages carry `noindex`.

### 4.142 Notification rules

| Group | Events | In app | Email | Personal channels |
| --- | --- | --- | --- | --- |
| Waiting for you | gate opened, reminder, overdue; input needed; budget gate; tool approval | on | at once | off |
| Runs | failed, finished, paused reminder; step blocked; review finished | on | failures at once; the rest in the digest | off |
| Releases and deployments | released, failed, rolled back; deployment failed; preview ready; database and migration problems | on | failures at once; the rest in the digest | off |
| Connections and account | connection or binding lost; model retiring; new contract version; report outcome | on | at once | off |
| Security | password changed, new app connected, registration changed | always on | always on | off |

- In-app notices can be turned off per event, except Security. Email needs SMTP and a verified address; otherwise its column says what is missing.
- The digest goes out once a day at 08:00 in the user's time zone, only with unread items.
- Users aren't told about their own actions.
- Choices a user muted in 1.0.0 become "off" in every channel for that event.
- **No doubles:** for one event, deliveries are grouped by channel type and address. A personal and a project channel with the same address send one message.

| Case | Deliveries |
| --- | --- |
| Gate opens; Sam (Owner) has defaults | in app, email |
| Gate opens; Sam added a personal Slack channel for "Waiting for you"; the project posts to the same Slack address | in app, email, one Slack message |
| Run finishes; defaults | in app; in the next digest if still unread |
| Sam approves their own gate | none to Sam |

### 4.143 User sign-in for apps

| Token | Lifetime | Audience | Holds |
| --- | --- | --- | --- |
| ID token | 10 min | the app's client id | `sub` (the user's id), and with scope: `name`, `preferred_username` (handle, if the page is on), `picture`, `email`, `email_verified` |
| Access token | 30 min | `auth`'s userinfo endpoint | the same claims on request |
| Refresh token | 30 days, replaced on use | `auth` | opaque |

A user's token doesn't work at the consumer API. An app that wants runs per user passes `sub` as its `subject`.

| Request | Answer |
| --- | --- |
| Registered address, S256 challenge, `openid email` | consent, then a code |
| `https://app.test/cb/` when `https://app.test/cb` is registered | error page; no redirect |
| No `code_challenge`, or `plain` | `invalid_request` |
| `scope=openid pack:coach` | `invalid_scope` (packs stay with client credentials) |
| A code used twice | `invalid_grant`, and tokens from the first use end |
| A used refresh token | `invalid_grant`, and the chain ends |
| `http://127.0.0.1:53211/cb` for a native client registered with `http://127.0.0.1/cb` | accepted on any port |
| An assertion signed by a registered key, 4 minutes to expiry | accepted |
| The same assertion again, or one valid for an hour | 401 `invalid_client` |
| A disabled app | `unauthorized_client` |

### 4.144 The Tevrin MCP server

Two addresses on the consumer host: `/mcp/docs` (open) and `/mcp` (signed in). Both are stateless.

| Tool | Scope | Does |
| --- | --- | --- |
| `search_docs`, `get_doc`, `get_skill` | none | docs and the integration skill |
| `list_apps`, `list_workflows` | `mcp:read` | the user's apps, and the workflows each may use |
| `get_workflow_contract` | `mcp:read` | §4.145 for an app and workflow |
| `validate_input` | `mcp:read` | checks a sample against an input schema |
| `get_run`, `list_artifacts`, `get_artifact` | `mcp:read` | a run of the user's apps, as the consumer API shows it |
| `start_test_run` | `mcp:run` | starts a run as the app, with subject `mcp-test` |

- The limits of 1.0.0 §4.113 apply, and at most 20 test runs a day per app. The app's own LLM connection pays, and the tool's description says so.
- Artefact text comes back marked as untrusted data.
- Nothing decides gates, answers inputs, cancels, or reads or changes secrets and access.

| Call | Result |
| --- | --- |
| `/mcp` with no token | 401 with `WWW-Authenticate` naming the resource metadata |
| A token issued for the consumer API | 401 |
| `start_test_run` with only `mcp:read` | 403 `insufficient_scope`, naming `mcp:run` |
| `get_run` for another user's app | not found |
| `start_test_run`, app without access to the workflow | error `ACCESS_REVOKED` or not found, as 1.0.0 §4.111 |

### 4.145 The workflow contract

A JSON artefact, written from a published version, with keys in a fixed order:

```json
{
  "workflow": { "slug": "acme-triage", "version": "1.2.0", "title": "Acme triage" },
  "scope": "pack:acme-triage",
  "endpoints": { "token": "https://auth.tevrin.dev/connect/token", "api": "https://api.tevrin.dev/v1" },
  "pipelines": [{
    "id": "triage",
    "inputs": [{ "key": "ticket", "format": "json", "schema": { "type": "object" } }],
    "gates": [{ "stage": "review", "decides": "Whether the reply is sent", "modes": ["strict"] }],
    "artifacts": [{ "key": "reply", "format": "markdown", "schema": null }]
  }],
  "secrets": [{ "name": "CRM_TOKEN", "required": true, "hosts": ["api.acme.test"] }],
  "webhookEvents": ["run.started", "run.completed", "run.failed", "run.cancelled", "run.vetoed", "gate.pending", "gate.decided", "input.required"]
}
```

- The same function serves this, the MCP tool and the setup prompt. It reads only what 1.0.0 FR-491 already shows a consumer.
- **Who gets what in Build:** refinement gets titles, inputs and gates. Specification, planning and review get all of it. Execution gets it only for steps whose `covers` or `sections` touch the integration, with the skill.
- **Differences** between two versions are listed as: inputs added, removed, or changed; newly required fields; gates; artefacts; secrets. A change that can break an app is marked: a removed item, a new required input or field, or a new required secret.

## 5. Data

1.0.0's conventions stay: `Guid.CreateVersion7()` keys, UTC `timestamptz`, enums as strings, secrets protected by Data Protection. New JSON fields in snapshots and definitions are written **only when set**, so existing hashes stay valid.

| Entity (table) | Change | Constraints | PR | Notes |
| --- | --- | --- | --- | --- |
| all | one baseline migration | reuses the last 1.0.0 id | 1 | §4.128 |
| UserPreferences (`user_preferences`) | `user_id` (PK), `theme`, `timeline_verbosity`, `time_zone`, `updated_at` | | 2 | FR-590, §4.142 |
| UserAvatar (`user_avatars`) | `user_id` (PK), `content` (bytea), `content_hash`, `updated_at` | ≤ 100 KB stored | 2 | FR-589; deleted with the user |
| UserNotificationRule (`user_notification_rules`) | `user_id`, `event`, `in_app`, `email` (`off`, `now`, `digest`) | unique (`user_id`, `event`) | 2 | replaces the mute list; only choices that differ from the default are stored |
| UserNotificationChannel (`user_notification_channels`) | `id`, `user_id`, `type`, `target`, `secret_encrypted?`, `events` (jsonb), `created_at` | ≤ 5 per user | 2 | FR-592 |
| ProjectLlmConnection (`project_llm_connections`) | `project_id`, `provider`, `credential_id`, `bound_by_user_id` | unique (`project_id`, `provider`) | 3 | holds the connections for providers other than the project's default; the default provider's connection stays on the project's LLM settings (D-1.1.0-29) |
| ProjectLlmSettings | `models_by_agent` becomes `{ agent: { provider, model } }` | | 3 | old values are given the project's provider; values equal to the old configured default are removed (FR-606) |
| LlmCredential | `provider` accepts the new ones | | 3 | |
| AgentRun (`agent_runs`) | + `cached_input_tokens?`, `cache_write_tokens?`, `continuation_of?`; `cost_estimate` becomes nullable (null = cost unknown, FR-602) | | 3, 6 | null on old runs; DTOs keep `costEstimate` as a number (0 when unknown) and add `usage.cost` and `costUnknown` |
| PackAgent (`pack_agents`) | + `provider?` | | 3 | |
| PipelineRun (`pipeline_runs`) | takes the Build state still held only on the project (extra review cycles) | | 4 | FR-614 |
| Project (`projects`) | phase, status, checkpoint and review columns: unused and nullable in PR 4, **dropped in PR 7**; `approval_mode` stays as the default mode of engine and app projects until `pipeline_defaults` (D-1.1.0-32) | | 4, 7 | FR-615 |
| Pack (`packs`) | + `origin_pack_id?`, `origin_version_id?`, `origin_content_hash?`, `reuse_policy` | default `none` | 5, 8 | a copy's row belongs to its engine project |
| PackRule (`pack_rules`) | `type` adds `render` | | 5 | |
| ExecutionStep (`execution_steps`) | + `sections`, `reads`, `shared` (jsonb), `base_commit?`, `checkpoint_ref?`, `hand_off?`, `continuations`, `join_failures` (default 0) | | 6 | edits are kept as a commit on a private ref in the working copy; `sections`, `reads` and `shared` are null when the plan doesn't declare them, which differs from an empty list |
| Project | + `max_parallel_steps` (default 1), `max_step_tool_calls` (default 80) | 1–3; 40–200 | 6 | |
| Jobs | + `step_id?`; the unique index of active execution jobs is per step | unique (`project_id`, `step_id`) while active, where two jobs without a step count as the same | 6 | no foreign key: a job may outlive its step |
| StageExecution (`stage_executions`) | + `input_versions`, `checks` (jsonb) | | 7 | FR-647; null on old stages |
| PipelineRun | + `paused_at?`, `paused_by?`, `budget` (jsonb), `source_run_id?` | | 7 | `paused` isn't a generic status |
| PipelineDefault (`pipeline_defaults`) | `project_id`, `pipeline_id`, `approval_mode?`, `budget?` | unique pair | 7 | FR-652, FR-653 |
| Artifact | + `taken_over_from?` | | 7 | the version the user edited |
| PackMcpServer (`pack_mcp_servers`) | `pack_id`, `key`, `title`, `url`, `header_name?`, `secret_name?`, `tools` (jsonb: name, description, schemas, hash, tier), `xmin` | unique (`pack_id`, `key`); ≤ 5 per pack, ≤ 40 allowed tools in all | 8 | |
| PublisherProfile (`publisher_profiles`) | `user_id` (PK), `handle` (citext), `display_name`, `bio`, `links`, `pinned_pack_ids` (jsonb), `accent`, `enabled`, `hidden_by_admin`, `handle_changed_at` | `handle` unique | 8 | |
| HandleHistory (`publisher_handle_history`) | `handle` (PK, citext), `user_id?`, `released_at` | never reused | 8 | kept after a user is deleted, without the user |
| ContentReport (`content_reports`) | `id`, `reporter_id`, `subject_type`, `subject_id`, `reason`, `status`, `created_at`, `closed_by?` | 5 a day per user | 8 | |
| DeveloperApp (`developer_apps`) | + `user_sign_in`, `client_type`, `registration_token_hash?` | | 9 | redirect addresses, keys, consents and refresh tokens live in the OpenIddict tables |
| ClientAssertionUse (`client_assertion_uses`) | `client_id`, `jti`, `expires_at` | unique pair | 9 | pruned after expiry |
| BuildProjectApp (`build_project_apps`) | `project_id`, `app_id`, `pack_id`, `pack_version_id`, `linked_by`, `linked_at` | unique (`project_id`, `app_id`, `pack_id`); one app per project | 10 | |

Retention: avatars, rules, channels, profile and reports by a user go when the user is deleted. Worktrees and checkpoints go when a step joins or the project is deleted.

## 6. API

Changes to `api` are additive, **except the two removals marked Breaking** (D-1.1.0-1). The contracts and clients are regenerated, never edited.

**`api`**

| Method | Route | Purpose | Errors | Auth |
| --- | --- | --- | --- | --- |
| PATCH | `/api/auth/me` | adds `name` | `VALIDATION → 400` | browser session |
| PUT, DELETE | `/api/me/avatar` | upload, remove | `AVATAR_INVALID → 400` | browser session |
| GET | `/api/avatars/{hash}` | a picture | `NOT_FOUND → 404` | signed in |
| GET, PUT | `/api/me/preferences` | theme, verbosity, time zone | `VALIDATION → 400` | browser session |
| GET, PUT | `/api/me/notification-rules` | the event and channel table; the old preferences route stays, mapped onto it | `VALIDATION → 400` | signed in |
| GET, POST, PATCH, DELETE | `/api/me/notification-channels[/{id}]`, `/{id}/test` | personal channels | `VALIDATION → 400`, `LIMIT_EXCEEDED → 409`, `RATE_LIMITED → 429` | browser session |
| GET | `/api/me/connections/llm/{id}/models` | models a key can use | `CREDENTIAL_INVALID → 409`, `LLM_PROVIDER_UNAVAILABLE → 503` | owner of the key |
| GET, PATCH | `/api/projects/{id}/settings/llm` | adds `connections` and `agents: { key: { provider, model } }`; the old `modelsByAgent` is still read and accepted in 1.1.x | `PROVIDER_NOT_CONFIGURED → 409`, `MODEL_UNAVAILABLE → 409` | Viewer / Owner |
| ~~all~~ | ~~`/api/projects/{id}/gates…`~~ | **Breaking:** removed for `/api/pipeline-runs/{runId}/gates…` | 404 | |
| ~~all~~ | ~~`/api/projects/{id}/runs…`~~ | **Breaking:** removed for the engine's routes | 404 | |
| GET | `/api/pipeline-runs/{runId}/agent-runs`, `…/agent-runs/{agentRunId}` | the run's agent runs (filter `agent`, `page`, `limit`) with tokens, usage, tool calls and output; replaces the Build runs routes (D-1.1.0-31) | `VALIDATION → 400`, `NOT_FOUND → 404` | Viewer |
| GET | `/api/projects/{id}/pipeline-gates` | every gate of every run of the project, newest first; optional `status`; `limit` 1–500, default 200 | `VALIDATION → 400`, `NOT_FOUND → 404` | Viewer |
| GET | `/api/agent-runs/{agentRunId}` | one agent run by its id, with the pipeline run it belongs to | `NOT_FOUND → 404` | Viewer of its project |
| GET | `/api/waiting` | pending gates and inputs | | signed in |
| GET | `/api/packs/built-ins` | the official packs' built-in checks and steps (FR-622): key, pack, kind `guard` or `handler`, description, input artifacts, outside providers, and why it is not a rule | | signed in |
| GET | `/api/engine-projects/{id}/pack/summary` | the Pack page, for any pack | `NOT_FOUND → 404`, `PROJECT_KIND_MISMATCH → 409` (a Build project: the SDLC has no Pack page) | Viewer |
| POST | `…/pack/discard-changes` | follow the origin again; body `{ version }`, the copy's version from the summary (D-1.1.0-41); browser session only, like the secret routes | `CONFLICT → 409`, `PROJECT_KIND_MISMATCH → 409` (not a copy) | Owner |
| POST | `…/pack/update` | move to a newer version | `CONFLICT → 409`, `PACK_VERSION_UNAVAILABLE → 409` | Owner / Contributor |
| all writes | `…/pack/{component}` | make a project copy when needed | + `PACK_REUSE_NOT_ALLOWED → 403`, `PACK_INVALID → 409` (a first save that would leave a copy that can't run) | Contributor |
| PUT | `…/pack/listing` | adds `reusePolicy` | + `PACK_NOT_PUBLISHABLE → 409` | Owner |
| POST | `/api/engine-projects` | `source: { type: "marketplace", slug, version? }` | `PACK_REUSE_NOT_ALLOWED → 403`, `NOT_FOUND → 404` | any user |
| GET, POST, PUT, DELETE | `…/pack/mcp-servers[/{key}]`, `/{key}/tools/refresh`, `/{key}/tools/{name}/test` | MCP servers | `VALIDATION → 400`, `LIMIT_EXCEEDED → 409`, `MCP_SERVER_UNAVAILABLE → 502`, `TOOL_CALL_BLOCKED → 400`, `RATE_LIMITED → 429` | Viewer / Contributor |
| POST | `/api/pipeline-runs/{runId}/retry` | now also reopens a failed run | `RUN_NOT_ACTIVE → 409`, `RUN_ALREADY_ACTIVE → 409` | Contributor |
| POST | `/api/pipeline-runs/{runId}/rerun` | FR-650 | `PACK_VERSION_UNAVAILABLE → 409`, `INPUT_INVALID → 400` | Contributor |
| POST | `/api/pipeline-runs/{runId}/pause`, `/resume` | FR-654 | `RUN_NOT_ACTIVE → 409`, `RUN_CONTROLLED_BY_HOST → 409` (Build) | Owner |
| PATCH | `/api/pipeline-runs/{runId}` | approval mode, budget | `VALIDATION → 400`, `RUN_NOT_ACTIVE → 409` | Owner |
| POST | `/api/pipeline-runs/{runId}/gates/{gateId}/take-over` | `{ content, comment?, baseVersion }` | `GATE_NOT_PENDING → 409`, `INPUT_INVALID → 400`, `CONFLICT → 409` | Owner |
| GET, PUT | `/api/projects/{id}/pipelines/{pipelineId}/defaults` | default mode and budget | `VALIDATION → 400` | Viewer / Owner |
| PATCH | `/api/projects/{id}` (Build) | `maxParallelSteps`, `maxStepToolCalls` | `VALIDATION → 400` | Owner |
| POST | `/api/projects/{id}/analysis/run` | adds `mode: "recommend"` | `STACK_PROFILE_INVALID` on the run | Owner |
| GET, PUT | `/api/me/publisher-profile` | FR-666 | `VALIDATION → 400`, `HANDLE_TAKEN → 409`, `HANDLE_CHANGE_TOO_SOON → 409` | browser session |
| GET | `/api/publishers/{handle}` | the page; an old handle answers with the new one | `NOT_FOUND → 404` | signed in |
| POST | `/api/reports` | report a page or listing | `RATE_LIMITED → 429`, `NOT_FOUND → 404` | signed in |
| GET, POST | `/api/admin/reports[/{id}/close]`, `/api/admin/publishers/{userId}/hide`, `/show`, `/handle` | FR-668 | `NOT_FOUND → 404` | admin |
| GET, PUT | `/api/apps/{appId}/sign-in` | redirect addresses, scopes, client type | `VALIDATION → 400` | owner, browser session |
| GET, POST, DELETE | `/api/apps/{appId}/keys[/{kid}]` | public keys | `VALIDATION → 400`, `LIMIT_EXCEEDED → 409` | owner, browser session |
| GET, DELETE | `/api/me/connected-apps[/{id}]` | FR-672 | `NOT_FOUND → 404` | browser session |
| GET, PUT, DELETE | `/api/projects/{id}/linked-app` | link, choose workflows, unlink | `NOT_FOUND → 404`, `ACCESS_REVOKED → 403`, `LIMIT_EXCEEDED → 409` | Viewer / Owner and app owner |
| POST | `/api/projects/{id}/linked-app/credentials` | `{ targetIds[] }`; answers per target | `DEPLOYMENT_NOT_CONFIGURED → 409`, `PLATFORM_ERROR → 502` | as above, browser session |
| POST | `/api/projects/{id}/linked-app/contract/accept` | FR-686 | `CONFLICT → 409` | Owner |

**`auth`:** `/connect/authorize` and `/connect/token` serve registered apps and coding agents (adds `refresh_token`, `private_key_jwt`); new `/connect/userinfo`, `/connect/revoke`, `/connect/register/{clientId}` (GET, PUT, DELETE), `/account/consent`, `/account/password` and `/.well-known/oauth-authorization-server`. Errors are OAuth values, not `errorCode`s.

**`consumer-api`:** starting a run accepts `approvalMode` (exists) and `budget`; runs gain `paused`; new `POST /v1/runs/{runId}/pause`, `/resume` and `/gates/{gateId}/take-over`, with the errors above. New webhook events: `run.paused`, `run.resumed`, `budget.reached`. `/mcp`, `/mcp/docs` and `/.well-known/oauth-protected-resource/mcp` aren't part of `consumer-api.json`.

### Error codes

New codes. Existing ones keep their meaning.

| Code | Status | Meaning | User-facing copy |
| --- | --- | --- | --- |
| `AVATAR_INVALID` | 400 | The picture has the wrong type, is too large, is animated or can't be read | "Use a JPEG, PNG or WebP picture up to 2 MB." |
| `MODEL_UNAVAILABLE` | 409 | A chosen model is retired or the key can't use it; `detail` names the agent and model | "{model} isn't available. Choose another model for {agent}." |
| `RENDER_FAILED` | — (stage error) | A template couldn't be filled in | "The document couldn't be built. Check the template and its inputs." |
| `PACK_REUSE_NOT_ALLOWED` | 403 | The publisher doesn't allow this use | "The publisher doesn't allow this. You can still use the pack as they've set." |
| `PACK_NOT_PUBLISHABLE` | 409 | The pack is a copy that may not be published or exported | "This is an edited copy, so it can't be published." |
| `MCP_SERVER_UNAVAILABLE` | 502 / stage error | The MCP server didn't answer, or no longer has an allowed tool | "The MCP server couldn't be reached. Try again." |
| `MCP_TOOL_CHANGED` | — (stage error) | A tool's definition differs from the one allowed | "A tool changed since it was allowed. Review it under Tools, then retry." |
| `HANDLE_TAKEN` | 409 | The handle is in use, was used before or is reserved | "That handle isn't available." |
| `HANDLE_CHANGE_TOO_SOON` | 409 | The handle changed less than 30 days ago; `detail` has the date | "You can change your handle again on {date}." |

`MISSING_SECTIONS`, `PROVIDER_NOT_CONFIGURED`, `SECRET_REQUIRED`, `STACK_PROFILE_INVALID`, `LIMIT_EXCEEDED` and the rest are reused. The frontend maps new codes in `src/lib/errors` (rule 4).

## 7. Pages and UI

### 7.1 Routes

| Route | Page | Content | States |
| --- | --- | --- | --- |
| `/settings` | Settings | goes to `/settings/profile` | |
| `/settings/profile`, `/security`, `/appearance` | Account | name, picture, email, commit credit; password link, connected apps; theme | no SMTP · picture refused |
| `/settings/notifications` | Notifications | the §4.142 table, personal channels, links to project channels | email not set up · no channels |
| `/settings/connections` | Connections | five cards (FR-593) | loading · empty per card · invalid key |
| `/settings/tokens` | API tokens | as today | empty |
| `/settings/publisher` | Publisher page | form, preview, on/off (PR 8) | off · hidden by an admin (with the reason) |
| `/account`, `/connections`, `/account/connections` | redirects | to `/settings/profile` and `/settings/connections`, with their query | |
| `/u/[handle]` | Publisher page | FR-667 | no packs yet · not found |
| `/engine/[id]/pack` | Pack | summary of any pack (FR-626) | incomplete draft · copy banner · hidden parts (`use`) |
| `/engine/[id]/{agents,templates,tools,rules,flows,pipelines}` | Builder | also for official packs and copies | following the official pack · edited copy · not allowed by the publisher |
| `/engine/[id]/publish` | Publish | adds reuse policy | can't be published (why) |
| `/build/new` | Wizard | stack step (FR-641); link an app (PR 10); models per agent from any provider | |
| `/build/[id]/analysis` | Analysis | also the stack recommendation (FR-644) | running · nothing fits · connections missing · approved |
| `/build/[id]/execution` | Execution | several running steps, waiting reasons, usage | one at a time · blocked |
| `/build/[id]/settings/…` | Settings | LLM per agent; Execution (tool limit, parallel steps with a plain note on cost and speed); Linked app | |
| `/gates` | Waiting for you | gates and inputs | nothing waiting |
| `/apps/[appId]/sign-in` | Sign-in | redirect addresses, keys, registration token | off |
| `/admin/reports` | Reports | FR-668 | empty |

`scripts/ci/app-routes.txt` is updated with each PR that adds or moves a page.

### 7.2 Shape

Base radius 10 px. Derived: 6 (tags, small chips), 8 (menu items, inner parts), 10 (buttons, fields, alerts), 14 (cards, menus, table container), 18 (dialogs, sheets). Pills only for status and avatars. **Nested corners:** inner radius = outer radius − the gap between them, never below 0. Controls stay at least 40 px high, and pointer targets at least 24 × 24 px.

Avoid: gradients, coloured glows, a card around every block, rounded table rows, and indigo as decoration.

### 7.3 Collapsible navigation

- A group heading is a button with `aria-expanded`, following the disclosure pattern. It isn't a `menu`.
- Groups start open, except Admin. A choice is kept in the `tevrin.nav` cookie, which the shell reads on its first render, so no frame shows the wrong state (D-1.1.0-24).
- The group with the current page opens on load whatever the cookie says, and the user can close it.
- A closed group shows the sum of its badges.
- In the icon rail, groups show dividers, not headings.
- Open and close animate for at most 200 ms, and not at all with reduced motion.

### 7.4 Rules for the new pages

- The app follows the 1.0.0 status words and gate cards. Word for a paused run: **Paused**. A budget gate reads "Continue past the budget?", with **Add to budget** and **Stop the run**.
- The stack recommendation reads as a short list, one row per layer: choice, reason, alternatives, and **Connected** or **Needs a connection** with its button.
- A copy banner reads "You're editing your own copy of {pack}. The original doesn't change."
- The consent page names the app and its owner first, then what it will see. **Cancel** is as prominent as **Allow**.

Devices: desktop first. Settings, publisher, marketplace and run pages work at 360 px. Accessibility: WCAG 2.2 AA. The axe spec adds the Settings pages, the Publisher page, the Pack page of a user pack, and the pages D-1.0.0-105 left as manual checks, with a seeded user pack and app.

## 8. Non-functional requirements

- **Performance:** the `/` bundle stays ≤ 200 KB gzipped. The Pack page summary answers in under 500 ms for the largest allowed pack. Three parallel steps stay within the `api` host's memory limit, measured in FR-639.
- **Security:** every outside call made for a user goes through the one address check (tools, data sources, MCP, webhooks). Anything an MCP server, tool, artefact or linked app says is data, never instructions. App secrets go only from memory to the host's API.
- **Privacy:** upgrading, signing in and publishing reveal no email address. Publisher pages are opt-in. No prompt text reaches a provider other than the one chosen for that agent.
- **Observability:** metrics per provider for tokens by kind, cache share, errors and latency; limit hits and continuations per step; MCP calls by outcome. No keys, prompts or tool content in logs.
- **Reliability:** each PR can be rolled back to the one before without data loss. PR 7 drops columns only after PR 4 has been live on every environment that has it.

### 8.1 LLM providers (researched 2026-12-16)

- **OpenAI:** current models limit tool calling on Chat Completions, so Responses is needed ([migration guide](https://developers.openai.com/api/docs/guides/migrate-to-responses)). Top-level `instructions` are billed uncached on the newest models ([caching](https://developers.openai.com/api/docs/guides/prompt-caching)).
- **xAI:** Chat Completions is deprecated ([docs](https://docs.grok.com/developers/model-capabilities/legacy/chat-completions.md)). **Gemini:** [models](https://aistudio.google.com/docs/models), [pricing](https://aistudio.google.com/docs/pricing). **Mistral:** [pricing](https://docs.mistral.ai/inference/pricing). **OpenRouter:** [quickstart](https://openrouter.ai/docs/quickstart.md); keys are checked with `GET /key`, as its model list is public.
- **Anthropic:** [models](https://platform.claude.com/docs/en/models/overview), [pricing](https://platform.claude.com/docs/en/about-claude/pricing). The newest models refuse a forced tool call and a non-default temperature, so adapters send neither.
- **Meta:** its API terms, §3.1 and §10.1(i), forbid sharing a key with a third party, and access through a proxy, without written permission ([terms](https://dev.meta.ai/legal/terms-of-service)). The other new providers' terms weren't reviewed on this point (Q2).

### 8.2 MCP and agent skills (researched 2026-12-16)

- Current specification: [2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/changelog) (stateless; HTTP+SSE deprecated). The official C# SDK, 2.4.1, takes a custom `HttpClient`, so the address check covers all its calls ([source](https://github.com/modelcontextprotocol/csharp-sdk/blob/main/src/ModelContextProtocol.Core/Client/HttpClientTransport.cs)).
- Tool annotations must be treated as untrusted ([spec](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)), and OWASP advises pinning the whole definition by hash ([cheat sheet](https://cheatsheetseries.owasp.org/cheatsheets/MCP_Security_Cheat_Sheet.html)).
- OpenIddict 7.10.1, already in use, supports public clients, PKCE and resource indicators. It has no client metadata documents ([#2552](https://github.com/openiddict/openiddict-core/issues/2552)) and no open registration ([#2404](https://github.com/openiddict/openiddict-core/issues/2404)), hence pre-registered clients.
- Agent Skills is an open format ([spec](https://agentskills.io/specification)). The well-known address is a draft, and tools read both paths ([source](https://github.com/vercel-labs/skills/blob/main/src/sources/wellknown.ts)). Serving skills over MCP is in beta, so the server offers `get_skill` as a plain tool.

### 8.3 Agent context and parallel steps (researched 2026-12-16)

- Cached input costs about 0.025 to 0.1 of the normal price on the providers checked. This is the largest saving for the least risk.
- Removing old tool results cut cost by about half in four of five setups in [one study](https://arxiv.org/html/2508.21433v3), but each removal also rewrites the cache, so it is done rarely and in one batch.
- Showing an agent its remaining budget helped in [web-search tests](https://arxiv.org/html/2511.17006v1), not yet shown for coding.
- Parallel coding agents ranged from [2.1× faster and 35% cheaper](https://arxiv.org/html/2606.00953) when files were grouped by dependency, to [2.3× slower and 4.3× the cost](https://arxiv.org/html/2603.21489v1). Hence: off by default, no shared files, at most three, and FR-639.
- No controlled test of sending cited sections instead of the whole spec was found. FR-639 measures it.

### 8.4 Marketplaces and modern app UI (researched 2026-12-16)

- [Agensi](https://www.agensi.io/): worth taking are its requirements and known-limitations sections, handles with a 30-day limit, and an order that puts facts first. Not taken: followers, scores, and a "verified" badge granted on the first listing. Its old addresses stop working after a rename; Tevrin's redirect.
- [GitHub](https://docs.github.com/en/account-and-profile/concepts/username-changes) lets someone else claim an old name. Tevrin doesn't.
- Radii: the shadcn/ui base is 10 px ([theming](https://ui.shadcn.com/docs/theming)); Geist uses 6 and 12 ([materials](https://vercel.com/geist/materials)). Disclosure navigation follows the [WAI-ARIA pattern](https://www.w3.org/WAI/ARIA/apg/patterns/disclosure/examples/disclosure-navigation/).

## 9. Architecture and environments

### 9.1 Assemblies (target)

```mermaid
flowchart TB
  subgraph hosts [Hosts]
    API[Tevrin.Api]
    AUTH[Tevrin.Auth]
    CON["Tevrin.ConsumerApi<br/>/v1 · /mcp · /mcp/docs"]
  end
  HOSTING[Tevrin.Hosting]
  PLAT[Tevrin.Platform] --> PLATD[Tevrin.Platform.Domain]
  PACKS["Tevrin.Packs<br/>one folder per official pack"]
  DOM["Tevrin.Domain<br/>incl. Sdlc/"]
  INF["Tevrin.Infrastructure<br/>Persistence · Git · deployments"]
  subgraph engine [Engine]
    EAPI[Tevrin.Engine.Api] --> ERT["Tevrin.Engine.Runtime<br/>LLM adapters · tools · MCP client"] --> ED[Tevrin.Engine.Domain]
  end
  API --> HOSTING & PLAT & PACKS & EAPI & DOM & INF
  AUTH --> HOSTING & PLAT
  CON --> HOSTING & PLAT & PACKS & EAPI
  PLAT --> ERT & INF
  PACKS --> ERT
  DOM --> ED
  INF --> DOM & ERT
```

Twelve projects (seven source, five test) become two, so the solution loses ten. New packages: `ModelContextProtocol` and `ModelContextProtocol.AspNetCore` 2.4.x (Apache-2.0), and `SkiaSharp` (MIT) for pictures. Versions are pinned at build.

### 9.2 What the survey found

| Finding | Evidence | Action |
| --- | --- | --- |
| Build state is stored twice | `projects` columns and `pipeline_runs`, copied by `PipelineRunSyncInterceptor` (in a 474-line file); 17 folders read the project's phase | FR-614. **PR 4 (M128):** the interceptor and lazy backfill are gone; state lives only on the run. Lines removed: `Infrastructure/Persistence` −372, `Api/Features` −369, `Api/Pipelines` −110, `Api/Agents` −48, `Domain/Entities` −16; 953 removed and 1,163 added outside migrations (explicit run starts, `BuildState`, the start-up check) |
| Duplicate routes | `/api/projects/{id}/gates` calls the same `GateService` as the engine's route | FR-611, FR-612. **PR 4 (M127):** removed |
| What `Tevrin.Api/Agents` still holds | after PR 4 every type in it has a caller: the SDLC stage hooks, the agent job handlers registered in `Jobs/SdlcJobHandlers.cs`, the execution handler and repo tools | FR-616: nothing left to delete there |
| 21 compiled items left in the official packs | D-1.0.0-58's exact wording and order rule | FR-621 |
| No prompt caching at all; cached tokens ignored | no `cache_control` in the code; only `input_tokens` and `output_tokens` are read | FR-604, FR-605 |
| Every step gets the whole request, spec and plan, on every turn | `SdlcExecutionStageHandler.RequestAsync` | FR-628 |
| 25 tool calls and 28 turns, fixed in code | `RepoToolLimits.cs`, `LlmTools.cs` | FR-631 |
| A rejected or failed step starts from nothing | `RetryFeedback`; whole files returned at the end | FR-630, FR-632, FR-633 |
| Refinement ignores the default model | creation copies `IdeaRefinement: claude-sonnet-5-5` from configuration into the project | FR-606 |
| Engine settings list Build agents | the page reuses the Build `LlmTab` | FR-608 |
| A model with no price costs 0 | `PriceOf`; seven catalog models | FR-602 |
| Lookalike logos, and no GitHub icon | `platform-logos.tsx`, `github-connection-section.tsx` | FR-594 |
| An app's secret can't be copied to a host | only OpenIddict's hash is stored | FR-685 makes a new one |

### 9.3 Environments

As 1.0.0 §9.5, with no new service or domain.

- **Configuration:** `Llm__Providers__{Gemini,Xai,Mistral,OpenRouter}__Enabled`, `Llm__ToolLoop__*`, `Auth__McpAudience`, `Consumer__Mcp__Enabled`, and the coding agents' client ids and redirect addresses. `.railway/railway.ts` adds catalog models by position (index 7 and 2) today; those entries go, as the catalog now holds them.
- **Deploy order** stays `api`, `auth`, `web`, `consumer-api`. PR 4 removes routes the old web app calls, so its pages may show an error for the minute between the two deploys. PR 4 also turns on gate reminders for engine and app projects: on the first sweep after it deploys, every engine or app gate already pending over 24 hours gets one reminder, and over 72 hours one overdue notice, including stale gates from 1.0.0.
- **Disk:** up to three worktrees per running project on `api`'s `/data` volume. The host refuses to start a parallel step below 1 GB free and runs steps one at a time.
- **Email:** optional, as before.
- **Seed data (Development and E2E):** adds a user pack with an in-process fake MCP server, an edited official copy, a publisher page, and a linked Build project.
- **Agents' autonomy** is unchanged: `preview` only.
- **Frozen files:** agents are denied edits to snapshots, golden prompts and generated files. FR-640's commit needs Ben to allow it in the session.

## 10. Decisions and assumptions

| # | Decision / assumption | By | Status |
| --- | --- | --- | --- |
| D-1.1.0-1 | SDLC slimming goes as far as one state store: `Tevrin.Pack.Sdlc` removed, duplicate gate and run routes removed (a breaking API change), gate reminders shared, `pipeline_runs` the only state. Execution, review and release logic stay host code, and snapshots must match. Answers 1.0.0 Q7 | Ben (interview) | agreed |
| D-1.1.0-2 | Official packs: relaxed parity, convert most, and keep the rest as named built-ins in one `Tevrin.Packs` project. Answers 1.0.0 Q12 | Ben (interview) | agreed |
| D-1.1.0-3 | Re-recording the code generator's golden prompt and the affected snapshots is approved, only for those files and in a commit of its own. Parallel steps are a project setting, off by default, up to 3, in separate worktrees, joined one at a time | Ben (interview) | agreed |
| D-1.1.0-4 | New providers: Gemini, Grok, Mistral and OpenRouter. A direct Meta connection waits for Meta's written permission | Ben (interview) | agreed |
| D-1.1.0-5 | Coding agents get one skill plus a Tevrin MCP server with open docs tools and signed-in account tools. They can't approve gates. They sign in with pre-registered client ids | Ben (interview) | agreed |
| D-1.1.0-6 | Linking a Build project to an app gives its agents the contract and the skill, and can set the app's credentials on the host after the Owner confirms. Agents never see the secret | Ben (interview) | agreed |
| D-1.1.0-7 | 1.1.0 also includes Sign in with Tevrin, client management (RFC 7592, `private_key_jwt`), the migration squash, and marketplace packs in engine projects. For the last, the publisher chooses: none, use but not edit, edit but not publish changes, or edit and publish changes | Ben (interview) | agreed |
| D-1.1.0-8 | Publisher pages are for signed-in users, as the marketplace is | Ben (interview) | agreed |
| D-1.1.0-9 | The API gaps and run controls 1.0.0 left are all included (§3.7) | Ben (brief) | agreed |
| D-1.1.0-10 | The baseline reuses the last 1.0.0 migration id, so no history surgery is needed | Claude | assumed |
| D-1.1.0-11 | A project follows the official pack until its first edit, which makes the copy. The alternative, copying at creation, would freeze every project on today's version | Claude | assumed |
| D-1.1.0-12 | Reuse policy starts at "Not allowed" for existing and new listings, so no publisher's prompts are exposed without a choice | Claude | assumed |
| D-1.1.0-13 | A project copy never uses the publisher's secret values | Claude | assumed |
| D-1.1.0-14 | The code generator edits through tools instead of returning whole files. This goes beyond the brief: it is what lets a step keep its work when it reaches a limit, and it cuts output tokens | Claude | assumed |
| D-1.1.0-15 | Default limits of 80 calls, 60 turns and 2 continuations are a starting point, to be tuned from FR-639 | Claude | assumed |
| D-1.1.0-16 | The migration removes a stored refinement model equal to the old configured one. It can't tell a deliberate identical choice apart, so the upgrade page says how to set it again | Claude | assumed |
| D-1.1.0-17 | Adapters stay on `HttpClient` behind `ILlmProvider`, not vendor SDKs, so streaming, retries, redaction and recorded tests stay in one place | Claude | assumed |
| D-1.1.0-18 | The MCP server runs in the consumer host, so there is no new service to pay for | Claude | assumed |
| D-1.1.0-19 | Sending credentials to a host makes a new secret, because Tevrin can't read the old one. An app already live elsewhere would stop, so the confirmation says so | Claude | assumed |
| D-1.1.0-20 | Theme leaves the user menu. The command palette keeps its theme commands, and public pages keep their control | Claude | assumed |
| D-1.1.0-21 | Passwords are changed on `auth`, as 1.0.0 promises that none reaches the web domain. Email addresses can't be changed yet | Claude | assumed |
| D-1.1.0-22 | Pictures are kept in the database. 256 px WebP files are small, and the app has no object store | Claude | assumed |
| D-1.1.0-23 | "No stack (general)" goes for new projects only. Analysis still offers it for an imported repository whose stack isn't supported (0.5.0 FR-178) | Claude | assumed |
| D-1.1.0-24 | The sidebar's open groups are read from the cookie on the shell's first client render, not drawn by the server. Pages are client components (D-V3-2) and the shell renders only once the user has loaded, so no frame shows the wrong state. An async server layout would break that pattern for no visible gain | Claude (M121) | assumed |
| D-1.1.0-25 | A password change ends the user's other web sessions and revokes their refresh tokens (FR-588). Personal API tokens, consumer-host access tokens (checked locally, so valid until they expire, at most their lifetime) and open live-update connections are not ended; the user revokes tokens on the API tokens page. There is no self-service password reset, so the notice email tells a user who didn't make the change to contact their instance admin | Claude (M122) | assumed |
| D-1.1.0-26 | `avatarUrl` is the uploaded picture or null, never a Git host's picture URL. The web CSP (`img-src 'self'`) already blocked those, so nothing visible changes; initials show until a picture is uploaded. Uploads are limited to 10 per user per 10 minutes and two decodes at a time per host | Claude (M122) | assumed |
| D-1.1.0-27 | Personal channels (FR-592) get the events their owner chose from every project they belong to, whatever their role, except events with approve or reject actions, which go only to users who can act on them. Membership and role are checked again when each message is sent. An event set to email digest must also be on in the app, since the digest lists unread in-app items. Nothing raises the new 1.1.0 events (run finished, input needed, security events) until the PRs that add them | Claude (M123) | assumed |
| D-1.1.0-28 | §4.133 was re-checked at the providers' own pages on 2026-12-17. Every listed price matched; the check added cache-write prices, maximum output, OpenAI's 922K input limit and long-prompt rates, Anthropic's earliest retirement dates, the 1.25× Gemini 4 write charge for all three Gemini 4 models, and corrected the older entries. OpenAI's retention is set with `prompt_cache_options.ttl` (`30m`); `prompt_cache_key` is still sent for OpenAI and Grok | Claude (M124) | checked |
| D-1.1.0-29 | A project's default provider keeps its connection where 1.0.0 stored it, on the project's LLM settings; `project_llm_connections` holds only the connections of other providers an agent uses, so the M126 migration copies nothing. Stored refinement and stack analyst choices equal to the 1.0.0 configured or default value for that provider are deleted (FR-606) | Claude (M126) | assumed |
| D-1.1.0-30 | FR-610 also refuses a start when the project's default provider has no usable connection, naming the agents that would run on it; Ollama and Fake need no key. Every stage start, including those started by a gate approval and retries, runs the same check. An installed pack's or app's agent choice counts as offered when the catalog or the bound key's model list has it (§4.132 rule 3) | Claude (M126) | assumed |
| D-1.1.0-31 | With the Build gate routes gone (D-1.1.0-1), the approval-link view and confirm routes serve gates of every project kind: the view's `gateType` is a string and it gains `gateTitle`, `runId`, `projectKind` and `pagePath`, and confirming returns the engine gate. Only the web app calls these routes. Agent runs are read per pipeline run (`/api/pipeline-runs/{runId}/agent-runs`); an `agent` filter naming no known agent gives an empty page, not 400. Gates raised by the engine driver now write `GATE_CREATED` like Build gates | Claude (M127) | assumed |
| D-1.1.0-32 | Build projects read their approval mode only from the run (FR-614), but `projects.approval_mode` stays mapped as engine and app projects' default mode until PR 7 moves it to `pipeline_defaults` (FR-652). It becomes nullable with the other columns | Claude (M128) | assumed |
| D-1.1.0-33 | FR-614 amends 0.7.0's FR-294 and FR-320 (D-0.7.0-28): an SDLC agent job for a Build project with no run no longer creates one. It fails with `INVALID_STATE`, and the start-up check (FR-615) reports the project. Agent drafts are checked against the run's `xmin` as well as the project's, so a phase change on the run still voids a draft saved at the same moment (FR-29) | Claude (M128) | assumed |
| D-1.1.0-34 | §4.129–§4.130 details settled in M129: `numbers_grounded` quotes the number as written only with `as_written: true`, and `from_runs` items carry `runId`, `startedAt`, `completedAt` and `status` only when `statuses` is set, so existing rules behave as before (the old `status: completed` still includes vetoed runs). A render rule's step budget is 1,000,000 and an `each` list may be up to 1 MB. `md()` keeps Markdown but escapes `<`, and reduces relative links to their text. In Markdown, a list marker is escaped only before a space, so `-2` and `0.4` print as written. Template structure errors are `FORMULA_SYNTAX` with a position; size and nesting errors are `FORMULA_LIMIT`. Any `javascript:`, `vbscript:` or `data:` left in rendered Markdown, however written, is broken with an invisible U+2060 before the colon. A `text` render stored as a Markdown artifact gets the same no-raw-HTML and link rules. A data-source fallback with no `base` uses its request's base, and `anchor: run_start` ends the window at the run's start | Claude (M129) | assumed |
| D-1.1.0-35 | Careers' duplicate-posting check, as a rule, reads at most the newest 1,000 runs of the 180-day window. A duplicate older than the 1,000th run in that window is missed, a decision change accepted as it needs over 1,000 applications in 180 days. `from_runs` gains `current_only: true`, which skips rejected, invalidated and corrupted artefacts as 0.9.0's history source did | Claude (M130) | assumed |
| D-1.1.0-36 | FR-621 built-ins, each with the case that fails as a rule. Forecasting `resolve` fails rule 1 on `FR415_a_vetoed_run_with_no_consensus_completes_its_check_with_no_market_request_outcome_or_output`, because a computation always writes its output and a fetch input always sends its request. Markets `case-grounding` fails rule 2 on the FR423 rebuttal cases, because a rule's `run` input carries only `{id, startedAt}`. Markets `price-snapshot` fails on `FR419_no_bars_is_an_empty_list_and_the_feed_is_configurable`, because a request param can't read the operator setting `MarketData:Alpaca:Feed`. Markets `grade` fails rule 1 on `FR426_example_records_each_return_once_as_reached_then_direction_and_completes`, because a computation that waits stores no output and records no outcome. Coach `velocity` stays as it was. `GET /api/packs/built-ins` lists them. Every other careers, studio, forecasting and markets item is a rule | Claude (M130) | assumed |
| D-1.1.0-37 | FR-621 parity differences for forecasting, accepted under D-1.1.0-2. Market snapshot and price read Polymarket through rule data sources, so an invalid reference sends two requests for `-` before `MARKET_DATA_NOT_FOUND` (or gives `MARKET_DATA_UNAVAILABLE` while Polymarket is down), and a market or event URL that answers 404 is requested again by its fallback. A bare slug's answer is told apart as an event or a market by its content, so a market answer with none of `question`, `outcomes` and `outcomePrices` is `MARKET_DATA_NOT_FOUND` where 0.9.0 read empty outcomes and vetoed (O2). End dates that aren't ISO 8601 are left out. Error messages read differently, and their codes match 0.9.0. A data source's `fail_when` may be a list of 1 to 5 conditions, checked in order, where the first that holds fails the stage with its own error. Calibration stats round each sum of scores to 12 places, which gives 0.9.0's means for predictions of up to 6 decimals (rule 3) | Claude (M130) | assumed |
| D-1.1.0-38 | M130's remaining §4.130 items and FR-623. Coach `velocity load rules`, a Try item, stays a built-in. No case fails rule 1 or 2, but a check rule has no `let`, and formulas are capped at 2,000 characters, so each of its checks would rebuild the week model. The SDLC pack keeps its own layout: its agent keys are snake_case, which aren't valid pack agent keys, and renaming them changes its definition hash and the characterisation snapshots. The forecasting Polymarket data sources take their `base` from `secret()` and map `error_codes`, which only official packs may do; a user pack naming either gets a problem, as before. Validator agents keep their pack job types: a binding's `job_type` is part of the definition hash, so moving them would version four pipelines for no change in behaviour. Every inputs source is still used by a built-in or a pinned definition, so none is deleted | Claude (M130) | assumed |
| D-1.1.0-39 | FR-624 project copies. A copy is the project's own `packs` row with `origin_pack_id`, `origin_version_id` and `origin_content_hash` (the SHA-256 of the official folder's files), made at the first saved change or import. The project's own pack resolves before the registry everywhere a pipeline is found: runs, schedules, webhooks and agent feedback. A first save or import that would leave a copy that can't compile or run is refused with 409 `PACK_INVALID` and rolled back. `packs.origin_content` keeps what the copy started from, so the summary reports `differences` (the copy against its start) apart from `originUpdates` (its start against the current official pack); secret declarations count as differences | Claude (M131) | assumed |
| D-1.1.0-40 | What a copy keeps from its origin. Its pipelines keep the official built-ins and prompt context providers. Its fetch rules keep the official-only fields (`secret()` base, `error_codes`) and run with the operator's official secrets, without host confirmation, only while each rule equals the origin's by value (its stored form, keys sorted, numbers compared as numbers, so the jsonb round trip keeps the match); the copy's version snapshot records them in an `official` block, and the rule tester treats them the same way. An edited rule, or a rule in any other user pack, is a user rule with the usual problems, so an edit to a kept rule is refused with 400 `VALIDATION`. A pipeline the copy deleted is `NOT_FOUND`, not the official one | Claude (M131) | assumed |
| D-1.1.0-41 | Discard is Owner only, not Owner / Contributor as first written: it deletes the copy's secrets, which only the Owner may set. Each removed secret is audited as `PACK_SECRET_CHANGED`. Every edit or import of a copy raises its version, and discard takes that version, so a discard from a page older than the last edit is 409 `CONFLICT`. Discard on a project that isn't a copy is 409 `PROJECT_KIND_MISMATCH`. The row is kept and follows the official pack again | Claude (M131) | assumed |
| D-1.1.0-42 | `PACK_NOT_PUBLISHABLE` is returned only on the publish, listing, withdraw and export paths. Invites and app access to a copy keep 1.0.0's `PROJECT_KIND_MISMATCH` | Claude (M131) | assumed |
| D-1.1.0-43 | Live updates for the Pack page: the projects hub sends `packUpdated` (projectId, component, key, change, copied) after every pack save, import and discard | Claude (M131) | assumed |
| D-1.1.0-44 | M131 frontend. A stage bound to a built-in shows as a locked part ("Built into Tevrin · …", a lock) wherever the pipeline graph is drawn: the builder, the Pack page and run graphs, from `GET /api/packs/built-ins`, fetched once per session. A save to an official pack's project says a copy was made, judged from the project's source before the save. `PACK_REUSE_NOT_ALLOWED` gets its copy with the reuse policy (PR 8), when the backend defines it | Claude (M131) | assumed |
| D-1.1.0-45 | FR-630 and FR-632 details. Each step works in its own git worktree, and its edits are kept as a commit on `refs/tevrin/steps/<step id>`, which is never pushed. A continuation is its own agent run (`continuation_of`). A restart after a crash or a budget stop isn't a continuation or a retry. The last attempt starts clean from the branch. `delete_file` works on any file the step declares; plans have no delete action. A step whose work is already on the branch is accepted with a warning, as in 1.0.0, if the agent edited its files | Claude (M132) | assumed |
| D-1.1.0-46 | A model that can't call tools keeps 1.0.0's reply of complete files, written into the step's worktree. Without this, FR-630 would drop some Ollama models | Claude (M132) | assumed |
| D-1.1.0-47 | FR-631 limits. The project setting (default 80) is the only source of a step's tool calls; the other limits are options. Prompts frozen by golden files still say "at most 25 calls"; the line at the end of each tool result gives the real number. Agents of engine packs keep their 1.0.0 limits | Claude (M132) | assumed |
| D-1.1.0-48 | FR-634 trimming. The boundary stays where it is between turns, so the cached prefix holds. After the first time it moves only when that removes at least about 20,000 tokens. Anthropic gets its own context editing (beta `context-management-2025-06-27`), because changing earlier turns on our side can invalidate its preserved thinking. Other providers get the one-line note | Claude (M132) | assumed |
| D-1.1.0-49 | §4.135 readings. The 60,000 characters count covered requirements and sections together. A step whose `covers` and `sections` name nothing in the specification gets the whole specification. The brief's summary is its first 2,000 characters. An earlier step's notes come from its accepted run. Secrets are redacted in every file put in a prompt | Claude (M132) | assumed |
| D-1.1.0-50 | FR-641. "No stack (general)" goes from the wizard, for imports too. The API still accepts a project without a stack, as contract changes are additive and the characterisation projects use it. `recommend` is refused for a repository that has code. The wizard's no-stack Vercel step (0.2.0 FR-88) goes with it | Claude (M134) | assumed |
| D-1.1.0-51 | FR-645. After an approved recommendation, asking again makes a second version, which becomes the current one when approved. The first stays `locked`, as every locked artefact does; only an unapproved one becomes `superseded` | Claude (M134) | assumed |
| D-1.1.0-52 | FR-643. Connections are those of all the project's Owners, and only ones checked as valid and not expired count. GitHub Pages is used only if the advisor picked it. A brief that nothing fits gives a draft with open layers, which can't be approved until the Owner chooses a stack | Claude (M134) | assumed |
| D-1.1.0-53 | FR-635. A plan declares the new fields when at least one step has `sections`, `read` or `shared`, even an empty list. A plan without them runs one step at a time, and a newly generated one carries a warning saying so. In a newly generated plan, two steps that change one file must depend on each other whether or not it has the fields. An empty `covers` is refused only when the plan has the fields, because the Fake planner's plans in the characterisation snapshots have steps that cover nothing. An older plan stays valid when edited | Claude (M133) | assumed |
| D-1.1.0-54 | FR-637. While a step that must run alone is ready, nothing new starts. If its change still doesn't fit when it ran alone, that counts as a rejection by the Guardian, so it can't repeat for ever; the first two failed joins use no retry | Claude (M133) | assumed |
| D-1.1.0-55 | §4.137 shared resources. Lockfiles, migrations and generated folders come from the stack packs' manifests. The manifests don't list registration files (such as `App.tsx`), so those are a table in code. A shared name that Tevrin doesn't know is kept, and clashes with the same name in another step | Claude (M133) | assumed |
| D-1.1.0-56 | FR-640. The 13 snapshots with the code generator and its golden prompt are recorded again in M132; the snapshots change only `promptVersion`, 5 to 6. `check-snapshots-frozen.sh` takes that commit as its base. `check-snapshots-rebaseline.sh`, which proved that the 0.8.0 rename changed names only, is retired | Ben | agreed |
| D-1.1.0-57 | FR-635 needs the planner to name `sections`, `read` and `shared`, so the plan generator's golden prompt, and the snapshots its new version changes, may be recorded again in M133. Ben sees each changed file first | Ben | agreed |
| D-1.1.0-58 | In the FR-639 target, uncached input includes tokens written to the cache, because they cost full price or more. The comparison prints the figure without them too | Ben | agreed |
| D-1.1.0-59 | A 1.0.1 release carries only the YamlDotNet security fix (GHSA-r5w3-c3gf-w53h), on a branch from the 1.0.0 tag | Ben | agreed |

## 11. Open questions

None blocks the start. Q3 to Q5 carry over from 1.0.0 (Q11, Q16, Q17).

| ID | Question | Who | Blocks |
| --- | --- | --- | --- |
| Q1 | Should packs be able to use MCP servers that need an OAuth sign-in? Many public ones do. Recommendation for now, which the spec applies: not in 1.1.0; header keys only, and add OAuth once header-based servers are in use | Ben | nothing |
| Q2 | Do Google's, xAI's, Mistral's and OpenRouter's terms allow a hosted product to store a user's key? Only Meta's were read on this. Recommendation: check each before PR 3 deploys to production | Ben | turning each provider on in production |
| Q3 | Should a publisher see failure counts by error code for consumers' runs? Recommendation for now: counts only, as today | Ben | nothing |
| Q4 | Where should marketing visitors go with questions? Recommendation for now: the docs only | Ben | nothing |
| Q5 | Should `/pricing` keep "at least 30 days" notice? Recommendation for now: yes | Ben | nothing |
| Q6 | Should the integration skill also have a public GitHub repository, so Claude Code and Codex can install it as a plugin? Recommendation for now: no; serve it from `www.tevrin.dev` first | Ben | nothing |

## 12. Milestones and pull requests

1.1.0 ships as **ten build PRs and one release PR**. Each build PR has its own branch, goes through the commit gate, merges to `main` and deploys to `preview`. Each starts from `main` after the one before has merged. PR 9 depends only on PR 2, so it could be built alongside PR 3 to PR 8 if it merges before PR 10 starts.

| PR | Branch | Milestones | What `preview` shows after it merges |
| --- | --- | --- | --- |
| 1 Foundations | `build/tevrin-1.1.0-foundations` | M118–M120 | Nothing new: 1.1.0 in the footer |
| 2 Settings and look | `build/tevrin-1.1.0-settings-ui` | M121–M123 | Softer app, collapsible navigation, the Settings area, right icons |
| 3 Models | `build/tevrin-1.1.0-models` | M124–M126 | Four new providers, a model per agent, cached tokens and true costs |
| 4 One state store | `build/tevrin-1.1.0-sdlc-state` | M127–M128 | The same behaviour, less code; reminders for engine gates |
| 5 Packs | `build/tevrin-1.1.0-packs` | M129–M131 | Edit an official pack in your project; the Pack page for every pack; templates |
| 6 Tevrin Build | `build/tevrin-1.1.0-build` | M132–M134 | Cheaper, steadier execution; parallel steps as a setting; Recommend a stack |
| 7 Run controls | `build/tevrin-1.1.0-run-controls` | M135–M136 | Retry, rerun, pause, budgets, the dial, take over; inputs in Waiting for you |
| 8 Marketplace and MCP tools | `build/tevrin-1.1.0-marketplace` | M137–M139 | MCP servers in packs; reuse other people's packs; publisher pages |
| 9 Sign-in for apps | `build/tevrin-1.1.0-app-sign-in` | M140–M141 | Sign in with Tevrin; connected apps; key pairs |
| 10 Developers | `build/tevrin-1.1.0-developers` | M142–M144 | The skill, the Tevrin MCP server, Build linked to apps, finished docs |
| Release | `release/1.1.0` | M145 | On Ben's confirmation |

**Why this order.** PR 1 and PR 4 remove code before later PRs build on it. PR 2 sets the look and the Settings area that later pages use. PR 3's caching comes before PR 6, so its saving can be measured on its own.

**PR 1: Foundations**
1. **M118 Start 1.1.0** (FR-576).
2. **M119 Baseline migration** (after M118; FR-577, FR-578): with §4.128 as tests.
3. **M120 One packs project** (after M118; FR-579–FR-582): moves only, no behaviour change.

**PR 2: Settings and look**
4. **M121 Shape, navigation and icons** (FR-583–FR-585, FR-594, FR-596, FR-597).
5. **M122 Settings area** (after M121; FR-586–FR-590, FR-593, FR-595).
6. **M123 Notifications** (after M122; FR-591, FR-592): §4.142 as tests.

**PR 3: Models**
7. **M124 Providers and catalog** (FR-598–FR-603): re-check §4.133 at its sources first.
8. **M125 Caching and cost** (after M124; FR-604, FR-605).
9. **M126 A model per agent** (after M124; FR-606–FR-610).

**PR 4: One state store**
10. **M127 Shared routes and reminders** (FR-611–FR-613).
11. **M128 The run is the state** (after M127; FR-614–FR-617).

**PR 5: Packs**
12. **M129 Templates and rule additions** (FR-618–FR-620).
13. **M130 Convert the packs** (after M129; FR-621–FR-623, FR-627): one pack at a time; every item's outcome goes in PROGRESS.md.
14. **M131 Edit and Pack page** (after M130; FR-624–FR-626).

**PR 6: Tevrin Build**
15. **M132 Context, edits and limits** (FR-628–FR-634, FR-640; FR-639's 1.0.0 measurement comes first): **stop and ask Ben** before each re-recording commit.
16. **M133 Parallel steps** (after M132; FR-635–FR-640).
17. **M134 Stack recommendation** (FR-641–FR-645).

**PR 7: Run controls**
18. **M135 Run facts** (FR-646–FR-651, and FR-615's column drop).
19. **M136 Controls** (after M135; FR-652–FR-656).

**PR 8: Marketplace and MCP tools**
20. **M137 MCP tools** (FR-657–FR-661).
21. **M138 Pack reuse** (FR-662–FR-665).
22. **M139 Publisher pages** (after M138; FR-666–FR-668).

**PR 9: Sign-in for apps**
23. **M140 Sign in with Tevrin** (FR-669–FR-672, FR-675).
24. **M141 Client management** (after M140; FR-673, FR-674).

**PR 10: Developers**
25. **M142 Skill and MCP server** (FR-676–FR-681).
26. **M143 Build linked to apps** (after M142; FR-682–FR-686).
27. **M144 Docs and marketing** (after M143; FR-687–FR-689).

**Release**
28. **M145 Release 1.1.0** (FR-690), on Ben's confirmation.

### 12.1 Manual checks for Ben

- PR 1: back up the preview database, then confirm the deploy ran no migration.
- PR 2: look at the app in both themes on desktop and phone; change your name, picture and password; check the icons.
- PR 3: add a key for each new provider and run one Build agent on each. Answer Q2 before production.
- PR 4: walk one Build project through every gate, and one rollback.
- PR 5: edit a careers agent, run it, then discard the changes.
- PR 6: run the FR-639 benchmark with real keys (it costs money), then decide about parallel steps.
- PR 7: pause a live run, take over a gate, and go past a small budget.
- PR 8: connect a real MCP server with a header key; set each reuse policy and try it from a second account.
- PR 9: sign in to a sample app, remove its access, and sign in again.
- PR 10: ask Claude Code and Cursor to connect a small app using the copied prompt; link a Build project and set credentials on preview.
- Each PR: a Docker Desktop redeploy and smoke test.

### 12.2 Where each part of the brief went

| Brief | Requirements |
| --- | --- |
| Deep refactor; slim the SDLC | FR-577, FR-581, FR-611–FR-617 |
| Official packs as data; one project and one test project | FR-579, FR-580, FR-618–FR-623 |
| Edit official packs; no publishing; Pack page for all | FR-624–FR-626 |
| MCP tools with no outside code | FR-657–FR-661 |
| Missing features from 1.0.0 | FR-613, FR-646–FR-656, FR-662–FR-665, FR-669–FR-675 |
| Publisher pages; Agensi | FR-666–FR-668, §8.4 |
| LLM settings per agent and provider; default everywhere | FR-606–FR-610 |
| Softer UI; collapsible menus; new skills | FR-583–FR-585, FR-597 |
| Settings, notifications, account, theme | FR-586–FR-592 |
| Hide the system role | FR-595 |
| Connections and integrations icons; one source control card | FR-593, FR-594 |
| AI skills and an MCP server for developer apps | FR-676–FR-681 |
| Link apps to Build projects | FR-682–FR-686 |
| Remove Ollama; more providers; current models | FR-596, FR-598–FR-603 |
| Recommend a stack | FR-641–FR-645 |
| Parallel steps; tool limit; context | FR-604, FR-628–FR-640 |
