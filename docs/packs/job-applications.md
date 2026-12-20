---
title: Job applications pack
parent: Official packs
nav_order: 3
redirect_from:
  - /guides/job-applications-pack/
---

# Job applications pack

The job applications pack (`careers`) is the third pack on the [pipeline engine](../guides/pipelines-and-packs.md). It takes one job posting and produces a tailored CV and cover letter for you to review. Every claim in them must trace back to your own master CV.

**Tevrin never sends anything. You send each application yourself.** The pack has no email, no portal submission and no external tracker. It registers no tools and no external handlers, and no stage in either pipeline lists `tools:`. Tevrin never fetches a posting URL either: you paste the text, upload it or post it through a signed webhook. When you have sent an application, you tell Tevrin with **Mark sent**.

**Run it.** Create an engine project from the pack: open **Engine projects**, select **New engine project**, and choose this pack. Start runs, review them and decide gates there. Apps can also call the pack through the consumer API: see [Integrate a workflow](../guides/integrate-a-workflow.md).

## The pipelines

The pack has two pipelines. The engine controls both.

**Rules and compiled code.** In 1.0.0 four items became [rules](../guides/rules-and-formulas.md), files in `backend/src/Tevrin.Packs/Packs/careers/rules/`. `job-application` is now version 2, and it names them directly.

| Item | Now | Kind | File |
| --- | --- | --- | --- |
| `master-cv-valid` | rule | check | `master-cv-valid.rule.yaml` |
| `fit-threshold` | rule | check | `fit-threshold.rule.yaml` |
| `fit-score` | rule | compute | `fit-score.rule.yaml` |
| `track` | rule | compute | `track.rule.yaml` |

A run pinned to the 0.9.0 definition (version 1) keeps working. It names the old `careers.*` handler and guard names, and each one resolves through an alias to its rule, with the same findings and the same bytes. The other items (`duplicate-posting`, `fit-evidence`, `cv-traceability`, `letter-traceability`, `digest-stats` and `render-application`) are still compiled guards and handlers, unchanged. `render-application` was always meant to stay compiled. `fit-evidence` was converted, then kept compiled because one input gave a different finding (D-1.0.0-58). The rest were tried and failed the parity rule: a finding or a number differed from 0.9.0.

### `job-application`

One run handles one posting. A project can have many runs at once (`concurrency: { runs: many }`). It starts by hand or by a signed webhook whose body is the `job_posting`. The approval modes are `strict` and `advisory` (the default). There is no autonomous mode.

| Stage | Does | Reads | Writes | Checks |
| --- | --- | --- | --- | --- |
| `scout` | Agent `job-scout` structures the posting | `job_posting`, `search_profile` | `job` | Needs `job_posting` and passes the rule `master-cv-valid` before it starts. Vetoed (run ends) by `careers.duplicate-posting` |
| `assess` | Agent `fit-scorer` maps each requirement to evidence in your master CV | `job`, `master_cv`, `search_profile` | `fit_assessment` | Guard `careers.fit-evidence`. Up to 3 attempts, then escalation |
| `score` | Computation (rule) `fit-score` computes the score | `job`, `fit_assessment`, `search_profile` | `fit` | Vetoed (run ends) by the rule `fit-threshold` |
| `tailor` | Agent `cv-tailor` writes the tailored CV | `master_cv`, `job`, `fit`, `search_profile` | `tailored_cv` | Guard `careers.cv-traceability`, then the `cv-fact-checker` agent. Up to 3 attempts, then escalation |
| `letter` | Agent `cover-letter-writer` drafts the letter | `master_cv`, `job`, `fit`, `tailored_cv`, `search_profile` | `cover_letter` | Guard `careers.letter-traceability`, then the `letter-fact-checker` agent. Up to 3 attempts, then escalation |
| `render` | Handler `careers.render-application` builds the Markdown pack | `tailored_cv`, `cover_letter`, `candidate_contact`, `job`, `fit` | `application_pack` | None. It is deterministic |
| `review` | The `application_approval` gate. You review the pack | `application_pack` | none | Reject goes back to `tailor`, at most 3 times |
| `track` | Computation (rule) `track` records the application | `job`, `fit`, `job_posting`, `submission` | `application_record` | Waits for the `submission` input (**Mark sent**) |

A run that ends at `scout` or `score` because of a veto is `completed` with outcome `vetoed`. If all 3 attempts at `assess`, `tailor` or `letter` fail, the run raises one `escalation` gate and the next stage doesn't run.

### `job-digest`

A summary of your recent applications. It starts by hand or on a schedule. It has no gates.

| Stage | Does | Reads | Writes |
| --- | --- | --- | --- |
| `stats` | Handler `careers.digest-stats` computes the numbers | The `application_record` of each completed `job-application` run in the last 30 days, with its recorded outcomes | `digest_stats` |
| `write` | Agent `digest-writer` writes the summary | `digest_stats` | `digest` (Markdown) |

## Artifacts and schemas

The JSON Schemas are in `backend/src/Tevrin.Packs/Packs/careers/artifacts/`. They are the authority. The tables show the main fields, with required ones in bold.

### Project artifacts (you write these)

These have one version history per project. Each run pins the newest locked version when it starts, so a newer version doesn't change a run in progress. Without a locked `master_cv`, `candidate_contact` and `search_profile`, a run can't start: 409 `SOURCE_ARTIFACT_MISSING`.

| Artifact | Fields |
| --- | --- |
| `master_cv` | **`person`** (**`name`**, `headline`, `location`), `summary[]` (**`id`**, **`text`**), **`roles[]`**, `education[]`, `certifications[]`, `projects[]`, **`skills[]`**. Details below |
| `candidate_contact` | **`name`**, `email`, `phone`, `location`, `links[]`. At least one of `email` or `phone` is required |
| `search_profile` | `minFitScore` (0 to 100, default 60), `targetRoles[]`, `locations[]`, `workMode` (`any`, `remote`, `hybrid`, `onsite`), `salaryFloor`, `currency`, `mustHaves[]`, `dealBreakers[]`, `locale` (default `en-GB`), `tone` |

### Inputs (you give these to a run)

| Artifact | Fields |
| --- | --- |
| `job_posting` | **`text`** (1 to 50,000 characters), `url`, `company`, `title`, `source`, `allowDuplicate` (default `false`), `ignoreFitThreshold` (default `false`) |
| `submission` | **`status`** (`sent` or `not_sent`), `sentAt` (required when `sent`), `channel` (`email`, `portal`, `recruiter`, `referral`, `other`), `notes` (at most 2,000 characters) |

### Stage outputs

| Artifact | Written by | Fields |
| --- | --- | --- |
| `job` | `scout` | **`company`**, **`title`**, **`requirements[]`** (at least 1: **`id`** such as `r1`, **`text`**, **`kind`** `must` or `nice`), **`summary`**, `location`, `workMode`, `salary`, `closingDate`, `responsibilities[]`, `keywords[]`, `applyUrl` |
| `fit_assessment` | `assess` | **`matches[]`** (**`requirementId`**, **`match`** `met`, `partial` or `missing`, `evidence[]` of master CV ids, `note`), **`dealBreakersHit[]`** (`rule`, `reason`), **`interviewProbability`**, **`offerProbability`** (0 to 1), **`reason`**, `strengths[]`, `gaps[]` |
| `fit` | `score` | **`score`**, **`band`**, `counts` (`met`, `partial`, `missing`), `mustMissing[]`, `dealBreakersHit[]` |
| `tailored_cv` | `tailor` | **`headline`**, `summary[]` (`text`, `sources`), **`experience[]`** (**`roleId`**, **`employer`**, **`title`**, **`start`**, `end`, **`bullets[]`** of `text` and `sources`), `education[]`, `certifications[]`, **`skills[]`** (`name`, `sources`) |
| `cover_letter` | `letter` | **`greeting`**, **`paragraphs[]`** (`text`, `sources`), **`signOff`** |
| `application_pack` | `render` | Markdown, for your review |
| `application_record` | `track` | **`status`** (`applied` or `not_sent`), **`company`**, **`title`**, **`fitScore`**, **`band`**, **`runId`**, `url`, `sentAt`, `channel`, `notes` |
| `digest_stats` | `stats` | See [Schedule the digest](#schedule-the-digest) |
| `digest` | `write` | Markdown |

## Write your master CV

The master CV is your full history, written once. The agents may use only what is in it. **Every item has an `id`** that matches `^[a-z][a-z0-9-]{0,39}$`: lower-case letters, digits and hyphens, starting with a letter, at most 40 characters. Ids are unique across the whole CV. The tailored CV and the letter cite these ids as `sources`.

Write real numbers in the achievement text, and list them in `metrics` too. The traceability rules compare numbers (see [Traceability rules](#traceability-rules)).

```json
{
  "person": { "name": "Alex Morgan", "headline": "Senior platform engineer", "location": "Bristol, UK" },
  "summary": [
    { "id": "sum-1", "text": "Platform engineer with eight years in delivery pipelines." }
  ],
  "roles": [
    {
      "id": "acme",
      "employer": "Acme Ltd",
      "title": "Senior Engineer",
      "start": "2021-03",
      "end": "2024-06",
      "achievements": [
        {
          "id": "acme-a1",
          "text": "Ran the on-call rota for a team of six engineers",
          "skills": ["Incident response"]
        },
        {
          "id": "acme-a2",
          "text": "Contributed to the CI migration, cutting build time by 40%",
          "skills": ["CI/CD"],
          "metrics": ["40%"]
        }
      ]
    }
  ],
  "education": [
    {
      "id": "uni",
      "institution": "University of Bath",
      "qualification": "BSc Computer Science",
      "start": "2012",
      "end": "2015"
    }
  ],
  "skills": [
    { "id": "sk-ts", "name": "TypeScript", "years": 6 },
    { "id": "sk-k8s", "name": "Kubernetes", "years": 4 }
  ]
}
```

Dates are `YYYY-MM` or `YYYY`. Leave `end` out for your current role.

### Add, lock and use it

1. Open the engine project's **Project artifacts** page. It lists each project artifact with its versions, and marks the newest locked one.
2. Select **Add version** for `master_cv`. A Contributor can use the form, the JSON editor, or **Upload a JSON file**.
3. Check the new version against the diff view. An Owner then selects **Lock**. A run reads only locked versions.
4. Repeat for `candidate_contact` and `search_profile`.

Or use the API (Contributor adds, Owner locks):

```bash
curl -X POST "$TEVRIN/api/projects/$PID/pipelines/job-application/artifacts/master_cv/versions" \
  -H 'Content-Type: application/json' \
  -d '{ "content": { "person": { "name": "Alex Morgan" }, "roles": [], "skills": [] } }'

curl -X POST "$TEVRIN/api/projects/$PID/pipelines/job-application/artifacts/master_cv/versions/1/lock"
```

Replace the example content with your full CV. Add your credentials to each call, as in the [Triggers and webhooks](../guides/triggers-and-webhooks.md) guide.

### Contact details and the search profile

`candidate_contact` is separate on purpose. **It is never sent to the model.** Only the `render` handler reads it, and it merges your name, email, phone, location and links into the final pack. Before `scout` runs, the `master-cv-valid` rule (a check) checks the pinned master CV and contact details and fails the stage with these reasons:

| Rule | Meaning |
| --- | --- |
| M1 | An item id is used more than once, is missing, or doesn't match the id pattern |
| M2 | The contact details have no name |
| M3 | The contact details have neither an email nor a phone |

Example finding: `M1: id "acme-a1" is used 2 times`.

`search_profile` holds what you want: the fit threshold (`minFitScore`), target roles, locations, work mode, salary floor, must-haves and deal breakers. Every key is optional, and the defaults apply to the ones you leave out.

```json
{
  "minFitScore": 65,
  "targetRoles": ["Platform engineer", "Site reliability engineer"],
  "workMode": "hybrid",
  "dealBreakers": ["no relocation"],
  "tone": "warm and direct"
}
```

## The fit score

The `fit-scorer` agent matches each job requirement to evidence in your master CV. It doesn't give the score. The `fit-score` rule (a computation) computes the score from its matches, so the same matches always give the same score.

- A requirement of kind `must` weighs 3. A `nice` weighs 1.
- A match is `met` (1), `partial` (0.5) or `missing` (0).
- `score = round half up (100 x sum(weight x match) / sum(weight))`.

| Score | Band |
| --- | --- |
| 75 or more | `strong` |
| 60 to 74 | `good` |
| 40 to 59 | `weak` |
| Below 40 | `poor` |

A `must` requirement that is `missing` caps the band at `weak`. The score doesn't change.

**Example A.** Musts: r1 met, r2 partial, r3 missing. Nices: r4 met, r5 missing. The weights add up to 11 and the matches to 3 + 1.5 + 0 + 1 + 0 = 5.5. The score is 50, band `weak`. With the default threshold of 60, the run ends vetoed with `F1: fit 50 is below your threshold 60`.

**Example B.** Musts: r1 and r2 met. Nices: r3 met, r4 partial. The weights add up to 8 and the matches to 7.5. The score is 93.75, which rounds to 94, band `strong`. The run goes on to `tailor`.

### Evidence check

Before scoring, the `careers.fit-evidence` guard checks the assessment. If it fails, the agent runs again with the findings (up to 3 attempts).

| Rule | Meaning |
| --- | --- |
| E1 | Every job requirement appears exactly once in `matches`, and no match names an unknown requirement |
| E2 | Every `met` or `partial` match has at least one evidence id |
| E3 | Every evidence id exists in the pinned master CV |

### Threshold and deal breakers

The `fit-threshold` rule (a check, used as a veto) ends the run when either rule fires:

| Rule | Fires when | Example finding |
| --- | --- | --- |
| F1 | `score` is below `search_profile.minFitScore` (default 60) | `F1: fit 50 is below your threshold 60` |
| F2 | The assessment lists a deal breaker hit | `F2: deal breaker "no relocation": the role is on site in Berlin` |

To apply anyway, set `ignoreFitThreshold: true` in the `job_posting`. That skips both checks. The score and band are still recorded.

## Duplicates

A posting's identity is its normalised `url` when it has one. Otherwise it is `company|title` from the scout's `job`, lower-cased and trimmed. To normalise a URL, Tevrin:

- lower-cases the scheme and host, and drops a leading `www.`;
- drops the fragment, a trailing `/`, and the query parameters `utm_*`, `ref`, `source` and `trk`;
- sorts the remaining query parameters.

The `careers.duplicate-posting` veto runs after `scout`. It compares with the project's other runs that started in the last 180 days and weren't cancelled. Vetoed runs count, so a repeat of a poor fit is caught too. A match ends the run, and the finding names the earlier run:

```
D1: same posting as run 0193f2c4-... started 2026-11-20
```

`https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply` and `https://example.com/jobs/123?a=1&b=2` are the same posting. To run it again, set `allowDuplicate: true` in the `job_posting`. Without a URL, a posting is identified by the company and title the scout extracts, so it's only compared with runs whose scout has finished: two copies of the same URL-less posting sent at the same moment can both run. Include the `url` when you can.

## Traceability rules

Every line of the tailored CV and the letter must trace back to the master CV. Two checks run in order on each attempt:

1. **A guard of deterministic rules.** If it finds anything, the attempt is rejected with the findings, and the fact-checker isn't called.
2. **The fact-checker, a validator agent.** It reads the output, your master CV and the job. It returns findings with a `severity`. An `error` rejects the attempt. A `warning` is kept and appears in the review summary.

Rejected attempts rerun the agent with the findings as feedback, up to 3 attempts. After the third, the run raises an escalation gate. **A fabricated claim never reaches the review gate.**

### Tailored CV: T1 to T7

| Rule | Check |
| --- | --- |
| T1 | Every summary sentence, bullet and skill has at least one source |
| T2 | Every source id exists in the master CV |
| T3 | Each `experience[i].roleId` is a master role, and its employer, title, start and end equal that role's |
| T4 | A bullet's sources are achievements of its own role, or skills |
| T5 | Every number in a text appears in its sources' texts or metrics |
| T6 | Each skill name equals a master skill name (ignoring case), or a skill tag of a cited achievement |
| T7 | Each education entry equals its source's institution, qualification and dates. Each certification equals its source's name, issuer and date. No entry exists without a source |

A number is a run of digits with an optional decimal part, after removing thousands separators. Currency symbols, `%` and words are ignored. So `£1.2m` is the number `1.2`, which must appear as `1.2` in a source. Years count as numbers.

### Cover letter: L1 to L4

| Rule | Check |
| --- | --- |
| L1 | Numbers in a paragraph appear in its cited sources, as T5 |
| L2 | Every source is a master CV id, or `job:<requirementId>` for a requirement of the job |
| L3 | The letter names the hiring company at least once. It never names a past employer as the company being applied to |
| L4 | The letter is 150 to 450 words, counting the greeting, paragraphs and sign-off |

L3 looks only for an employer name directly after "join", "joining", "apply to", "applying to", "role at", "position at", "opportunity at" or "team at". So "At Acme Ltd I led the migration" passes. "I'm excited to join Acme Ltd" fails when Acme Ltd is a past employer and not the hiring company.

### Worked example: a fabricated claim

Your master CV has role `acme` (Acme Ltd, Senior Engineer, 2021-03 to 2024-06) with achievement `acme-a2`: "Contributed to the CI migration, cutting build time by 40%".

**Attempt 1.** The tailor writes the title "Lead Engineer", and a bullet "Cut build time by 45%" citing `acme-a2`. The guard rejects it:

```
T3: experience[0].title is "Lead Engineer" but role acme's is "Senior Engineer"
T5: experience[0].bullets[1] states "45%", which isn't in its sources (acme-a2: "Contributed to the CI migration, cutting build time by 40%")
```

The fact-checker isn't called.

**Attempt 2.** The title is fixed. The bullet is now "Led the CI migration, cutting build time by 40%". The guard passes, because the number is right. The fact-checker returns an `error`: "'Led' overstates 'contributed to'". The attempt is rejected.

**Attempt 3.** The bullet is "Helped migrate CI, cutting build time by 40%". Both checks pass. `letter`, `render` and the review gate follow.

## Review and Mark sent

When `render` finishes, the `application_approval` gate shows the application pack as Markdown. It has this layout:

- a review summary: the company and title, the fit score and band, the posting URL (or "no URL"), the line "Review before sending: Tevrin sends nothing", and the fact-checker warnings;
- your CV, with contact details merged from `candidate_contact`;
- the cover letter.

The render is deterministic: the same inputs give the same bytes. Copy the Markdown from the artifact viewer and send it your own way.

Only a project Owner can approve or reject the gate, in every approval mode. Contributors and Viewers can read it.

### Approve or reject

- **Approve** accepts the pack. The run then waits on input (`waiting_on_input`).
- **Reject with a comment** sends the run back to `tailor`. Your comment reaches the tailor agent as feedback, for example "drop the Kotlin line". `letter` and `render` rerun after it, so the letter stays consistent with the new CV.

You can reject three times. The `review` gate has `max_iterations: 4`, which counts the first tailoring, so a fourth rejection is refused and the run fails.

### Mark sent

After approval, send the application yourself. Then, on the engine project's **Runs** page, select **Mark sent** on the run and fill in the form:

| Field | Meaning |
| --- | --- |
| Status | `sent` or `not_sent`. Choose `not_sent` if you decided against applying |
| Sent at | When you sent it. Required for `sent` |
| Channel | `email`, `portal`, `recruiter`, `referral` or `other` |
| Notes | Anything worth remembering (at most 2,000 characters) |

Through the API (Contributor):

```bash
curl -X POST "$TEVRIN/api/pipeline-runs/$RUN_ID/inputs/submission" \
  -H 'Content-Type: application/json' \
  -d '{ "status": "sent", "sentAt": "2026-12-01T09:30:00Z", "channel": "portal" }'
```

The `track` rule then writes the `application_record`, with status `applied` or `not_sent`, and the run is `completed`.

## Record outcomes

When an employer replies, record it on the run. The run declares two outcomes, and each one grades a prediction the fit scorer made.

| Metric | Question | Prediction it grades |
| --- | --- | --- |
| `interview` | Got an interview | `fit_assessment.interviewProbability` |
| `offer` | Got an offer | `fit_assessment.offerProbability` |

On the run's **Outcomes** panel, each metric shows yes, no or not recorded, with the prediction and score when there is one. A Contributor changes it with the control beside it. The API is:

```bash
curl -X POST "$TEVRIN/api/pipeline-runs/$RUN_ID/outcomes" \
  -H 'Content-Type: application/json' \
  -d '{ "metric": "interview", "value": 1, "observedAt": "2026-12-08T00:00:00Z", "note": "Phone screen booked" }'
```

`value` is 1 for yes and 0 for no. `observedAt` and `note` are optional.

**How it is graded.** The score is the Brier score, `(prediction - value)^2`. A lower score is better. If the fit scorer predicted `interviewProbability` 0.7 and you record `interview = 1`, the score is 0.09. If you then correct it to `interview = 0`, the new score is 0.49, and the 0.09 score is kept but marked superseded. Only current scores count. The prompt comparison shows the mean score for each prompt version, so you can see whether a new fit-scorer prompt predicts better.

A run vetoed at `scout` never reached `assess`, so it has no prediction. Recording an outcome on it gives 409 `OUTCOME_TARGET_MISSING`.

## Start a run

You need a locked `master_cv`, `candidate_contact` and `search_profile` first.

### From the UI

1. Open the engine project's **Runs** page and select **Start run**.
2. Pick `job-application`, and an approval mode.
3. Paste the posting text into the `job_posting` form, or choose **Upload a JSON file**. Add the `url` so duplicates are caught by URL.
4. Select **Start run**.

Leave `job_posting` blank to add it later. The run waits on input.

### From the API

```bash
curl -X POST "$TEVRIN/api/projects/$PID/pipeline-runs" \
  -H 'Content-Type: application/json' \
  -d '{
    "pipelineId": "job-application",
    "inputs": { "job_posting": {
      "text": "Platform Engineer at Example Co. You will run our CI and Kubernetes clusters...",
      "url": "https://www.example.com/jobs/123",
      "company": "Example Co",
      "title": "Platform Engineer"
    } }
  }'
```

Errors: 409 `SOURCE_ARTIFACT_MISSING` (a project artifact has no locked version), 400 `INPUT_INVALID` (the posting fails its schema, with the failing paths).

### From a signed webhook

A webhook lets a browser or script send postings as you find them. An Owner creates it for the pipeline:

```bash
curl -X POST "$TEVRIN/api/projects/$PID/pipeline-webhooks" \
  -H 'Content-Type: application/json' \
  -d '{ "pipelineId": "job-application" }'
```

The response has `url`, `id` and `secret`. **The secret is shown once.** The body you post is the `job_posting` JSON. Each call starts its own run.

Sign the exact raw body. The `X-Tevrin-Signature` header is `t=<unix seconds>,v1=<hex>`, where the hex is `HMAC-SHA256(secret, "<t>.<raw body>")`. Send a unique `X-Tevrin-Delivery` UUID too. The timestamp must be within 300 seconds of the server clock. The full rules, error table and a test vector are in [Triggers and webhooks](../guides/triggers-and-webhooks.md).

```bash
SECRET='whsec_...'                          # the secret from the create call
T=$(date +%s)
BODY='{"text":"Platform Engineer at Example Co...","url":"https://www.example.com/jobs/123"}'
SIG=$(printf '%s' "$T.$BODY" | openssl dgst -sha256 -hmac "$SECRET" | awk '{print $NF}')

curl -X POST "$TEVRIN/api/hooks/pipelines/$WEBHOOK_ID" \
  -H 'Content-Type: application/json' \
  -H "X-Tevrin-Signature: t=$T,v1=$SIG" \
  -H "X-Tevrin-Delivery: $(uuidgen)" \
  --data-binary "$BODY"
```

A success is 202 with `{ runId }`.

### A bookmarklet through your own relay

You can send the text you've selected on a job page with one click. **Never put the webhook secret in a bookmarklet.** A bookmarklet is stored in your browser, and a page's scripts or a synced bookmark can expose it. Anyone with the secret can start runs in your project.

Instead, the bookmarklet calls a small relay that you host. The relay holds the webhook secret in its environment, signs the body and forwards it to Tevrin. The bookmarklet carries only a separate relay token. That token can do one thing: submit a posting to your relay. Rotate it if you lose it.

**The bookmarklet.** It posts the selected text and the page URL to your relay. Replace the relay URL and token. Write it as one line when you save the bookmark.

```js
javascript:(() => {
  const text = String(getSelection()).trim();
  if (!text) { alert("Select the posting text first."); return; }
  fetch("https://relay.example.com/posting", {
    method: "POST",
    headers: { "Content-Type": "application/json", Authorization: "Bearer RELAY_TOKEN" },
    body: JSON.stringify({ text, url: location.href })
  })
    .then((r) => alert(r.ok ? "Sent to Tevrin" : "Failed: " + r.status))
    .catch(() => alert("Could not reach the relay"));
})();
```

Some sites block requests to other hosts with a Content Security Policy. On those pages the bookmarklet fails. Copy the text and use the UI instead.

**The relay.** This Node 24 example has no dependencies. Set `TEVRIN_HOOK_URL` (the webhook `url`), `TEVRIN_HOOK_SECRET`, `RELAY_TOKEN` and `ALLOWED_ORIGINS` (a comma-separated list of sites you'll use it on, or `*`). Serve it over HTTPS.

```js
import { createServer } from "node:http";
import { createHmac, randomUUID, timingSafeEqual } from "node:crypto";

const { TEVRIN_HOOK_URL, TEVRIN_HOOK_SECRET, RELAY_TOKEN, ALLOWED_ORIGINS = "*" } = process.env;
const allowed = ALLOWED_ORIGINS.split(",");

createServer(async (req, res) => {
  const origin = req.headers.origin ?? "";
  const cors = {
    "Access-Control-Allow-Origin": allowed.includes("*") || allowed.includes(origin) ? origin || "*" : "null",
    "Access-Control-Allow-Headers": "Content-Type, Authorization",
    "Access-Control-Allow-Methods": "POST, OPTIONS",
  };
  if (req.method === "OPTIONS") return res.writeHead(204, cors).end();
  if (req.method !== "POST" || req.url !== "/posting") return res.writeHead(404, cors).end();

  const given = Buffer.from(req.headers.authorization ?? "");
  const wanted = Buffer.from(`Bearer ${RELAY_TOKEN}`);
  if (given.length !== wanted.length || !timingSafeEqual(given, wanted)) return res.writeHead(401, cors).end();

  let input;
  try {
    const chunks = [];
    for await (const chunk of req) chunks.push(chunk);
    input = JSON.parse(Buffer.concat(chunks).toString("utf8"));
  } catch {
    return res.writeHead(400, cors).end();
  }
  if (typeof input.text !== "string" || input.text.length === 0 || input.text.length > 50000) {
    return res.writeHead(400, cors).end();
  }

  // Build the exact bytes once, sign them, and send those same bytes.
  const body = JSON.stringify({ text: input.text, url: typeof input.url === "string" ? input.url : undefined });
  const t = Math.floor(Date.now() / 1000);
  const v1 = createHmac("sha256", TEVRIN_HOOK_SECRET).update(`${t}.${body}`).digest("hex");

  const response = await fetch(TEVRIN_HOOK_URL, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-Tevrin-Signature": `t=${t},v1=${v1}`,
      "X-Tevrin-Delivery": randomUUID(),
    },
    body,
  });
  res.writeHead(response.ok ? 200 : 502, cors).end();
}).listen(8787);
```

The relay forwards only `text` and `url`. Add `company` or `title` the same way if you want them. A webhook call is an unauthenticated request to Tevrin, so a leaked relay token lets someone fill your project with runs. Rotate both the relay token and the webhook secret if that happens.

## Schedule the digest

As an Owner, create a schedule for `job-digest`. The cron has 5 fields and is read in the given IANA timezone:

```bash
curl -X POST "$TEVRIN/api/projects/$PID/pipeline-schedules" \
  -H 'Content-Type: application/json' \
  -d '{ "pipelineId": "job-digest", "cron": "0 8 * * 1", "timezone": "Europe/London" }'
```

This writes a digest every Monday at 08:00 London time. You can also start `job-digest` by hand. [Triggers and webhooks](../guides/triggers-and-webhooks.md) covers schedules in full.

### What `digest_stats` contains

The `stats` stage reads the last 30 days of completed applications and computes the numbers in code. The writer agent only turns them into prose.

| Field | Meaning |
| --- | --- |
| `windowDays` | How many days back the digest looks (30) |
| `counts` | Applications by status |
| `sent` | Applications sent: every status but `not_sent` |
| `responseRate` | (`interviewing` + `offer` + `rejected`) / `sent`, to 2 decimal places. 0 when nothing was sent |
| `meanFit` | Mean fit score of sent applications. Null when nothing was sent |
| `meanFitInterviewed` | Mean fit score of applications with `interview = 1`. Null when there are none |
| `brier.interview` | Mean current Brier score for the interview prediction. Null when none is recorded |
| `applications[]` | Newest first. Each has `company`, `title`, `status`, `fitScore` and `sentAt` |

An application's status is the first of these that matches:

1. `not_sent`, when you marked it not sent;
2. `offer`, when `offer = 1`;
3. `interviewing`, when `interview = 1`;
4. `rejected`, when `interview = 0`;
5. `no_response`, when it was sent 21 days or more before the digest runs;
6. `applied`.

Example. The digest runs on 2026-12-28 with five records: A (sent 12-01, fit 80, interview = 1), B (sent 12-02, fit 70, interview = 0), C (sent 12-20, fit 65, no outcome), D (sent 11-30, fit 90, interview = 1 and offer = 1) and E (not sent, fit 62). The statuses are A `interviewing`, B `rejected`, C `applied`, D `offer`, E `not_sent`. Then `sent` is 4, `responseRate` is 3 / 4 = 0.75, `meanFit` is (80 + 70 + 65 + 90) / 4 = 76.25 and `meanFitInterviewed` is (80 + 90) / 2 = 85.

## Privacy

- **The master CV goes to your LLM provider.** The scout, fit scorer, tailor, letter writer and fact-checkers receive it in their prompts. Use a provider you are happy to share your career history with. See [LLM providers](../guides/llm-providers.md). Prompts and stored payloads pass through Tevrin's secret redaction.
- **Contact details don't.** `candidate_contact` is never an agent input. Your email and phone appear only in the rendered pack. A test checks that no recorded prompt contains them.
- **Postings are untrusted data.** A posting can contain text meant to steer the model. Prompts put the posting in a delimited data block and tell the agent to treat it as data. No agent in the pack has tools, so injected instructions can't act. If one did make the model invent a claim, the traceability rules and the fact-checker would reject it.
- **Nothing leaves Tevrin** except the prompts to your provider. The pack makes no outbound calls of its own.
- Your CV, postings and records live in the project. Deleting the project deletes them.
