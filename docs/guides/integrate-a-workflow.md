---
title: Integrate a workflow
parent: Guides
nav_order: 18
---

# Integrate a workflow

A workflow is a published pack: a set of pipelines that Tevrin runs for your software. Your app registers once, gets access to a workflow, then starts runs over HTTP, follows them, decides their gates and reads the artefacts. Runs spend the LLM keys of the app's owner, never the publisher's.

This guide follows one run from start to finish. The routes are in the [Consumer API](../reference/consumer-api.md) reference, and the token endpoint in [OAuth and registration](../reference/oauth.md). A runnable script for the same flow is in `examples/consumer-app/` in the repository.

| Name | What it is | Hosted address |
| --- | --- | --- |
| Auth host | Issues access tokens | `https://auth.tevrin.dev` |
| Consumer API | `/v1/*`, called with the token | `https://api.tevrin.dev` |
| Tevrin web | Where you register apps and request access | `https://www.tevrin.dev` |

The examples use `acme-triage` as the workflow slug, and these variables:

```bash
export AUTH_URL=https://auth.tevrin.dev
export API_URL=https://api.tevrin.dev
export CLIENT_ID=app_…
export CLIENT_SECRET=tevrin_cs_…
```

On the local Kubernetes cluster use `http://localhost:8081` and `http://localhost:8082`. In the dev loop use `http://localhost:5081` and `http://localhost:5082`.

## Register an app

**In the UI.** Open **Apps**, then **New app**. Give it a name. Tevrin shows the client id and the client secret once, with copy buttons. Reloading the app's page shows the client id but never the secret. Each user can have 20 apps.

**With the API.** Dynamic registration (RFC 7591) needs an initial access token, so no one can register apps anonymously.

1. On **Apps**, make an initial access token. It is shown once, lasts 1 hour and is spent by one registration.
2. Register:

```bash
curl -sS -X POST "$AUTH_URL/connect/register" \
  -H "Authorization: Bearer $INITIAL_ACCESS_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"client_name":"Acme triage bot","grant_types":["client_credentials"]}'
```

A success is 201 with `client_id` and `client_secret`. A bad or used token is 401 `invalid_token`. A body that breaks the profile is 400 `invalid_client_metadata`. See the [registration profile](../reference/oauth.md#registration-profile-rfc-7591).

## Get access

Open **Marketplace**, choose the workflow, and use the **Use in an app** panel: pick your app and request access. When the listing is visible to you and listed, access is granted at once. The panel then shows the token and start-run requests filled in for your app.

With the API: `POST /api/apps/{appId}/access` with `{ "packSlug": "acme-triage" }` in a browser session. Repeating it returns 200.

| Access state | Meaning |
| --- | --- |
| `active` | Tokens can carry the workflow's scope and calls are allowed |
| `removed` | You removed it. Request it again when you want it back |
| `blocked` | The publisher blocked the app. A new request gets 403 `ACCESS_BLOCKED` |
| `revoked` | The pack was withdrawn, or you can no longer see a private listing. Request again if the listing allows it |

A private listing is visible only to people on its invite list, and only when their email is verified. See [Publish and share a pack](publish-and-share.md).

If the workflow needs credentials of its own (for example an API key for a service it calls), the app's **Access** page lists each secret, which hosts it is sent to, and whether it is set. You give the value there, in a browser session. A run that needs one you haven't set is refused with 409 `SECRET_REQUIRED`.

Last, give the app an LLM binding: on the app's **Settings** page, choose a provider, a model and one of your LLM connections. With no usable binding, a start is refused with 409 `PROVIDER_NOT_CONFIGURED`.

## Get a token

Request the scope `pack:<slug>` of each workflow you will call. Tokens last 30 minutes (`expires_in: 1800`). Request a new one when it expires, or when a call answers 401.

**curl**

```bash
curl -sS -X POST "$AUTH_URL/connect/token" \
  -u "$CLIENT_ID:$CLIENT_SECRET" \
  -d grant_type=client_credentials \
  -d scope=pack:acme-triage
```

Expected: 200 with `{"access_token":"…","token_type":"Bearer","expires_in":1800,"scope":"pack:acme-triage"}`. Keep the token in a variable:

```bash
TOKEN=$(curl -sS -X POST "$AUTH_URL/connect/token" -u "$CLIENT_ID:$CLIENT_SECRET" \
  -d grant_type=client_credentials -d scope=pack:acme-triage | jq -r .access_token)
```

**C#**

```csharp
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

var authUrl = Environment.GetEnvironmentVariable("AUTH_URL")!;
var clientId = Environment.GetEnvironmentVariable("CLIENT_ID")!;
var clientSecret = Environment.GetEnvironmentVariable("CLIENT_SECRET")!;

using var http = new HttpClient();
using var request = new HttpRequestMessage(HttpMethod.Post, $"{authUrl}/connect/token")
{
    Content = new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "client_credentials",
        ["scope"] = "pack:acme-triage",
    }),
};
request.Headers.Authorization = new AuthenticationHeaderValue(
    "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}")));

using var response = await http.SendAsync(request);
response.EnsureSuccessStatusCode();
using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
var token = json.RootElement.GetProperty("access_token").GetString()!;
```

**TypeScript** (Node 18 or newer, built-in `fetch`)

```ts
const basic = Buffer.from(`${process.env.CLIENT_ID}:${process.env.CLIENT_SECRET}`).toString('base64')
const response = await fetch(`${process.env.AUTH_URL}/connect/token`, {
  method: 'POST',
  headers: { Authorization: `Basic ${basic}`, 'Content-Type': 'application/x-www-form-urlencoded' },
  body: new URLSearchParams({ grant_type: 'client_credentials', scope: 'pack:acme-triage' }),
})
if (!response.ok) throw new Error(`token request failed: ${response.status} ${await response.text()}`)
const { access_token: token } = (await response.json()) as { access_token: string }
```

**Python** (with `requests`)

```python
import os
import requests

response = requests.post(
    f"{os.environ['AUTH_URL']}/connect/token",
    auth=(os.environ["CLIENT_ID"], os.environ["CLIENT_SECRET"]),
    data={"grant_type": "client_credentials", "scope": "pack:acme-triage"},
    timeout=10,
)
response.raise_for_status()
token = response.json()["access_token"]
```

Never put the client secret in a browser or a mobile app. Call the auth host from your server.

## Discover workflows

```bash
curl -sS "$API_URL/v1/workflows" -H "Authorization: Bearer $TOKEN"
```

Expected: 200 with `{ "items": [ … ] }` listing every workflow the app has active access to, each with `slug`, `title`, `scope` and `latestVersion`. Listing needs a valid token only, not a scope.

```bash
curl -sS "$API_URL/v1/workflows/acme-triage" -H "Authorization: Bearer $TOKEN"
```

Expected: 200. For each pipeline you get its `id`, the `triggers`, the `approvalModes`, the `inputs` with their JSON Schemas, the `gates` and the `outputs`. A `secrets` list says which credentials you may or must provide and whether this app has set them. Add `?version=1.0.0` to describe an older version.

## Start a run

Send the pipeline id from the description, the inputs by artefact key, and optionally an approval mode, a subject and a version.

The inputs depend on the workflow: take their keys and schemas from its description. This example is for a made-up `ticket` input.

```bash
curl -sS -i -X POST "$API_URL/v1/workflows/acme-triage/runs" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  -H "Idempotency-Key: ticket-4711" \
  -d '{"pipeline":"acme-triage.triage","subject":"tenant-17","inputs":{"ticket":{"text":"The export button is broken"}}}'
```

Expected: 201 with a `Location: /v1/runs/{runId}` header and the run:

```json
{ "id": "…", "workflow": "acme-triage", "pipeline": "acme-triage.triage", "version": "1.2.0", "subject": "tenant-17",
  "status": "running", "currentStage": "…", "approvalMode": "advisory", "startedAt": "…", "completedAt": null }
```

`status` is derived from the run's work: `running` while a stage's job is queued or running, `waiting_on_gate` while a gate is pending, `waiting_on_input` while it needs an input, `active` between steps, then `completed`, `failed` or `cancelled`.

| Field | Notes |
| --- | --- |
| `pipeline` | The pipeline id from the description. A published user pack's ids look like `<slug>.<key>` |
| `inputs` | Artefacts by key. Each is checked against its JSON Schema (400 `INPUT_INVALID`) |
| `approvalMode` | One of the pipeline's `approvalModes`. Default: its default mode |
| `subject` | Your own label for whose run this is. See [Subjects](#subjects) |
| `version` | A published version. Default: the newest |

### Markdown inputs

In the description, a Markdown input has `"format": "markdown"` and no schema. Send it as a JSON string, with `\n` for line breaks. The artefact's version 1 is the text exactly as sent. An object or an array gives 400 `INPUT_INVALID`.

```json
{ "pipeline": "acme-ops.incident", "inputs": { "incident_notes": "# Incident notes\n\n## What happened\n\nThe export failed." } }
```

To submit it while the run is `waiting_on_input`, send `POST /v1/runs/{runId}/inputs/incident_notes` (200 with the run) with `{ "value": "# Incident notes\n\n## What happened\n..." }`.

### Idempotency

Send `Idempotency-Key` (1 to 128 visible ASCII characters) so a retry after a timeout doesn't start a second run. For 24 hours, the same app, key and body returns the first run with **200** and `Idempotency-Replayed: true`. The same key with a different body is 409 `IDEMPOTENCY_CONFLICT`. Bodies are compared byte for byte, so build the body the same way each time. Without the header, every call starts a run.

### Limits

| Limit | Value | Answer |
| --- | --- | --- |
| Requests | 120 per minute per app | 429 `RATE_LIMITED` with `Retry-After` |
| Active runs | 10 per app | 429 `QUOTA_EXCEEDED`, `reason` `activeRuns` |
| Run starts | 1,000 per app per UTC day | 429 `QUOTA_EXCEEDED`, `reason` `dailyRuns` |
| Workspaces | 10,000 per app per workflow | 429 `QUOTA_EXCEEDED`, `reason` `workspaces` |
| Request body | 1 MB | 413 with `errorCode` `VALIDATION` |

## Follow a run

**Poll.** `GET /v1/runs/{runId}` returns the run. Poll every few seconds, backing off, until `status` is a final one.

| `status` | Meaning | What to do |
| --- | --- | --- |
| `active`, `running` | Working | Keep polling |
| `waiting_on_gate` | A gate needs a decision | [Decide the gate](#decide-a-gate) |
| `waiting_on_input` | An input artefact is missing | `POST /v1/runs/{runId}/inputs/{artifactKey}` with `{ "value": … }` |
| `completed` | Finished. A veto also ends as completed, with the outcome `vetoed` | [Read the artefacts](#read-the-artefacts) |
| `failed`, `cancelled` | Ended | Read the timeline for the failing stage |

Other reads: `/stages` (state and times per stage), `/timeline` (cursor paging, oldest first), `/gates`, `/outcomes`. For an agent step the timeline shows status, timings and the output artefact only. Prompts and tool requests are never returned.

**Webhooks.** Instead of polling, register a webhook (up to 5 per app, HTTPS only, public hosts only, port 443). The app's owner does it with `POST /api/apps/{appId}/webhooks` and `{ "url": "https://…", "events": ["gate.pending", "run.completed"] }`, in a browser session: a personal access token gets 403, because the answer shows the signing secret once. The events are `run.started`, `run.completed`, `run.failed`, `run.cancelled`, `run.vetoed`, `gate.pending`, `gate.decided` and `input.required`. `GET /api/apps/{appId}/webhooks/{id}/deliveries` lists the last 30 days of deliveries with their status. `POST …/{id}/test` sends a `ping`: a second test within a minute of a pending one gets 429, and a paused webhook gets 409.

A delivery is a POST with a JSON body and these headers:

| Header | Value |
| --- | --- |
| `X-Tevrin-Signature` | `t=<unix seconds>,v1=<hex>`. See below |
| `X-Tevrin-Delivery` | The delivery id. Use it to ignore repeats |
| `X-Tevrin-Event` | The event type |
| `Content-Type` | `application/json; charset=utf-8` |

```json
{ "id": "…", "type": "gate.pending", "createdAt": "2026-12-09T10:00:00Z",
  "app": { "id": "…", "clientId": "app_…" },
  "workflow": { "slug": "acme-triage", "version": "1.2.0" },
  "run": { "id": "…", "pipeline": "acme-triage.triage", "status": "waiting_on_gate", "subject": "tenant-17" },
  "gate": { "id": "…", "type": "triage_approval", "stage": "review" } }
```

The body has ids and states, never artefact content. Fetch the content through the API. A `ping` has only `id`, `type`, `createdAt` and `app`.

Answer with any 2xx within 10 seconds. Anything else, a timeout or a blocked address is a failed attempt. Tevrin retries after 1 minute, 5 minutes, 30 minutes, 2 hours and 12 hours, then marks the delivery failed. After 20 failed deliveries in a row the webhook pauses and its owner is emailed. Deliveries are kept 30 days.

### Verify the signature

Always verify. The signature is `HMAC-SHA256` with your webhook secret as the key (UTF-8), over the text `<t>.<raw body>`: the timestamp from the header, a dot, then the exact bytes received. The result is lowercase hex in `v1`.

1. Read the **raw** body bytes before any JSON parsing. Re-serialised JSON gives a different signature.
2. Parse `t` and every `v1` from the header.
3. Reject when `|now - t|` is more than **300 seconds**. This stops replays of an old delivery. Keep your server clock correct.
4. Compute the HMAC for your secret and compare it with each `v1` in constant time. Accept when any matches.

**Two `v1` values.** When you rotate a webhook's secret, the old one keeps working for 24 hours. During that time each delivery carries two signatures, `t=…,v1=<new>,v1=<old>`. Verifying with your current secret accepts the delivery, and so does the old secret, so a receiver you haven't updated yet keeps working. After 24 hours there is one `v1` again.

**TypeScript** (Node, no dependencies)

```ts
import { createHmac, timingSafeEqual } from 'node:crypto'

const TOLERANCE_SECONDS = 300

export function verifyTevrinSignature(header: string | undefined, rawBody: Buffer, secrets: string[], nowSeconds = Date.now() / 1000): boolean {
  if (!header || header.length > 1024 || secrets.length === 0) return false
  let timestamp: number | undefined
  const signatures: Buffer[] = []
  for (const part of header.split(',')) {
    const eq = part.indexOf('=')
    if (eq <= 0) return false
    const key = part.slice(0, eq).trim()
    const value = part.slice(eq + 1).trim()
    if (key === 't') {
      if (timestamp !== undefined || !/^\d+$/.test(value)) return false
      timestamp = Number(value)
    } else if (key === 'v1') {
      if (!/^[0-9a-f]{64}$/i.test(value)) return false
      signatures.push(Buffer.from(value, 'hex'))
    }
  }
  if (timestamp === undefined || signatures.length === 0) return false
  if (Math.abs(nowSeconds - timestamp) > TOLERANCE_SECONDS) return false

  let matched = false
  for (const secret of secrets) {
    const expected = createHmac('sha256', secret).update(`${timestamp}.`).update(rawBody).digest()
    for (const signature of signatures) {
      matched = timingSafeEqual(expected, signature) || matched
    }
  }
  return matched
}
```

In Express, read the raw body (`express.raw({ type: 'application/json' })`) and call `verifyTevrinSignature(req.header('X-Tevrin-Signature'), req.body, [process.env.WEBHOOK_SECRET!])`. Reply 401 when it returns false.

**Python** (standard library)

```python
import hashlib
import hmac
import re
import time

TOLERANCE_SECONDS = 300


def verify_tevrin_signature(header, raw_body: bytes, secrets, now=None) -> bool:
    if not header or len(header) > 1024 or not secrets:
        return False
    timestamp = None
    signatures = []
    for part in header.split(","):
        key, sep, value = part.partition("=")
        key, value = key.strip(), value.strip()
        if not sep or not key:
            return False
        if key == "t":
            if timestamp is not None or not re.fullmatch(r"\d+", value):
                return False
            timestamp = int(value)
        elif key == "v1":
            if not re.fullmatch(r"[0-9a-fA-F]{64}", value):
                return False
            signatures.append(bytes.fromhex(value))
    if timestamp is None or not signatures:
        return False
    if abs((time.time() if now is None else now) - timestamp) > TOLERANCE_SECONDS:
        return False

    matched = False
    for secret in secrets:
        message = f"{timestamp}.".encode("ascii") + raw_body
        expected = hmac.new(secret.encode("utf-8"), message, hashlib.sha256).digest()
        for signature in signatures:
            matched = hmac.compare_digest(expected, signature) or matched
    return matched
```

In Flask, use `request.get_data()` for the raw body. The same algorithm in C# is `PipelineWebhookSignature` in `Tevrin.Engine.Domain` (the code Tevrin signs with).

**Test vector.** With the secret `whsec` and the body `{"a":1}` (7 bytes, no newline) at `t=1700000000`, the signed text is `1700000000.{"a":1}` and the header is `t=1700000000,v1=8ad37ba156048ae0e0a5533c75cdf26fee88b07f93cb57ee4c80adb053012032`. Pass `now=1700000100` to your function and it must accept this. With `now=1700000301` it must refuse.

### Rotate secrets

| Secret | How | Effect |
| --- | --- | --- |
| Client secret | **Rotate secret** on the app's page, in a browser session | Replaced at once. The old one stops working, so deploy the new one first or accept a short gap. Tokens already issued stay valid until they expire |
| Webhook secret | `POST /api/apps/{appId}/webhooks/{id}/rotate` in a browser session | The new secret is shown once. Both secrets sign for 24 hours, so deploy the new one in that window |

## Decide a gate

When a run is `waiting_on_gate` (or you get `gate.pending`), list its gates:

```bash
curl -sS "$API_URL/v1/runs/$RUN_ID/gates" -H "Authorization: Bearer $TOKEN"
```

Find the gate with `"status": "pending"`. Approve it:

```bash
curl -sS -X POST "$API_URL/v1/runs/$RUN_ID/gates/$GATE_ID/approve" \
  -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"comment":"Looks right","decidedBy":"sam@acme.test"}'
```

Expected: 200 with the gate, now `approved`. The run continues. To reject, post to `/reject` with an optional `comment` and `decidedBy`.

| Field | Notes |
| --- | --- |
| `comment` | Optional. Shown with the decision |
| `decidedBy` | Optional label for the person in your system, at most 200 characters. Tevrin records the actor as `app:<clientId>` and shows your label next to it |
| `choice` | Approve only. The variant (`v1`, `v2`, …) of a `variant_select` gate |

The app's owner sees the decision on the run's page under **Apps**, and can also decide gates there. A second decision on a decided gate is 409 `GATE_NOT_PENDING`.

## Read the artefacts

```bash
curl -sS "$API_URL/v1/runs/$RUN_ID/artifacts" -H "Authorization: Bearer $TOKEN"
```

Expected: 200 with each artefact key and its versions, newest first. Read one version with its content:

```bash
curl -sS "$API_URL/v1/runs/$RUN_ID/artifacts/triage_report/versions/1" -H "Authorization: Bearer $TOKEN"
```

`content` is a string: JSON artefacts hold JSON text, Markdown artefacts hold Markdown. `intact` is false if the content no longer matches its hash.

## Subjects

`subject` is your label for whose run this is, typically your own user or tenant id. It matches `^[A-Za-z0-9._:@-]{1,128}$` and defaults to `default`. Tevrin treats it as a label, never as an identity.

Each `(app, workflow, subject)` has its own workspace, created on its first run. Everything a pipeline keeps per project is therefore kept per subject: project-scope artefacts, the history a run reads from earlier runs, feedback and run concurrency. Two subjects never see each other's data. Filter with `GET /v1/workflows/{slug}/runs?subject=tenant-17`. The app's owner can delete a workspace and its runs under **Apps**.

## Errors and what to do

Errors are problem details with an `errorCode`. Branch on `errorCode`, not on the text. 401 and 403 also carry `WWW-Authenticate` (RFC 6750).

| Status | `errorCode` | Meaning | What to do |
| --- | --- | --- | --- |
| 401 | `UNAUTHENTICATED` | No token, or an expired one, or one from another issuer or for another audience | Get a new token and retry once. If it still fails, check `AUTH_URL` matches the issuer the API trusts |
| 403 | `APP_DISABLED` | The app is disabled or deleted | Enable the app in Tevrin, or stop |
| 403 | `INSUFFICIENT_SCOPE` | The token lacks `pack:<slug>` | Request a token with that scope. The `WWW-Authenticate` header names it |
| 403 | `ACCESS_REVOKED` | The app's access ended: removed, blocked, the pack withdrawn, or the owner lost sight of the listing | Don't retry. Request access again in Tevrin, if the listing allows it |
| 404 | `NOT_FOUND` | An unknown workflow, a workflow the app never had access to, a run in another app's workspace, or a missing version, gate or artefact | Check the id. The API gives the same answer for "unknown" and "not yours" |
| 400 | `VALIDATION` | A malformed field: a bad subject, cursor, limit or body. A body over 1 MB is 413 with this code | Fix the field named in the error |
| 400 | `INPUT_INVALID` | An input fails its JSON Schema | Fix the input against the schema from the workflow description |
| 400 | `INVALID_DECISION` | The reject or approve is not allowed for this gate | Read the `detail` and decide again |
| 400 | `VARIANT_CHOICE_INVALID` | `choice` isn't one of the gate's variants | Send a listed variant |
| 409 | `PROVIDER_NOT_CONFIGURED` | The app has no usable LLM binding | Set the binding on the app's **Settings** page |
| 409 | `SECRET_REQUIRED` | The workflow needs a credential you haven't set, or haven't confirmed for the hosts this version sends it to. `secrets[]` names them | Set them under **Apps → Access** |
| 409 | `PACK_VERSION_UNAVAILABLE` | The workflow or the version you named is withdrawn or doesn't exist | Drop `version` to use the latest, or pick another |
| 409 | `RUN_ALREADY_ACTIVE` | The pipeline allows one run at a time for this subject | Wait for the active run, or cancel it |
| 409 | `IDEMPOTENCY_CONFLICT` | The key was used with a different body | Use a new key for a new request |
| 409 | `GATE_NOT_PENDING` | The gate was already decided or cancelled | Read the gate and carry on |
| 409 | `RUN_NOT_ACTIVE` | The run has finished or was cancelled | Read the final state |
| 409 | `OUTCOME_TARGET_MISSING` | The outcome points at an artefact the run doesn't have | Name an existing artefact and version |
| 409 | `DEFINITION_UNAVAILABLE` | This run's pipeline version can't be run by this Tevrin build | Contact the instance operator |
| 429 | `RATE_LIMITED` | Over 120 requests a minute | Wait `Retry-After` seconds, then retry with back-off |
| 429 | `QUOTA_EXCEEDED` | An active run, daily run or workspace quota is full. `reason` names which | Wait for runs to finish, or until the next UTC day. Don't retry in a tight loop |
| 5xx | | A server fault | Retry GETs with back-off. Retry a start only with the same `Idempotency-Key` |

OAuth errors from the auth host (`invalid_client`, `invalid_scope`, `unsupported_grant_type`, `rate_limited`) are in [OAuth and registration](../reference/oauth.md#token-errors). `invalid_scope` means the app has no active access to a scope you asked for, or the pack doesn't exist.

## Quick start

With a local stack and a seeded pack, these commands give the statuses shown:

| Step | Command | Status |
| --- | --- | --- |
| Token | `POST $AUTH_URL/connect/token` | 200 |
| List | `GET $API_URL/v1/workflows` | 200 |
| Describe | `GET $API_URL/v1/workflows/acme-triage` | 200 |
| Start | `POST $API_URL/v1/workflows/acme-triage/runs` | 201 |
| Repeat the start with the same key and body | the same call | 200 and `Idempotency-Replayed: true` |
| Read the run | `GET $API_URL/v1/runs/$RUN_ID` | 200 |
| Approve | `POST $API_URL/v1/runs/$RUN_ID/gates/$GATE_ID/approve` | 200 |
| Artefacts | `GET $API_URL/v1/runs/$RUN_ID/artifacts` | 200 |
| No token | `GET $API_URL/v1/workflows` | 401 with `WWW-Authenticate: Bearer` |

The deploy smoke test (`deploy/scripts/smoke-consumer.sh`) runs the token, list, describe, start and read steps against a deployed environment.
