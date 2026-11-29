# Tevrin — Specification (0.9.0)

2026-11-29 · Ben Fielder · **0.9.0**, built on 0.8.0. Earlier versions: [`docs/0.1.0/SPEC.md`](docs/0.1.0/SPEC.md) … [`docs/0.8.0/SPEC.md`](docs/0.8.0/SPEC.md). Stack: [`STACK.md`](STACK.md). Sources:
- Ben's brief (2026-11-29): build the job application pipeline described in the research notes, [`docs/0.7.0/tevrin-engine-extraction.md`](docs/0.7.0/tevrin-engine-extraction.md) §"What could be built on the engine afterwards" #4 (job scout → fit scorer → CV tailor → fact-checker → cover letter writer → tracker; "the fact-checker matters most"; "a person reviews and sends each application. Nothing goes out automatically").
- The interview answers in §10. Ben asked for "0.8.1". A new pack is a feature, so by FR-229 it is a minor version, and Ben chose 0.9.0 with the scheduled removal of the 0.8.x compatibility names (D-0.9.0-1).

> **How this spec relates to 0.1.0–0.8.0.** 0.9.0 is an increment on 0.8.0. **Everything in the earlier specs stays in force unless this document amends it** (amendments are listed in §3.0). New requirements continue from **FR-368**, domain rules from **§4.78**, decisions use **`D-0.9.0-n`**, and milestones continue from **M74**. Earlier tests stay green unless an amendment changes what they assert. When one does, update the test and name the amendment in it.

## 1. Overview

0.9.0 does two things:

1. **It retires the 0.8.x compatibility names.** The old `aide` names that 0.8.0 read "until 0.9.0" (§4.77) stop working. Old names that live in data Tevrin can't rewrite (stored artifacts, audit records, commits in users' repos, external platforms) are kept for good (§4.85).
2. **It ships the second product pack: job applications** (`Tevrin.Pack.Careers`). One run takes one job posting and does the following:
   - the **job scout** structures the posting;
   - the **fit scorer** maps its requirements to evidence in the master CV;
   - a deterministic score and threshold veto **end poor fits early**;
   - the **CV tailor** writes a tailored CV in which every line cites master CV items;
   - the **fact-checker** (deterministic traceability rules, then a validator agent) **rejects anything it can't trace back**;
   - the **cover letter writer** drafts a letter, checked the same way;
   - a **person reviews** the rendered application, **sends it themselves**, and marks it sent;
   - the **tracker** records the application. Later outcomes (interview, offer) grade the fit scorer's predictions.

   A second pipeline, `job-digest`, summarises recent applications on a schedule. **Nothing leaves Tevrin**: the pack registers no external handler and no tool.

Success means:
- Every §4 worked example is a unit test, and the §4.80 example runs end to end on the Fake provider.
- A fabricated claim (a new employer, a changed date or metric, an unsupported skill) **never reaches the review gate**. Either the run retries with findings, or it escalates.
- **The pack is YAML, schemas, prompts, and its guards and handlers (pure code)**. The engine changes it needs are generic and listed in §3.2 (research step 6: "any time you have to change engine code, you've found a gap").
- The engine UI renders both pipelines with no careers-specific frontend code.
- After 0.9.0, no allowlist entry has a removal version at or below the current version (FR-370).

**In scope:** retiring the compatibility names (§3.1); generic engine additions (§3.2); the careers pack with two pipelines (§3.3); release housekeeping (§3.4).

**Out of scope:**
- **Finding jobs automatically:** no web search, no URL fetching, no job-board or RSS feeds (D-0.9.0-2). Postings arrive by paste, upload or signed webhook.
- **Sending anything:** no email, no portal submission, no external tracker (Sheets, Notion) (D-0.9.0-4).
- **PDF or DOCX export:** the application is Markdown, for copying or downloading as `.md`.
- **Batch runs** (one run scoring many postings) and child runs (D-0.9.0-3).
- **Other packs** from the research notes, packaging, a CLI, and runtime definition upload. These stay out, as in 0.8.0.

## 2. Users and permissions

Roles are unchanged: project **Viewer**, **Contributor** and **Owner**, plus instance admins. A careers project is one person's job search, so the project owns its runs (as D-0.8.0-2).

| Action | Who | Unauthorised |
| --- | --- | --- |
| Start a run, submit a posting or submission input, retry a stage | Contributor and up | 403 `FORBIDDEN`; 404 `NOT_FOUND` for a project they can't see |
| Add a version of the master CV, contact details or search profile | Contributor and up | 403 `FORBIDDEN` |
| Lock a version of those artifacts | Owner (D-0.8.0-19) | 403 `FORBIDDEN` |
| Decide `application_approval` and escalation gates | Owner, in every approval mode (engine gate decisions, as 0.8.0) | 403 `FORBIDDEN` |
| Record or change a declared outcome (FR-374) | Contributor and up | 403 `FORBIDDEN` |
| Cancel or roll back a run; manage schedules and webhooks | Owner | 403 `FORBIDDEN` |
| Read runs, artifacts, outcomes and digests | Viewer and up | 404 `NOT_FOUND` |

Auth is unchanged, apart from the retired legacy forms (FR-368): only `tevrin_pat_…` tokens and the `tevrin.auth` cookie authenticate.

## 3. Functional requirements

### 3.0 Amended earlier requirements

| Earlier | What changes | Where |
| --- | --- | --- |
| 0.8.0 §4.77 and the FR-325/FR-326 "read both" rules | Rows marked "until 0.9.0" end. Names held in stored or external data are kept for good instead (§4.85) | FR-368, FR-369 |
| 0.8.0 FR-329 allowlist | Entries with removal 0.9.0 are deleted or changed to `never`, and a new check refuses expired entries | FR-370 |
| 0.8.0 FR-353 outcome scoring | Adds a declared-metric request form, and a recorded declared metric replaces the run's earlier score for it | FR-373, FR-374, §4.83 |
| 0.8.0 FR-357 `from_runs` | Optional `with_outcomes: true` | FR-376 |
| 0.8.0 FR-350 validator agents | Guards run before validator agents. A guard rejection skips the validator agents for that attempt | FR-377 |

### 3.1 Retire the compatibility names (M74)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-368 | **Stop reading the retired names** (§4.85, "removed" rows):<br>- `aide_pat_…` API tokens no longer authenticate (401 `UNAUTHENTICATED`);<br>- `aide.*` cookies and sign-in properties, and the `aide:token_id` claim, are ignored;<br>- `aide-approval-link/v1` links fail verification;<br>- the Git host OAuth state names from before 0.8.0 are no longer read;<br>- `aide_merges` input gives 400 `VALIDATION`;<br>- `.aide-fake/fail-*` and `aide-fake:fail` markers are ignored;<br>- browser storage keys `aide.*` are no longer migrated;<br>- outgoing webhooks stop sending `X-AIDE-*` headers;<br>- commits stop carrying the `AIDE-Step-Id` trailer.<br>**Config:** `ConnectionStrings:Aide`, `AIDE_DATA_DIR`, `AIDE_IMPORT_ROOT` and `AIDE_E2E` are no longer read. If one of them is set and its Tevrin name isn't, the API **fails to start** with one log line naming the old and new names, so a missed rename can't quietly lose the database | backend + frontend + deploy |
| FR-369 | **Keep reading names held in data Tevrin can't rewrite** (§4.85, "kept" rows): `aide-plan` and `aide-stack-profile` blocks in stored artifacts; `AIDE-Step-Id` in existing commits; the `aide-system` actor in audit records; `aide_merges` inside stored event payloads; `aideDeploymentId` Vercel metadata; and `aide-preview` Railway environments in users' accounts. These readers are kept, with tests | backend |
| FR-370 | **Allowlist cleanup.** Every allowlist entry with removal `0.9.0` is deleted or changed to `never` with a reason (§4.85). The tests-folder entry narrows to the kept names. Tests of old forms being *read* become tests of them being *refused* (FR-368) or still read (FR-369). `check-aide-names.py` fails when an entry's removal version is at or below the version in `Directory.Build.props` | backend + CI |
| FR-371 | **Upgrade notes.** `.railway/railway.ts` drops the old variable it still listed. A docs page, **Upgrading to 0.9.0**, lists what stops working and what to do (recreate API tokens, sign in again, rename `ConnectionStrings__Aide`, update webhook receivers that check `X-AIDE-*`). The changelog entry has a **Breaking** highlight that names what stops working and links the upgrade page (D-0.9.0-15) | deploy + docs |

**FR-368–FR-371 acceptance**
- Given a token starting `aide_pat_`, when it calls `/api/me`, then 401. Given a `tevrin_pat_` token, then 200.
- Given a browser holding only `aide.auth`, when it loads `/api/me`, then 401, and no `tevrin.auth` is set.
- Given only `ConnectionStrings__Aide` set, when the API starts, then it exits non-zero, and the log names `ConnectionStrings__Tevrin`. Given both set, then it starts with the Tevrin value.
- Given `PUT` project settings with `mergeStrategy: "aide_merges"`, then 400 `VALIDATION`.
- Given an outgoing notification webhook, then its request has `X-Tevrin-*` headers and no `X-AIDE-*`.
- Given a stored 0.7.0 plan with an `aide-plan` block, then its steps still parse (FR-369).
- Given an audit record with actor `aide-system`, then it still lists as the system actor (FR-369).
- Given an allowlist entry with removal `0.9.0` while the version is 0.9.0, then `check-aide-names.py` fails and names the entry (FR-370).

### 3.2 Engine additions (M75)

These are generic. Each is tested on an engine fixture as well as the careers pack. New definition fields are left out of the canonical JSON when unused, so existing hashes don't change.

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-372 | **Project artifacts in the engine UI.** The Pipeline tab gains a **Project artifacts** section listing every `scope: project` artifact the project's pipelines declare. Each shows its versions and statuses, and which version is newest locked. It offers:<br>- **add version** (Contributor), with the FR-362 schema form or JSON editor, or a file upload (JSON, or text for Markdown artifacts);<br>- **lock** (Owner);<br>- **diff** between versions, with the existing diff view.<br>It uses the existing endpoints (§6), and the coach's `athlete_profile` gets it for free | frontend |
| FR-373 | **Declared outcomes.** A pipeline-level block `outcomes: [{ metric, title, kind: probability_brier \| number, target: { stage }, prediction?: { artifact, path } }]`:<br>- `target.stage` must be an agent stage with an output;<br>- `prediction.artifact` must be that stage's output (`DEF_OUTCOME_TARGET`);<br>- `probability_brier` needs `prediction`, and `number` must not have one (`DEF_OUTCOME_KIND`);<br>- metric names are unique (`DEF_OUTCOME_METRIC`).<br>The definition DTO carries the block | backend |
| FR-374 | **Record a declared outcome.** `POST /api/pipeline-runs/{runId}/outcomes` also takes `{ metric, value, observedAt?, note? }` for a declared metric. The engine resolves the target and the prediction (§4.83), stores the score with source `user:<id>`, and marks the run's previous score for that metric superseded. It errors as follows:<br>- an undeclared metric, or a value outside {0, 1} for `probability_brier`, gives 400 `VALIDATION`;<br>- a run with no completed target stage gives 409 `OUTCOME_TARGET_MISSING`.<br>Active and completed runs both accept outcomes. The 0.8.0 free-form request is unchanged | backend + data |
| FR-375 | **Outcomes panel.** A run of a pipeline with declared outcomes shows an **Outcomes** panel. Each metric has its title, its current value (yes, no or not recorded) and a change control (Contributor), plus the prediction and score when recorded | frontend |
| FR-376 | **`from_runs` with outcomes.** `from_runs: { …, with_outcomes: true }` adds `outcomes: [{ metric, value, prediction?, score, observedAt }]` to each list item: the current (not superseded) score per declared metric. Handlers get it in `RunsInputFact`, and agents get it in `{{<ARTIFACT>_RUNS}}` | backend |
| FR-377 | **Guards before validator agents.** On each attempt, a stage's `validate:` guards run first, in declared order. If any guard returns findings, the attempt is rejected with those findings, and validator agents aren't called for it. Validator agents run, in declared order, only when every guard passes. Their findings join the same feedback. If the engine already does this, FR-377 is a test (fixture `fixture-factcheck` gains a guard) | backend |

**FR-372–FR-377 acceptance**
- Given a Contributor on a careers project with no master CV, when they add a version through the schema editor, then it lists as a draft. An Owner locks it, and it shows as newest locked. A Viewer sees the list with no add or lock controls (FR-372).
- Given a definition whose outcome targets a handler stage, then the validator gives `DEF_OUTCOME_TARGET` at `outcomes[0].target.stage` (FR-373).
- Given §4.83's example, then recording `interview = 1` stores score 0.09. Recording `interview = 0` afterwards stores 0.49 and supersedes the first (FR-374).
- Given a run vetoed at `scout` (no `assess`), when `interview` is recorded, then 409 `OUTCOME_TARGET_MISSING` (FR-374).
- Given `fixture-trends` with `with_outcomes: true`, then each list item carries its runs' current outcomes (FR-376).
- Given a stage whose guard rejects attempt 1, then no validator agent run is recorded for attempt 1. Attempt 2 passes the guard, and the validator agent runs (FR-377).

### 3.3 Careers pack (M76, M77)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-378 | **The pack project** is `backend/src/Tevrin.Pack.Careers` (pack id `careers`). It references only `Tevrin.Engine.Domain` and holds:<br>- `Definitions/job-application.pipeline.yaml` and `Definitions/job-digest.pipeline.yaml`;<br>- JSON schemas and prompts (embedded);<br>- key constants (`CareersAgents`, `CareersArtifacts`, `CareersGates`, `CareersGuardNames`, `CareersHandlerNames`);<br>- `CareersPack : IPipelinePack`;<br>- its guards and handlers, as pure code over input records.<br>`Tevrin.Api` adds `CareersPipelineRegistration`, which binds the guards and handlers and implements their inputs source (the pattern of `CoachPipelineRegistration`). The architecture tests cover the new pack (it references no other pack or host assembly, and no engine assembly references it). Tests live in `backend/tests/Tevrin.Pack.Careers.Tests` | backend |
| FR-379 | **Artifacts** (schemas in §5.1):<br>- **project scope, approval required, pinned at run start (FR-352):** `master_cv` (JSON), `candidate_contact` (JSON), `search_profile` (JSON);<br>- **inputs:** `job_posting` (JSON, `auto_lock`), `submission` (JSON, `auto_lock`);<br>- **stage outputs, JSON, `auto_lock`:** `job`, `fit_assessment`, `fit`, `tailored_cv`, `cover_letter`, `application_record`;<br>- **for review:** `application_pack` (Markdown, approval required).<br>`candidate_contact` is read only by the render handler and **is never an agent input** (§8) | backend |
| FR-380 | **The pipeline `job-application`.** It is engine-controlled with `concurrency: { runs: many }`. Triggers: manual, and webhook (input `job_posting`). Approval modes: `strict` and `advisory` (default `advisory`); there is no autonomous mode (D-0.9.0-4). Stages, in order:<br>1. `scout`: agent `job-scout`; inputs `job_posting`, `search_profile`; output `job`. It has `requires: [{ input: job_posting }, { guard: careers.master-cv-valid }]` and `veto: [{ guard: careers.duplicate-posting }]` → `on_veto: { end: vetoed }`.<br>2. `assess`: agent `fit-scorer`; inputs `job`, `master_cv`, `search_profile`; output `fit_assessment`. It has `validate: [{ guard: careers.fit-evidence }]` and `on_invalid: { retry_with_feedback: true, max_attempts: 3, then: escalate }`.<br>3. `score`: handler `careers.fit-score`; inputs `job`, `fit_assessment`, `search_profile`; output `fit`. It has `veto: [{ guard: careers.fit-threshold }]` → `on_veto: { end: vetoed }`.<br>4. `tailor`: agent `cv-tailor`; inputs `master_cv`, `job`, `fit`, `search_profile`; output `tailored_cv`. It has `validate: [{ guard: careers.cv-traceability }, { agent: cv-fact-checker }]`, the same `on_invalid`, and `feedback: { inject: true, limit: 20 }`.<br>5. `letter`: agent `cover-letter-writer`; inputs `master_cv`, `job`, `fit`, `tailored_cv`, `search_profile`; output `cover_letter`. It has `validate: [{ guard: careers.letter-traceability }, { agent: letter-fact-checker }]`, the same `on_invalid` and the same `feedback`.<br>6. `render`: handler `careers.render-application`; inputs `tailored_cv`, `cover_letter`, `candidate_contact`, `job`, `fit`; output `application_pack`.<br>7. `review`: gate `application_approval`, modes `[strict, advisory]`, approving `application_pack`, with `on_reject: { to: tailor, max_iterations: 4 }` (it counts the first tailoring, so three rejections rerun it).<br>8. `track`: handler `careers.track`; inputs `job`, `fit`, `job_posting`, `submission`; output `application_record`. It has `requires: [{ input: submission }]`.<br>Declared outcomes (FR-373): `interview` and `offer`, both `probability_brier` and targeting `assess`, with predictions `fit_assessment.interviewProbability` and `fit_assessment.offerProbability`. The definition passes the §4.49 validator | backend |
| FR-381 | **`careers.master-cv-valid` guard** (a requires-guard on `scout`). The pinned `master_cv` has a valid, unique id on every item (§4.80 M1, for a missing, malformed or duplicate id). The pinned `candidate_contact` has a name (M2) and at least one of email or phone (M3). An unmet check fails the stage with its reasons, before any agent runs | backend |
| FR-382 | **`careers.duplicate-posting` veto** (§4.78). It vetoes when another run in the project, started in the last 180 days and not cancelled, has a posting with the same identity, unless `job_posting.allowDuplicate` is true. The finding names the other run | backend |
| FR-383 | **Fit evidence, score and threshold** (§4.79):<br>- the `careers.fit-evidence` guard checks that `fit_assessment` covers every job requirement exactly once, and that every evidence id exists in the pinned master CV;<br>- the `careers.fit-score` handler computes `fit` deterministically (score, band, counts, deal breakers);<br>- the `careers.fit-threshold` veto ends the run when the score is below `search_profile.minFitScore`, or a deal breaker is hit, unless `job_posting.ignoreFitThreshold` is true | backend |
| FR-384 | **`careers.cv-traceability` guard** (§4.80, rules T1–T7). It returns one finding per broken instance, as `rule: message` with the JSON path, e.g. `T5: experience[0].bullets[1] states "45%", which isn't in its sources (acme-a2: "cut build time by 40%")` | backend |
| FR-385 | **Fact-checker** (validator agent, FR-350). It gets the stage output, the pinned master CV, the job and the source rules. It returns findings with `path`, `claim` and `reason`. Severity `error` is for a claim its cited sources don't support, an inflated one (scope, seniority, ownership, numbers) or a misattributed one. Severity `warning` is for phrasing that's weaker or vaguer than the source allows. Two agent keys, `cv-fact-checker` and `letter-fact-checker` (agent keys are unique per pipeline), share one prompt, `careers.fact-checker`, which receives `{{STAGE_ID}}` from a host context provider (D-0.9.0-13) | backend |
| FR-386 | **`careers.letter-traceability` guard** (§4.81, rules L1–L4) | backend |
| FR-387 | **`careers.render-application` handler.** It produces `application_pack` (Markdown) in a fixed layout (§4.82): a review summary (company, title, fit score and band, the posting URL, warnings carried from the fact-checker), then the CV, then the cover letter, with contact details merged from `candidate_contact`. It is deterministic: the same inputs give the same bytes | backend |
| FR-388 | **Review and nothing sent.** `application_approval` shows `application_pack`. A reject comment goes back to `tailor` as feedback, and `letter` and `render` rerun after it. The pack registers **no tools and no external handlers**. A test asserts this, and that no stage in either definition lists `tools:`. The review copy says the person sends the application themselves | backend |
| FR-389 | **`careers.track` handler.** After approval, the run waits on the `submission` input (`waiting_on_input`, shown as **Mark sent** in the engine UI). The handler then writes `application_record` (§5.1) with status `applied` or `not_sent`, and the run ends `completed` | backend |
| FR-390 | **The pipeline `job-digest`** is engine-controlled. Triggers: manual, and schedule (e.g. `0 8 * * 1`). Stages:<br>1. `stats`: handler `careers.digest-stats`; input `from_runs: { pipeline: job-application, artifact: application_record, window: 30d, status: completed, with_outcomes: true }`; output `digest_stats` (§4.84);<br>2. `write`: agent `digest-writer`; input `digest_stats`; output `digest` (Markdown).<br>It has no gates | backend |
| FR-391 | **Pack docs.** A docs-site guide, **Job applications pack**, covers:<br>- both pipelines and every artifact schema;<br>- writing a master CV with item ids, and locking it;<br>- the fit score and threshold, the traceability rules (with a fabricated-claim example), and the review and mark-sent flow;<br>- recording outcomes;<br>- starting a run from the UI, the API and a signed webhook (with a bookmarklet-style example);<br>- scheduling the digest.<br>It states plainly that nothing is sent automatically | docs |

**FR-378–FR-391 acceptance (Fake provider)**
- Given the pack, then it references only `Tevrin.Engine.Domain`, and the architecture tests fail if it references a pack or a host assembly (FR-378).
- Given no locked `master_cv`, when a run starts, then 409 `SOURCE_ARTIFACT_MISSING` naming "Master CV" (FR-379, FR-352).
- Given a master CV with id `acme-a1` used twice, then `scout` fails before any agent runs, with `M1: id "acme-a1" is used 2 times` (FR-381).
- Given §4.78's example, then the second posting's run ends `completed` with outcome `vetoed` after one `job-scout` run. With `allowDuplicate: true`, it continues (FR-382).
- Given §4.79 example A, then `fit.score` is 50, and the run is vetoed with finding `F1`. Given example B, then the score is 94 (band `strong`), and `tailor` runs (FR-383).
- Given §4.80's worked example, then:
  - `tailor` attempt 1 is rejected by T3 and T5, and no fact-checker run is recorded for it (FR-377);
  - attempt 2 passes the guard, and the fact-checker rejects "led" with an `error` finding;
  - attempt 3 passes both;
  - `letter`, `render` and the `application_approval` gate follow (FR-384, FR-385).
- Given three tailor attempts that all fail, then one escalation gate is pending, and `letter` hasn't run.
- Given the gate is rejected with "drop the Kotlin line", then `tailor` reruns with that comment in its feedback, and `letter` and `render` follow. Three rejections each rerun them, and a fourth is refused by `max_iterations: 4` and fails the run, as engine `on_reject` caps do (FR-388).
- Given the gate is approved, then the run is `waiting_on_input` for `submission`. When `{ status: sent, sentAt, channel: portal }` is submitted, then `application_record.status` is `applied` and the run is `completed` (FR-389).
- Given `render` runs twice on the same inputs, then the two `application_pack` contents have the same hash, and the contact email appears in the pack but in no recorded agent prompt (FR-387, §8).
- Given §4.84's example, then `digest_stats` equals the expected JSON, and `digest-writer` gets it (FR-390).
- Given both definitions served by MSW, then the Pipeline tab, Project artifacts, Mark sent, the Outcomes panel and the replay render with no careers code in `src/engine/` (FR-372, FR-375).

### 3.4 Release housekeeping (M78)

| ID | Requirement | Layer |
| --- | --- | --- |
| FR-392 | Version 0.9.0 in the three version sources. A changelog entry, "Job applications pack", with a Breaking list (FR-371). The **Pipelines and packs** guide gains `outcomes:` and `with_outcomes`. CLAUDE.md, STACK.md and the layout gain `Tevrin.Pack.Careers`. At release: `docs/history/0.9.0.md`, with SPEC and PROGRESS moved to `docs/0.9.0/` | frontend + docs |

**FR-392 acceptance:** given the release commit, then `scripts/ci/check-version.sh 0.9.0` passes, the docs site builds with the two new guides, and the link check passes.

## 4. Domain rules

### 4.78 Posting identity and duplicates

A posting's identity is its normalised `url` when present, else `lower(trim(company)) + "|" + lower(trim(title))` from the scout's `job`. To normalise a URL:
- lower-case the scheme and host, and drop a leading `www.`;
- drop the fragment, the query parameters `utm_*`, `ref`, `source` and `trk`, and a trailing `/`;
- sort the remaining query parameters.

The veto compares with every other non-cancelled run in the project that started before this one (ties broken by run id), within 180 days of this run's start, so the first of two concurrent runs isn't vetoed by the second. Runs that were vetoed count too, so a repeat of a poor fit is caught as well.

Example: `https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply` and `https://example.com/jobs/123?a=1&b=2` have the same identity → `D1: same posting as run <id> started 2026-11-20`.

### 4.79 Fit score

Each `job.requirements[i]` has a `kind` (`must` weighs 3, `nice` weighs 1). Each `fit_assessment` match is `met` (1), `partial` (0.5) or `missing` (0).

- `score = round_half_up(100 × Σ(weight × match) / Σ weight)`.
- **Bands:** ≥ 75 is `strong`, 60–74 `good`, 40–59 `weak`, < 40 `poor`. Any `must` that is `missing` caps the band at `weak` (the score is unchanged).
- **Evidence (`careers.fit-evidence`):**
  - **E1:** every requirement id appears exactly once;
  - **E2:** every `met`/`partial` has at least one evidence id;
  - **E3:** every evidence id exists in the pinned master CV.
- **Threshold (`careers.fit-threshold`):** a veto when `score < minFitScore` (default 60), or `dealBreakersHit` isn't empty.
  - Findings: `F1: fit 50 is below your threshold 60`, `F2: deal breaker "no relocation": <reason>`.
  - `ignoreFitThreshold: true` skips both checks.

Example A: musts r1 met, r2 partial, r3 missing; nices r4 met, r5 missing.
- Σw = 11, and Σ = 3 + 1.5 + 0 + 1 + 0 = 5.5 → 50, band `weak`.
- With threshold 60 → veto with F1.

Example B: musts r1 and r2 met; nices r3 met, r4 partial.
- Σw = 8, and Σ = 7.5 → 93.75 → 94, band `strong`.

### 4.80 CV traceability (`careers.cv-traceability`)

**Master CV ids.** Every item in `master_cv` (role, achievement, education, certification, project, skill) has an `id` matching `^[a-z][a-z0-9-]{0,39}$`, unique across the CV (M1). Sources in outputs are master CV ids.

**Rules** for `tailored_cv` (§5.1):

| Rule | Check |
| --- | --- |
| T1 | Every bullet, summary sentence and skill has at least one source |
| T2 | Every source id exists in the pinned master CV |
| T3 | Each `experience[i]` has a `roleId` that is a master role, and its `employer`, `title`, `start` and `end` equal that role's |
| T4 | A bullet's sources are achievements of its own role, or skills |
| T5 | Every number in a text appears among the numbers of its sources' texts and metrics |
| T6 | Each skill name equals (case-insensitive, trimmed) a master skill name, or a skill tag of a cited achievement |
| T7 | Each `education[i]` equals its source's institution, qualification and dates, and each `certifications[i]` its source's name, issuer and date. No entry exists without a source |

**Numbers (T5, L1).** A number is a run of digits with an optional decimal part, after removing thousands separators (`1,200` → `1200`). Currency symbols, `%` and words around it are ignored, and `k`/`m` suffixes aren't expanded. So `£1.2m` gives `1.2`, which must appear as `1.2` in a source, and years count. The check is on the set of values.

**Worked example** (§3.3 acceptance). Master role `acme` (Acme Ltd, Senior Engineer, 2021-03 to 2024-06) with achievement `acme-a2`: "Contributed to the CI migration, cutting build time by 40%".
- **Attempt 1:** title "Lead Engineer" (T3) and the bullet "Cut build time by 45%" citing `acme-a2` (T5) → rejected, and the fact-checker doesn't run.
- **Attempt 2:** title fixed, and the bullet "Led the CI migration, cutting build time by 40%". The guard passes. The fact-checker returns an `error`: "'Led' overstates 'contributed to'" → rejected.
- **Attempt 3:** "Helped migrate CI, cutting build time by 40%" → passes.

### 4.81 Cover letter (`careers.letter-traceability`)

`cover_letter` is `{ greeting, paragraphs: [{ text, sources: [] }], signOff }`. A source is a master CV id or `job:<requirementId>`. A paragraph with no sources may make no claim about the candidate; the fact-checker enforces that (FR-385).

- **L1:** numbers, as T5, against cited master CV sources.
- **L2:** every source exists (a master CV id, or a requirement id of the run's `job`).
- **L3:** the letter names `job.company` at least once, and names no other employer from the master CV as the company being applied to. The check is an exact, case-insensitive match against master role employers, only where the employer name directly follows "join", "joining", "apply to", "applying to", "role at", "position at", "opportunity at" or "team at" (D-0.9.0-14). So "At Acme Ltd I led…" passes, and "I'm excited to join Acme Ltd" fails when Acme Ltd is a past employer and not `job.company`.
- **L4:** 150–450 words in total (whitespace-split, over greeting, paragraphs and sign-off).

### 4.82 Application pack layout

```
# Application: <title>, <company>
> Fit <score> (<band>) · <posting url or "no URL"> · Review before sending: Tevrin sends nothing.
> Fact-checker warnings: <n> (listed below, or "none")
---
# <name>
<headline>
<email> · <phone> · <location> · <links joined by " · ">
## Summary / ## Experience / ## Education / ## Certifications / ## Skills
---
# Cover letter
<greeting> … <signOff>
<name>
```

Empty sections are left out. Dates render as `Mar 2021 – Jun 2024`, or `– present` when there is no end date. Line endings are `\n`, and there is no trailing whitespace.

### 4.83 Declared outcomes

- **Target:** the agent run that produced the newest current output of `target.stage` in the run: not superseded, invalidated, rejected or corrupted. So after a rollback invalidates it, and before the stage runs again, recording gives 409. `target.stage` may not be a fan-out, variants, map or conversation stage (`DEF_OUTCOME_TARGET`).
- **Prediction:** the value at `prediction.path` in that agent run's output artifact. A missing value, or one outside [0, 1], gives 409 `OUTCOME_TARGET_MISSING`.
- **Score:** the Brier score (§4.74).
- **Replacement:** recording a metric again supersedes the earlier score for that run and metric (it is kept, with `superseded_at`). Prompt-comparison means and `with_outcomes` use only current scores.

Example: `interviewProbability` 0.7. Record `interview = 1` → 0.09. Then record `interview = 0` → 0.49, and the 0.09 row is superseded.

### 4.84 Application status and digest stats

**Status** of a record, taken from the first rule that matches:
1. `not_sent` (`application_record.status`);
2. `offer`, when `offer = 1`;
3. `interviewing`, when `interview = 1`;
4. `rejected`, when `interview = 0`;
5. `no_response`, when `sentAt` is ≥ 21 days before the stage time;
6. `applied`.

**`digest_stats`:**
- `windowDays`;
- `counts` by status;
- `sent` (every status but `not_sent`);
- `responseRate = (interviewing + offer + rejected) / sent`, rounded to 2 decimal places (0 when nothing was sent);
- `meanFit` of sent records, rounded to 2 decimal places (null when nothing was sent);
- `meanFitInterviewed` (records with `interview = 1`), or null when there are none;
- `brier.interview`: the mean current score, or null;
- `applications`: newest first, each `{ company, title, status, fitScore, sentAt }`.

Example (stage time 2026-12-28):
- **Records:**
  - A sent 12-01, fit 80, interview = 1;
  - B sent 12-02, fit 70, interview = 0;
  - C sent 12-20, fit 65, no outcomes;
  - D sent 11-30, fit 90, interview = 1, offer = 1;
  - E `not_sent`, fit 62.
- **Statuses:** A interviewing, B rejected, C applied (8 days), D offer, E not_sent.
- **Stats:** sent 4; responseRate 3 / 4 = 0.75; meanFit (80 + 70 + 65 + 90) / 4 = 76.25; meanFitInterviewed (80 + 90) / 2 = 85.

### 4.85 Compatibility names after 0.9.0 (amends §4.77)

| Name | 0.9.0 | Why |
| --- | --- | --- |
| `aide_pat_…` tokens, `aide.*` cookies and sign-in properties, `aide:token_id`, Git host OAuth state names | removed | Transient or user-recreatable. Users recreate tokens and sign in again (FR-371) |
| `aide-approval-link/v1` | removed | Links expire after 72 hours |
| `ConnectionStrings:Aide`, `AIDE_DATA_DIR`, `AIDE_IMPORT_ROOT`, `AIDE_E2E` | removed; the API fails to start if one is set without its new name | So a missed rename is loud |
| `aide_merges` as API input | removed (400) | Input form only |
| `X-AIDE-*` outgoing headers, written `AIDE-Step-Id` trailer | removed | Sent or written values only |
| `.aide-fake` failure markers, `aide.*` browser storage keys | removed | Test markers; preferences reset once |
| `aide-plan` and `aide-stack-profile` blocks, `AIDE-Step-Id` in existing commits, the `aide-system` audit actor, `aide_merges` in stored payloads, `aideDeploymentId`, Netlify `aide:` build titles and `aide previews` hook titles, `aide-preview` environments | kept (`never`) | Locked artifacts, audit records and users' repositories and platforms can't be rewritten (rule 9) |
| Every row 0.8.0 already marked `never` or "next pack version" | unchanged | |

## 5. Data

One additive migration: `outcome_scores` gets `superseded_at` (nullable `timestamptz`), `metric_declared` (bool) and `note` (nullable `varchar(2000)`, returned on the score), with a partial unique index (`pipeline_run_id`, `metric`) where `metric_declared` and `superseded_at` is null. There are no other schema changes. Careers data lives in the engine's `artifacts`, `pipeline_runs`, `agent_runs`, `stage_executions` and `outcome_scores`.

### 5.1 Careers artifact schemas (summary; the JSON Schemas in the pack are authoritative)

| Artifact | Shape (required fields in **bold**) |
| --- | --- |
| `master_cv` | **`person`** `{ **name**, headline?, location? }`, `summary?: [{ **id**, **text** }]`, **`roles`** `[{ **id**, **employer**, **title**, **start** (YYYY-MM), end?, location?, **achievements** [{ **id**, **text**, skills?: [], metrics?: [] }] }]`, `education[]`, `certifications[]`, `projects[]`, **`skills`** `[{ **id**, **name**, years? }]` |
| `candidate_contact` | **`name`**, email?, phone?, location?, links?: [] (one of email or phone is required, FR-381) |
| `search_profile` | `minFitScore` (0–100, default 60), `targetRoles[]`, `locations[]`, `workMode: any \| remote \| hybrid \| onsite`, `salaryFloor?`, `currency?`, `mustHaves[]`, `dealBreakers[]`, `locale` (default `en-GB`), `tone?` |
| `job_posting` | **`text`** (1–50,000 chars), url?, company?, title?, source?, `allowDuplicate` (false), `ignoreFitThreshold` (false) |
| `job` | **`company`**, **`title`**, location?, workMode?, salary? `{ min?, max?, currency?, period? }`, closingDate?, **`requirements`** `[{ **id** (r1…), **text**, **kind** }]` (minItems 1), responsibilities[], keywords[], applyUrl?, **`summary`** |
| `fit_assessment` | **`matches`** `[{ **requirementId**, **match**, evidence: [ids], note? }]`, strengths[], gaps[], **`dealBreakersHit`** `[{ rule, reason }]`, **`interviewProbability`**, **`offerProbability`** (0–1), **`reason`** |
| `fit` | **`score`**, **`band`**, `counts` `{ met, partial, missing }`, `mustMissing[]`, `dealBreakersHit[]` |
| `tailored_cv` | **`headline`**, `summary: [{ text, sources }]`, **`experience`** `[{ **roleId**, **employer**, **title**, **start**, end?, **bullets** [{ **text**, **sources** }] }]`, `education[]`, `certifications[]`, **`skills`** `[{ **name**, **sources** }]` |
| `cover_letter` | **`greeting`**, **`paragraphs`** `[{ **text**, **sources** }]`, **`signOff`** |
| `submission` | **`status`** `sent \| not_sent`, `sentAt` (required when sent), `channel?: email \| portal \| recruiter \| referral \| other`, `notes?` (≤ 2,000) |
| `application_record` | **`status`**, **`company`**, **`title`**, url?, **`fitScore`**, **`band`**, sentAt?, channel?, notes?, **`runId`** |
| `digest_stats` | as §4.84 |

Retention follows the engine defaults. Personal data stays in the project, and deleting the project deletes it.

## 6. API

There are no new routes. The contract and client are regenerated for the additive changes.

| Method | Route | Change | Errors | Auth |
| --- | --- | --- | --- | --- |
| POST | `/api/pipeline-runs/{runId}/outcomes` | Also takes `{ metric, value, observedAt?, note? }` for declared metrics (FR-374) | `VALIDATION → 400`, `OUTCOME_TARGET_MISSING → 409`, `CONFLICT → 409` (a concurrent record), `DEFINITION_UNAVAILABLE → 409`, `NOT_FOUND → 404` | Contributor |
| GET | `/api/pipeline-runs/{runId}/outcomes` | Items add `supersededAt` and `declared` | as 0.8.0 | Viewer |
| GET | definition DTO | Adds `outcomes` | | Viewer |
| (all) | legacy auth and inputs | Retired forms refused (FR-368) | `UNAUTHENTICATED → 401`, `VALIDATION → 400` | |

Project-scope artifacts use the 0.8.0 routes `/api/projects/{id}/pipelines/{pipelineId}/artifacts/{key}…`. Runs, inputs, webhooks and schedules use the 0.8.0 routes.

### Error codes

| Code | Status | Meaning | User-facing copy |
| --- | --- | --- | --- |
| `OUTCOME_TARGET_MISSING` | 409 | The run has no prediction to score for this outcome | "This run didn't get far enough to record that outcome." |

New validator codes: `DEF_OUTCOME_TARGET`, `DEF_OUTCOME_KIND` and `DEF_OUTCOME_METRIC`. Guard and veto findings aren't error codes. They show on stage executions as in 0.8.0.

## 7. Pages and UI

| Route | Change | States |
| --- | --- | --- |
| `/projects/[projectId]/pipeline` | **Project artifacts** section (FR-372); the **Outcomes** panel on a run (FR-375); `submission` as **Mark sent**, from the input's `title` (FR-362) | loading · empty ("Add a version of {artifact} to start runs", from the definition's title) · error · forbidden (actions hidden by role) |
| `/gates` | `application_approval` renders `application_pack` Markdown with the existing viewer | as 0.8.0 |
| Account → API tokens | No `aide_pat_` handling | as today |

Devices: desktop-first, usable at 360 px. Accessibility: WCAG 2.2 AA. The 0.6.0 design system applies. There is no careers-specific frontend code: everything comes from the definitions and schemas (`title`/`description` label the form fields).

## 8. Non-functional requirements

- **Grounding:** every factual line in the tailored CV and letter cites master CV ids. The deterministic rules run before the fact-checker. An output that fails either never reaches review.
- **Prompt injection:**
  - posting text is untrusted, so prompts put it in a delimited data block and instruct agents to treat it as data;
  - no agent in the pack has tools, so injected instructions can't act;
  - fabrications it induces are caught by T1–T7 and L1–L4.
- **Privacy:**
  - `candidate_contact` never enters a prompt (a test checks every recorded prompt of the §4.80 run for the email and phone);
  - prompts and stored payloads go through the existing `SecretRedaction`;
  - the master CV is sent to the configured LLM provider, which the guide states.
- **Nothing external:** there are no tools, external handlers or outbound HTTP in the pack (FR-388).
- **Determinism:** guards, the score, the render and the digest stats are pure functions with unit tests from §4.
- **Tests:**
  - no real LLM calls (rule 10);
  - `Tevrin.Pack.Careers.Tests` for every guard and handler;
  - engine tests for FR-373–FR-377;
  - integration tests for outcome recording and the FR-368 refusals;
  - Vitest with MSW for FR-372 and FR-375.
- **Observability:** spans and logs per guard finding count, veto and outcome record, tagged `tevrin.*`.
- **Models:** stages follow the project's LLM settings (as the coach, 0.8.0 Q3).

## 9. Environments

Unchanged: the dev loop, Docker Desktop Kubernetes, and Railway `preview` and `production`. No new services, accounts or packages.

Before the 0.9.0 production deploy, Ben confirms that neither Railway environment sets only `ConnectionStrings__Aide` (FR-368 fails startup otherwise). This is listed under manual checks.

## 10. Decisions and assumptions

| ID | Decision | By | Status |
| --- | --- | --- | --- |
| D-0.9.0-1 | The version is 0.9.0, not 0.8.1, because a new pack is a feature (FR-229). The 0.8.x compatibility names are retired in it, as §4.77 scheduled | Ben (interview) | agreed |
| D-0.9.0-2 | Postings arrive by paste, upload or signed webhook. The scout structures them and never fetches | Ben (interview) | agreed |
| D-0.9.0-3 | One run per posting, with `concurrency: many`. No batch or child runs | Ben (interview) | agreed |
| D-0.9.0-4 | The tracker is in-Tevrin: mark sent, declared outcomes and a digest. Nothing is sent externally, and there is no autonomous mode | Ben (interview) | agreed |
| D-0.9.0-5 | The pack is `Tevrin.Pack.Careers`, with id `careers`. It isn't called "jobs", to avoid confusion with the job queue (`JobTypes`, `jobs` table) | Claude | assumed |
| D-0.9.0-6 | Fit is scored deterministically from the agent's requirement matches (§4.79), not by the LLM. The LLM gives only matches, evidence and the probabilities scored by outcomes | Claude | assumed |
| D-0.9.0-7 | Contact details are a separate project-scope artifact read only by the render handler, so they never reach a provider. There is no engine "omit field" feature | Claude | assumed |
| D-0.9.0-8 | Compatibility names in stored or external data are kept for good (§4.85). Transient and wire names are removed. Old tokens aren't revoked by a migration (no prefix is stored); they just fail | Claude | assumed |
| D-0.9.0-9 | A reject comment on `application_approval` reaches `tailor` as feedback. The engine didn't pass it (M76b), so the engine now gives an agent re-entered by an entry gate's `on_reject` the gate's comment as feedback, for every engine-run pipeline. Mid-stage gates (`external_action`, `tool_approval`) are unchanged | Claude | assumed |
| D-0.9.0-10 | Recording a declared metric again supersedes the earlier score, so a correction doesn't average with the mistake. Free-form 0.8.0 scores are unchanged | Claude | assumed |
| D-0.9.0-11 | Duplicates are looked for over 180 days, and `no_response` starts after 21 days | Claude | assumed (Q2) |
| D-0.9.0-13 | The CV and letter fact-checkers are two agent keys sharing one prompt, not one key bound twice: the engine requires unique agent keys per pipeline, and a pack-side split needs no engine change. Top-level handler stages store `StageHandlerResult.Output` as a version of the stage's `output` artifact (an engine gap found by the pack; 0.8.0 stored it for map and reduce items only) | Claude (M76a) | assumed |
| D-0.9.0-14 | L3 checks only the phrases that name the company being applied to, so a past employer named as where the candidate worked passes | Claude (M76a) | assumed |
| D-0.9.0-15 | The changelog has one Breaking highlight linking the Upgrading to 0.9.0 page, which holds the full list (the changelog allows 3–6 highlights) | Claude (audit) | assumed |
| D-0.9.0-12 | The root SPEC/PROGRESS describe 0.9.0, on branch `build/tevrin-0.9.0`. CLAUDE.md's "no version is being built" line is updated when the build starts | Claude | assumed |

## 11. Open questions

| ID | Question | Who | Blocks |
| --- | --- | --- | --- |
| Q1 | Are the fit weights (must 3, nice 1), bands and default threshold of 60 right? | Ben | nothing (defaults apply; the threshold is set per profile) |
| Q2 | Are a 180-day duplicate window and 21 days to `no_response` right? | Ben | nothing |
| Q3 | Should PDF or DOCX export come next? It would be a render handler variant, not an engine change | Ben | nothing (out of scope for 0.9.0) |
| Q4 | Has the rename runbook run on preview and production, so no environment depends on `ConnectionStrings__Aide`? | Ben | the 0.9.0 production deploy (FR-368) |

## 12. Milestones

1. **M74 Retire the compatibility names** (FR-368–FR-371): refusals, the kept readers, the allowlist cleanup and expiry check, IaC and the upgrade page.
2. **M75 Engine additions** (after M74; FR-372–FR-377): the Project artifacts UI, declared outcomes (definition, API, migration, panel), `with_outcomes`, and guard-before-validator ordering, each with fixture tests.
3. **M76 Careers pack: job application** (after M75; FR-378–FR-389): the project, schemas, prompts, guards, handlers, definition, host registration, and the §4.79–§4.82 examples end to end.
4. **M77 Careers pack: digest and docs** (after M76; FR-390, FR-391): `job-digest`, `digest-stats`, and the pack guide.
5. **M78 Release 0.9.0** (after M77, on Ben's confirmation; FR-392). Manual checks for Ben:
   - Q4 on both Railway environments before production;
   - recreate API tokens after the deploy;
   - a job-application run from the UI and from a signed webhook, through review, mark sent and an outcome;
   - a digest schedule fire;
   - the Docker Desktop redeploy and smoke test.
