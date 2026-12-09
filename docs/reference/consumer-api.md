---
title: Consumer API
parent: Reference
nav_order: 9
---

{% raw %}
<!-- Generated from backend/openapi/consumer-api.json by scripts/gen-consumer-api-docs.mjs (FR-504).
     Don't edit by hand: run `node scripts/gen-consumer-api-docs.mjs` and commit the result. CI fails when it is stale. -->

# Consumer API reference

Start and follow Tevrin workflows from your own software. Authenticate with an access token from the client credentials grant at the token URL, requesting each workflow's scope pack:&lt;slug&gt;.

Contract version: `v1`. Changes after 1.0.0 are additive within `/v1`. For a walk-through with code, see [Integrate a workflow](../guides/integrate-a-workflow.md). For the token endpoint and registration, see [OAuth and registration](oauth.md).

## Basics

| Topic | Detail |
| --- | --- |
| Base URL | The consumer host: `https://api.tevrin.dev` on production, `http://localhost:8082` on the local cluster, `http://localhost:5082` in the dev loop |
| Authentication | OAuth 2 client credentials. Token URL: `https://auth.tevrin.dev/connect/token` on the hosted product. Send `Authorization: Bearer <access_token>` |
| Scope | Each workflow has the scope `pack:<slug>`. Request it at the token endpoint |
| Content type | Requests and responses are `application/json`. Errors are `application/problem+json` |
| Request size | At most 1 MB |
| Rate limit | 120 requests per minute per app. Over it: 429 `RATE_LIMITED` with `Retry-After` |
| `Idempotency-Key` | Optional request header on `POST /v1/workflows/{slug}/runs`: 1 to 128 visible ASCII characters |
| `Idempotency-Replayed` | Response header, `true`, on the 200 that repeats an earlier start |
| `Location` | Response header on a created run: `/v1/runs/{runId}` |
| `Retry-After` | Response header on 429: whole seconds to wait |
| `WWW-Authenticate` | Response header on 401 and 403 (RFC 6750): `Bearer`, with `error="invalid_token"` or `error="insufficient_scope", scope="pack:<slug>"` |

Every error has this body, and `errorCode` is the value to branch on:

```json
{ "type": "…", "title": "…", "status": 409, "detail": "…", "errorCode": "RUN_ALREADY_ACTIVE", "traceId": "…" }
```

## Routes

| Method | Path | Operation | Summary |
| --- | --- | --- | --- |
| GET | [`/v1/workflows`](#get-v1-workflows) | `ListWorkflows` | The workflows this app has active access to (an active grant, the pack not withdrawn, the listing still visible to the app's owner), in title order. |
| GET | [`/v1/workflows/{slug}`](#get-v1-workflows-slug) | `GetWorkflow` | One version of a workflow (the latest published, or ?version=): per pipeline its id, triggers, approval modes, inputs with their JSON Schemas, gates and outputs; and the secrets this app may or must provide, with their hosts and whether it has set them (never a value). |
| GET | [`/v1/runs/{runId}`](#get-v1-runs-runid) | `GetRun` | One of this app's runs. |
| GET | [`/v1/runs/{runId}/artifacts`](#get-v1-runs-runid-artifacts) | `GetRunArtifacts` | The run's artifacts with their versions. |
| GET | [`/v1/runs/{runId}/artifacts/{key}/versions/{version}`](#get-v1-runs-runid-artifacts-key-versions-version) | `GetRunArtifactVersion` | One artifact version with its content. |
| POST | [`/v1/runs/{runId}/cancel`](#post-v1-runs-runid-cancel) | `CancelRun` | Cancel the run (its pending gates and queued work end). |
| GET | [`/v1/runs/{runId}/gates`](#get-v1-runs-runid-gates) | `GetRunGates` | The run's gates, pending and decided, with who decided (app:&lt;clientId&gt; and its label for an app's decision). |
| POST | [`/v1/runs/{runId}/gates/{gateId}/approve`](#post-v1-runs-runid-gates-gateid-approve) | `ApproveRunGate` | Approve a pending gate ({ comment?, choice?, decidedBy? }; choice is a variant_select gate's variant). |
| POST | [`/v1/runs/{runId}/gates/{gateId}/reject`](#post-v1-runs-runid-gates-gateid-reject) | `RejectRunGate` | Reject a pending gate ({ comment?, decidedBy? }); the stage's on_reject applies, or the run fails. |
| POST | [`/v1/runs/{runId}/inputs/{artifactKey}`](#post-v1-runs-runid-inputs-artifactkey) | `SubmitRunInput` | Give an input the run is waiting on ({ value }), checked against its JSON Schema. |
| GET | [`/v1/runs/{runId}/outcomes`](#get-v1-runs-runid-outcomes) | `ListRunOutcomes` | The run's outcome scores, filtered by agentRunId or by artifactKey (and version, variant). |
| POST | [`/v1/runs/{runId}/outcomes`](#post-v1-runs-runid-outcomes) | `CreateRunOutcome` | Record an outcome score for the run (a declared metric or a free-form one with its target). |
| GET | [`/v1/runs/{runId}/stages`](#get-v1-runs-runid-stages) | `GetRunStages` | The run's stages with their state and times. |
| GET | [`/v1/runs/{runId}/timeline`](#get-v1-runs-runid-timeline) | `GetRunTimeline` | The run's timeline, oldest first, cursor paging. |
| GET | [`/v1/workflows/{slug}/runs`](#get-v1-workflows-slug-runs) | `ListRuns` | This app's runs of the workflow, newest first, filtered by subject, status and pipeline id; cursor paging (limit 1–200, default 50). |
| POST | [`/v1/workflows/{slug}/runs`](#post-v1-workflows-slug-runs) | `StartRun` | Start a run in the subject's workspace (created on its first run) on the latest published version, or ?version in the body. |
| GET | `/health/live` | `GetHealthLive` | Liveness: the process is up. |
| GET | `/health/ready` | `GetHealthReady` | Readiness: the database is reachable, all EF Core migrations are applied and the official packs loaded. |

## Route details

### Workflows

#### GET /v1/workflows

<a id="get-v1-workflows"></a>

Operation `ListWorkflows`. The workflows this app has active access to (an active grant, the pack not withdrawn, the listing still visible to the app's owner), in title order.

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [WorkflowListDto](#workflowlistdto) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/workflows/{slug}

<a id="get-v1-workflows-slug"></a>

Operation `GetWorkflow`. One version of a workflow (the latest published, or ?version=): per pipeline its id, triggers, approval modes, inputs with their JSON Schemas, gates and outputs; and the secrets this app may or must provide, with their hosts and whether it has set them (never a value). 404 NOT_FOUND for a workflow the app has never had access to, or a version that isn't published.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `slug` | path | yes | string |  |
| `version` | query | no | string |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [WorkflowDto](#workflowdto) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

### Runs

#### GET /v1/runs/{runId}

<a id="get-v1-runs-runid"></a>

Operation `GetRun`. One of this app's runs. 404 NOT_FOUND for a run that isn't in one of the app's workspaces.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerRunDto](#consumerrundto) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/artifacts

<a id="get-v1-runs-runid-artifacts"></a>

Operation `GetRunArtifacts`. The run's artifacts with their versions.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [PipelineArtifactDto](#pipelineartifactdto)[] |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/artifacts/{key}/versions/{version}

<a id="get-v1-runs-runid-artifacts-key-versions-version"></a>

Operation `GetRunArtifactVersion`. One artifact version with its content.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `key` | path | yes | string |  |
| `version` | path | yes | integer (int32) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [PipelineArtifactVersionDto](#pipelineartifactversiondto) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/runs/{runId}/cancel

<a id="post-v1-runs-runid-cancel"></a>

Operation `CancelRun`. Cancel the run (its pending gates and queued work end). 409 RUN_NOT_ACTIVE for a finished run.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerRunDto](#consumerrundto) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/gates

<a id="get-v1-runs-runid-gates"></a>

Operation `GetRunGates`. The run's gates, pending and decided, with who decided (app:&lt;clientId&gt; and its label for an app's decision).

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerGateDto](#consumergatedto)[] |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/runs/{runId}/gates/{gateId}/approve

<a id="post-v1-runs-runid-gates-gateid-approve"></a>

Operation `ApproveRunGate`. Approve a pending gate ({ comment?, choice?, decidedBy? }; choice is a variant_select gate's variant). The run continues. 409 GATE_NOT_PENDING, RUN_NOT_ACTIVE; 400 VARIANT_CHOICE_INVALID or VALIDATION.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `gateId` | path | yes | string (uuid) |  |

Request body (`application/json`): [DecideGateRequest](#decidegaterequest) or null

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerGateDto](#consumergatedto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/runs/{runId}/gates/{gateId}/reject

<a id="post-v1-runs-runid-gates-gateid-reject"></a>

Operation `RejectRunGate`. Reject a pending gate ({ comment?, decidedBy? }); the stage's on_reject applies, or the run fails. 409 GATE_NOT_PENDING, RUN_NOT_ACTIVE; 400 INVALID_DECISION or VALIDATION.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `gateId` | path | yes | string (uuid) |  |

Request body (`application/json`): [DecideGateRequest](#decidegaterequest) or null

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerGateDto](#consumergatedto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/runs/{runId}/inputs/{artifactKey}

<a id="post-v1-runs-runid-inputs-artifactkey"></a>

Operation `SubmitRunInput`. Give an input the run is waiting on ({ value }), checked against its JSON Schema. 400 INPUT_INVALID; 409 RUN_NOT_ACTIVE.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `artifactKey` | path | yes | string |  |

Request body (`application/json`, required): [SubmitRunInputRequest](#submitruninputrequest)

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerRunDto](#consumerrundto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/outcomes

<a id="get-v1-runs-runid-outcomes"></a>

Operation `ListRunOutcomes`. The run's outcome scores, filtered by agentRunId or by artifactKey (and version, variant).

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `agentRunId` | query | no | string (uuid) |  |
| `artifactKey` | query | no | string |  |
| `version` | query | no | integer (int32) |  |
| `variant` | query | no | string |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [OutcomeScoreDto](#outcomescoredto)[] |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/runs/{runId}/outcomes

<a id="post-v1-runs-runid-outcomes"></a>

Operation `CreateRunOutcome`. Record an outcome score for the run (a declared metric or a free-form one with its target). 409 OUTCOME_TARGET_MISSING.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

Request body (`application/json`, required): [CreateOutcomeScoreRequest](#createoutcomescorerequest)

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 201 | Created | [OutcomeScoreDto](#outcomescoredto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/stages

<a id="get-v1-runs-runid-stages"></a>

Operation `GetRunStages`. The run's stages with their state and times.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [PipelineStageDto](#pipelinestagedto)[] |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/runs/{runId}/timeline

<a id="get-v1-runs-runid-timeline"></a>

Operation `GetRunTimeline`. The run's timeline, oldest first, cursor paging. An agent run shows its status, timings and output artifact only: never its prompt, model, tokens or tool requests.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `runId` | path | yes | string (uuid) |  |
| `cursor` | query | no | string |  |
| `limit` | query | no | integer (int32) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [PipelineTimelinePageDto](#pipelinetimelinepagedto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### GET /v1/workflows/{slug}/runs

<a id="get-v1-workflows-slug-runs"></a>

Operation `ListRuns`. This app's runs of the workflow, newest first, filtered by subject, status and pipeline id; cursor paging (limit 1–200, default 50).

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `slug` | path | yes | string |  |
| `subject` | query | no | string |  |
| `status` | query | no | string |  |
| `pipeline` | query | no | string |  |
| `cursor` | query | no | string |  |
| `limit` | query | no | integer (int32) |  |

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerRunListDto](#consumerrunlistdto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

#### POST /v1/workflows/{slug}/runs

<a id="post-v1-workflows-slug-runs"></a>

Operation `StartRun`. Start a run in the subject's workspace (created on its first run) on the latest published version, or ?version in the body. Idempotency-Key (1–128 visible ASCII): the same key and body within 24 hours return the first run with 200 and Idempotency-Replayed: true; another body is 409 IDEMPOTENCY_CONFLICT. 400 INPUT_INVALID or VALIDATION; 409 PROVIDER_NOT_CONFIGURED (the app has no usable LLM binding), SECRET_REQUIRED (secrets[] names what to provide), PACK_VERSION_UNAVAILABLE, RUN_ALREADY_ACTIVE; 429 QUOTA_EXCEEDED (reason: activeRuns, dailyRuns or workspaces) with Retry-After.

| Parameter | In | Required | Type | Description |
| --- | --- | --- | --- | --- |
| `slug` | path | yes | string |  |

Header `Idempotency-Key` (optional): see [Basics](#basics).

Request body (`application/json`, required): [StartRunRequest](#startrunrequest)

| Status | Meaning | Body | Headers |
| --- | --- | --- | --- |
| 200 | OK | [ConsumerRunDto](#consumerrundto) |  |
| 201 | Created | [ConsumerRunDto](#consumerrundto) |  |
| 400 | Bad Request | [ProblemDetails](#problemdetails) |  |
| 401 | UNAUTHENTICATED: no access token, or one that is expired or not for this API. | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 403 | APP_DISABLED, INSUFFICIENT_SCOPE (the token lacks pack:&lt;slug&gt;) or ACCESS_REVOKED (the app's access ended). | [ProblemDetails](#problemdetails) | `WWW-Authenticate` |
| 404 | NOT_FOUND: the app has never had access to the workflow (an unknown workflow looks the same), or the version or run isn't there. | [ProblemDetails](#problemdetails) |  |
| 409 | Conflict | [ProblemDetails](#problemdetails) |  |
| 429 | RATE_LIMITED: too many requests for this app; retry after Retry-After seconds. | [ProblemDetails](#problemdetails) | `Retry-After` |

## Errors named in the contract

These `errorCode` values appear in the route descriptions above. [Integrate a workflow](../guides/integrate-a-workflow.md#errors-and-what-to-do) says what to do about each one. Any route can also answer `UNAUTHENTICATED`, `APP_DISABLED`, `INSUFFICIENT_SCOPE`, `ACCESS_REVOKED` and `RATE_LIMITED`.

| Code | Routes that name it |
| --- | --- |
| `ACCESS_REVOKED` | 16 routes |
| `APP_DISABLED` | 16 routes |
| `GATE_NOT_PENDING` | `POST /v1/runs/{runId}/gates/{gateId}/approve`, `POST /v1/runs/{runId}/gates/{gateId}/reject` |
| `IDEMPOTENCY_CONFLICT` | `POST /v1/workflows/{slug}/runs` |
| `INPUT_INVALID` | `POST /v1/runs/{runId}/inputs/{artifactKey}`, `POST /v1/workflows/{slug}/runs` |
| `INSUFFICIENT_SCOPE` | 16 routes |
| `INVALID_DECISION` | `POST /v1/runs/{runId}/gates/{gateId}/reject` |
| `NOT_FOUND` | 15 routes |
| `OUTCOME_TARGET_MISSING` | `POST /v1/runs/{runId}/outcomes` |
| `PACK_VERSION_UNAVAILABLE` | `POST /v1/workflows/{slug}/runs` |
| `PROVIDER_NOT_CONFIGURED` | `POST /v1/workflows/{slug}/runs` |
| `QUOTA_EXCEEDED` | `POST /v1/workflows/{slug}/runs` |
| `RATE_LIMITED` | 16 routes |
| `RUN_ALREADY_ACTIVE` | `POST /v1/workflows/{slug}/runs` |
| `RUN_NOT_ACTIVE` | `POST /v1/runs/{runId}/cancel`, `POST /v1/runs/{runId}/gates/{gateId}/approve`, `POST /v1/runs/{runId}/gates/{gateId}/reject`, `POST /v1/runs/{runId}/inputs/{artifactKey}` |
| `SECRET_REQUIRED` | `POST /v1/workflows/{slug}/runs` |
| `UNAUTHENTICATED` | 16 routes |
| `VALIDATION` | `POST /v1/runs/{runId}/gates/{gateId}/approve`, `POST /v1/runs/{runId}/gates/{gateId}/reject`, `POST /v1/workflows/{slug}/runs` |
| `VARIANT_CHOICE_INVALID` | `POST /v1/runs/{runId}/gates/{gateId}/approve` |

## Schemas

### AgentRunStatus

<a id="agentrunstatus"></a>

One of: `queued`, `running`, `succeeded`, `failed`, `cancelled`, `null`.

### ApprovalMode

<a id="approvalmode"></a>

Project approval mode (§4.2).

One of: `strict`, `advisory`, `autonomous`.

### ArtifactStatus

<a id="artifactstatus"></a>

One of: `draft`, `locked`, `rejected`, `superseded`, `invalidated`, `corrupted`, `null`.

### ConsumerGateDto

<a id="consumergatedto"></a>

A gate of the run, the engine's without host-only fields (project, reviewer) and without the pack's request details: a tool call's arguments, an external handler's name and the external request body it would send (`payload.payload`). `decidedBy` is the actor (`app:<clientId>` when an app decided) and `decidedByLabel` the app's label; a gate a person decided in Tevrin has `decidedBy` `user`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `runId` | string (uuid) | yes |  |
| `type` | string | yes |  |
| `title` | string | yes |  |
| `stageId` | string or null | yes |  |
| `status` | [GateStatus](#gatestatus) | yes |  |
| `artifactKey` | string or null | yes |  |
| `artifactVersion` | integer (int32) or null | yes |  |
| `createdAt` | string (date-time) | yes |  |
| `decidedAt` | string (date-time) or null | yes |  |
| `decidedBy` | string or null | yes |  |
| `decidedByLabel` | string or null | yes |  |
| `comment` | string or null | yes |  |
| `overdue` | boolean | yes |  |
| `payload` | [PipelineGatePayloadDto](#pipelinegatepayloaddto) or null | yes |  |

### ConsumerRunDto

<a id="consumerrundto"></a>

A run of an app. `workflow` is the pack's slug, `pipeline` the public pipeline id, `version` the pack version the run pins (`null` for an official pack, which runs at the product version), `subject` its workspace's subject. `status` is the engine's (`active`, `running`, `waiting_on_gate`, `waiting_on_input`, `completed`, `failed`, `cancelled`).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `workflow` | string | yes |  |
| `pipeline` | string | yes |  |
| `version` | string or null | yes |  |
| `subject` | string | yes |  |
| `status` | [GenericRunStatus](#genericrunstatus) | yes |  |
| `packStatus` | string | yes |  |
| `currentStage` | string | yes |  |
| `checkpoint` | integer (int32) | yes |  |
| `approvalMode` | [ApprovalMode](#approvalmode) | yes |  |
| `startedAt` | string (date-time) | yes |  |
| `completedAt` | string (date-time) or null | yes |  |

### ConsumerRunListDto

<a id="consumerrunlistdto"></a>

A page of runs, newest first; pass `nextCursor` as `?cursor=` for the next.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `items` | [ConsumerRunDto](#consumerrundto)[] | yes |  |
| `nextCursor` | string or null | yes |  |

### CreateOutcomeScoreRequest

<a id="createoutcomescorerequest"></a>

An outcome score for a run, in one of two forms. The 0.8.0 free-form body `{ target, metric, kind, value, prediction?, observedAt, source }` stores a score as given (§4.74). The 0.9.0 declared form `{ metric, value, observedAt?, note? }` (no `target`, `kind`, `prediction` or `source`) records a metric the run's definition declares (FR-373): the engine resolves the target and prediction (§4.83) and supersedes the run's earlier score for the metric. A body with any of the free-form-only fields is the free-form body, so 0.8.0 clients are unchanged.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `target` | [OutcomeTargetDto](#outcometargetdto) or null | no |  |
| `metric` | string or null | yes |  |
| `kind` | [OutcomeScoreKind](#outcomescorekind) or null | no |  |
| `value` | number (double) or null | yes | The observed value; for `probability_brier` the outcome, 0 or 1. |
| `prediction` | number (double) or null | no | Free-form only: the predicted probability in [0, 1] (`probability_brier` only). A declared metric's prediction is read from its target's output. |
| `observedAt` | string (date-time) or null | no | When the outcome was observed: required for the free-form body; the time of the request when a declared metric leaves it out. |
| `source` | string or null | no | Free-form only (required there): who or what reported the outcome (e.g. a system name). A declared metric is stored with `user:<id>`. |
| `note` | string or null | no | Declared form only, an optional note about the outcome (at most 2,000 characters), stored and returned with the score. |

### DecideGateRequest

<a id="decidegaterequest"></a>

Approve or reject a gate. `choice` is the variant (`v1`…) of a `variant_select` gate; `decidedBy` the app's own label for who decided (at most 200 characters), recorded with the actor `app:<clientId>`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `comment` | string or null | yes |  |
| `choice` | string or null | yes |  |
| `decidedBy` | string or null | yes |  |

### EscalationDecision

<a id="escalationdecision"></a>

One of: `continue`, `rollback`, `accept`, `null`.

### GateStatus

<a id="gatestatus"></a>

One of: `pending`, `approved`, `rejected`, `cancelled`, `null`.

### GenericRunStatus

<a id="genericrunstatus"></a>

The generic run status. GenericRunStatus.Completed, GenericRunStatus.Failed and GenericRunStatus.Cancelled are final.

One of: `active`, `running`, `waiting_on_gate`, `completed`, `failed`, `cancelled`, `waiting_on_input`.

### HealthCheckEntry

<a id="healthcheckentry"></a>

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `name` | string | yes |  |
| `status` | [HealthState](#healthstate) | yes |  |
| `description` | string or null | yes |  |

### HealthResponse

<a id="healthresponse"></a>

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `status` | [HealthState](#healthstate) | yes |  |
| `checks` | [HealthCheckEntry](#healthcheckentry)[] | yes |  |

### HealthState

<a id="healthstate"></a>

One of: `Healthy`, `Degraded`, `Unhealthy`.

### JsonElement

<a id="jsonelement"></a>

Type: any

### OutcomeScoreDto

<a id="outcomescoredto"></a>

A stored outcome score. `score` is the value for `number`, the Brier score for `probability_brier`. FR-374: `declared` when it records a declared metric, and `supersededAt` once a later record replaced it.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `pipelineRunId` | string (uuid) | yes |  |
| `target` | [OutcomeTargetDto](#outcometargetdto) | yes |  |
| `metric` | string | yes |  |
| `kind` | [OutcomeScoreKind](#outcomescorekind) | yes |  |
| `value` | number (double) | yes |  |
| `prediction` | number (double) or null | yes |  |
| `score` | number (double) | yes |  |
| `observedAt` | string (date-time) | yes |  |
| `source` | string | yes |  |
| `createdBy` | string (uuid) or null | yes |  |
| `createdAt` | string (date-time) | yes |  |
| `declared` | boolean | no | Whether the score records a metric the run's definition declares (FR-373). |
| `supersededAt` | string (date-time) or null | no | FR-374, §4.83: when a later record of the same declared metric replaced this score; `null` while current (always for free-form scores). |
| `note` | string or null | no | The note recorded with a declared outcome, or `null`. |
| `branch` | string or null | no | FR-396 (0.9.0): the fan-out branch a declared score is about (the agent key, or `sample-<n>`); `null` for every other target and for free-form scores. |

### OutcomeScoreKind

<a id="outcomescorekind"></a>

FR-353, §4.74: how an outcome score is computed. Wire values: `number`, `probability_brier`.

One of: `number`, `probability_brier`.

### OutcomeTargetDto

<a id="outcometargetdto"></a>

What an outcome score is about: `{ agentRunId }` or `{ artifactKey, version, variant? }`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `agentRunId` | string (uuid) or null | no | An agent run of the run. |
| `artifactKey` | string or null | no | An artifact key of the run (with int? OutcomeTargetDto.Version). |
| `version` | integer (int32) or null | no | The artifact version (with string? OutcomeTargetDto.ArtifactKey). |
| `variant` | string or null | no | The variant label (FR-349) of the artifact version; the plain version when omitted. |

### PipelineArtifactDto

<a id="pipelineartifactdto"></a>

An artifact key of a run with its versions (newest first).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `key` | string | yes |  |
| `title` | string | yes |  |
| `versions` | [PipelineArtifactVersionSummaryDto](#pipelineartifactversionsummarydto)[] | yes |  |

### PipelineArtifactUserDto

<a id="pipelineartifactuserdto"></a>

A user shown beside an artifact version: id and display name.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `name` | string | yes |  |

### PipelineArtifactVersionDto

<a id="pipelineartifactversiondto"></a>

One artifact version with its content. `intact` is false when the content no longer matches its hash (FR-20).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `key` | string | yes |  |
| `title` | string | yes |  |
| `version` | integer (int32) | yes |  |
| `parentVersion` | integer (int32) or null | yes |  |
| `status` | [ArtifactStatus](#artifactstatus) | yes |  |
| `hash` | string | yes |  |
| `intact` | boolean | yes |  |
| `content` | string | yes |  |
| `agentRunId` | string (uuid) or null | yes |  |
| `createdAt` | string (date-time) | yes |  |
| `approvedAt` | string (date-time) or null | yes |  |
| `createdBy` | [PipelineArtifactUserDto](#pipelineartifactuserdto) or null | no |  |

### PipelineArtifactVersionSummaryDto

<a id="pipelineartifactversionsummarydto"></a>

One artifact version in a run's artifact list.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `version` | integer (int32) | yes |  |
| `status` | [ArtifactStatus](#artifactstatus) | yes |  |
| `hash` | string | yes |  |
| `createdAt` | string (date-time) | yes |  |
| `variant` | string or null | no | The variant label (`v1`…, a fan-out branch, `followup:<duration>`). |
| `itemIndex` | integer (int32) or null | no | The map item index of an item's output. |

### PipelineGatePayloadDto

<a id="pipelinegatepayloaddto"></a>

FR-364: what a gate asks the decider to approve, read from the gate's stored payload. One shape for every gate type, told apart by `kind`, with the fields of that kind set and the rest `null`: * variant_select (FR-349): stage, variants (label, artifact id, key and version; never the content) and, once decided, choice. * tool_call (FR-359 tool_approval, FR-360 an external tool's external_action): tool, tier, arguments (the redacted JSON the tool runs with), the agent's reason and its agentRunId. * external_handler (FR-360 an external handler's external_action): handler, stage and payload, the exact text that is sent once approved. Internal bookkeeping (claims, send times, job and execution ids) is never shown.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `kind` | string | yes | `variant_select`, `tool_call` or `external_handler`. |
| `stage` | string or null | no |  |
| `variants` | [PipelineGateVariantDto](#pipelinegatevariantdto)[] or null | no |  |
| `choice` | string or null | no |  |
| `tool` | string or null | no |  |
| `tier` | string or null | no |  |
| `arguments` | string or null | no |  |
| `reason` | string or null | no |  |
| `agentRunId` | string (uuid) or null | no |  |
| `handler` | string or null | no |  |
| `payload` | string or null | no |  |

### PipelineGateVariantDto

<a id="pipelinegatevariantdto"></a>

One variant a `variant_select` gate offers; `artifactKey`/`artifactVersion` fetch its content from the run's artifact endpoints.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `label` | string | yes |  |
| `artifactId` | string (uuid) | yes |  |
| `artifactKey` | string or null | yes |  |
| `artifactVersion` | integer (int32) or null | yes |  |

### PipelineMapProgressDto

<a id="pipelinemapprogressdto"></a>

A map execution's items: how many there are, have completed and have failed (the rest are open). `executionId` pages them (`ListPipelineRunMapItems`).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `executionId` | string (uuid) | yes |  |
| `total` | integer (int32) | yes |  |
| `completed` | integer (int32) | yes |  |
| `failed` | integer (int32) | yes |  |

### PipelineStageDto

<a id="pipelinestagedto"></a>

A stage of a run (D-0.7.0-32: iterations count entries). `runId` identifies the run in live `stageUpdated` messages.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `runId` | string (uuid) | yes |  |
| `id` | string | yes |  |
| `title` | string | yes |  |
| `state` | [StageState](#stagestate) | yes |  |
| `iterations` | integer (int32) | yes |  |
| `enteredAt` | string (date-time) or null | yes |  |
| `exitedAt` | string (date-time) or null | yes |  |
| `durationMs` | integer (int64) or null | yes |  |
| `map` | [PipelineMapProgressDto](#pipelinemapprogressdto) or null | no |  |
| `chosenVariant` | string or null | no | The variant (`v1`…) a variants stage promoted on its newest entry; `null` before one was chosen and for other stages. |

### PipelineTimelineItemDto

<a id="pipelinetimelineitemdto"></a>

FR-300, FR-303: one timeline entry. Every entry has `id` (its source row), `at` and `kind`; the other fields belong to kinds: * transition: fromStage, toStage, transitionKind, checkpoint, reason. * stage_entered: stageId, iteration, checkpoint, exitedAt, outcome; FR-363: branch, variant, itemIndex, parentExecutionId, followUp and vetoFindings; 0.9.0: error when the stage failed. * agent_run: stageId, agentKey, agentRunStatus, model, promptVersion, tokens, cost, durationMs, latencyMs, error, FR-393: feedback; FR-363: itemIndex, turnIndex, turnRole; in the replay also input, inputTruncated, output and outputTruncated. * gate_created / gate_decided: gateId, gateType, gateStatus, decision, comment. * artifact_version: artifactId, artifactKey, artifactVersion, artifactStatus, contentHash, agentRunId; FR-363: variant and itemIndex.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string (uuid) | yes |  |
| `at` | string (date-time) | yes |  |
| `kind` | [PipelineTimelineKind](#pipelinetimelinekind) | yes |  |
| `fromStage` | string or null | no |  |
| `toStage` | string or null | no |  |
| `transitionKind` | string or null | no |  |
| `checkpoint` | integer (int32) or null | no |  |
| `reason` | string or null | no |  |
| `stageId` | string or null | no |  |
| `iteration` | integer (int32) or null | no |  |
| `exitedAt` | string (date-time) or null | no |  |
| `outcome` | string or null | no |  |
| `agentKey` | string or null | no |  |
| `agentRunStatus` | [AgentRunStatus](#agentrunstatus) or null | no |  |
| `model` | string or null | no |  |
| `promptVersion` | string or null | no |  |
| `inputTokens` | integer (int32) or null | no |  |
| `outputTokens` | integer (int32) or null | no |  |
| `cost` | number (double) or null | no |  |
| `durationMs` | integer (int64) or null | no |  |
| `latencyMs` | integer (int64) or null | no |  |
| `error` | string or null | no | On an `agent_run`, the agent run's error. SPEC §6 (0.9.0): on a `stage_entered`, the stage error when its newest `stage.run` job failed, as `CODE: detail` (e.g. `MARKET_DATA_NOT_FOUND: …`), secret-redacted and capped at 8,000 characters; `null` otherwise. |
| `feedback` | string or null | no | FR-393 (0.9.0): on an `agent_run`, the feedback the attempt was given (a backward move's `Sent back by …` / `Vetoed at …` block, a gate rejection's comment, `validate` findings), secret-redacted and at most 8,000 characters (`TimelineItems.MaxFeedbackLength`; a longer one is cut and ends in `…`); on the timeline and the replay. `null` when there was none, and on every other kind. |
| `input` | string or null | no | Replay only: the rendered prompt and messages, redacted (D-0.7.0-16); `null` for runs before 0.7.0. |
| `inputTruncated` | boolean or null | no | Replay only: the stored input was capped (1 MB, D-0.7.0-16) or this response cut it at int TimelineItems.MaxReplayTextLength characters. |
| `output` | string or null | no | Replay only: the agent's output text (at most int TimelineItems.MaxReplayTextLength characters). |
| `outputTruncated` | boolean or null | no | Replay only: the output was cut at int TimelineItems.MaxReplayTextLength characters. |
| `gateId` | string (uuid) or null | no |  |
| `gateType` | string or null | no |  |
| `gateStatus` | [GateStatus](#gatestatus) or null | no |  |
| `decision` | [EscalationDecision](#escalationdecision) or null | no |  |
| `comment` | string or null | no |  |
| `artifactId` | string (uuid) or null | no |  |
| `artifactKey` | string or null | no |  |
| `artifactVersion` | integer (int32) or null | no |  |
| `artifactStatus` | [ArtifactStatus](#artifactstatus) or null | no |  |
| `contentHash` | string or null | no |  |
| `agentRunId` | string (uuid) or null | no |  |
| `branch` | string or null | no | The parallel or fan-out branch a stage execution ran in (a parallel branch's 0-based index, a fan-out's agent key or `#n`, a variant's `vn`); `null` outside a branch. |
| `variant` | string or null | no | A stage execution's or artifact version's variant label (`v1`…, a fan-out branch label, or a follow-up's `followup:<duration>`); `null` otherwise. |
| `itemIndex` | integer (int32) or null | no | The 0-based map item index of an item's stage execution, agent run or artifact version. |
| `parentExecutionId` | string (uuid) or null | no | A map item's stage execution points at its map stage's execution. |
| `followUp` | string or null | no | The follow-up label (`followup:<duration>`) of a stage execution run after the run completed; `null` for the main flow. |
| `vetoFindings` | string[] or null | no | The veto findings (`<check>: <reason>`) of a stage execution a veto stopped; `null` otherwise. |
| `outcomeNotes` | string[] or null | no | FR-395 (0.9.0): on a stage execution, the declared outcomes its handler returned that couldn't be recorded (`OUTCOME_TARGET_MISSING: <reason>`); `null` when there are none. |
| `turnIndex` | integer (int32) or null | no | A conversation turn's 1-based index and its participant's role. |
| `turnRole` | string or null | no | The role of the participant who spoke the turn. |

### PipelineTimelineKind

<a id="pipelinetimelinekind"></a>

The kinds of a run's timeline entries.

One of: `transition`, `stage_entered`, `agent_run`, `gate_created`, `gate_decided`, `artifact_version`.

### PipelineTimelinePageDto

<a id="pipelinetimelinepagedto"></a>

A page of a run's timeline (FR-300) or replay (FR-303); `next` is the cursor of the following page, or `null`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `items` | [PipelineTimelineItemDto](#pipelinetimelineitemdto)[] | yes |  |
| `next` | string or null | yes |  |

### ProblemDetails

<a id="problemdetails"></a>

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `type` | string or null | no |  |
| `title` | string or null | no |  |
| `status` | integer (int32) or null | no |  |
| `detail` | string or null | no |  |
| `instance` | string or null | no |  |
| `errorCode` | string | no | Stable UPPER_SNAKE error code (UNAUTHENTICATED, APP_DISABLED, INSUFFICIENT_SCOPE, ACCESS_REVOKED, NOT_FOUND, RATE_LIMITED, …). |
| `traceId` | string | no | Trace id for correlating the error with server logs. |

### StageState

<a id="stagestate"></a>

A stage's state in a run's stage list.

One of: `pending`, `active`, `completed`, `skipped`.

### StartRunRequest

<a id="startrunrequest"></a>

Start a run. `pipeline` is a pipeline id from `GET /v1/workflows/{slug}`; `inputs` are the input artifacts by key (each checked against its JSON Schema); `approvalMode` one the pipeline offers; `subject` the app's own label for whose run it is (`^[A-Za-z0-9._:@-]{1,128}$`, default `default`, §4.112); `version` a published version (default: the latest).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `pipeline` | string or null | yes |  |
| `inputs` | object or null | yes |  |
| `approvalMode` | [ApprovalMode](#approvalmode) or null | yes |  |
| `subject` | string or null | yes |  |
| `version` | string or null | yes |  |

### SubmitRunInputRequest

<a id="submitruninputrequest"></a>

The value of an input the run is waiting on, checked against the artifact's JSON Schema.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `value` | [JsonElement](#jsonelement) | yes |  |

### WorkflowDto

<a id="workflowdto"></a>

One version of a workflow. `version` is the one described (the latest unless `?version=` chose another), `versions` the available ones, highest first. Each pipeline lists what a run needs; `secrets` are the ones this app may (`either`) or must (`consumer`) provide, with the hosts each is sent to and whether this app has set a value confirmed for them. No value is ever returned.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `slug` | string | yes |  |
| `title` | string | yes |  |
| `summary` | string | yes |  |
| `official` | boolean | yes |  |
| `scope` | string | yes |  |
| `version` | string | yes |  |
| `latestVersion` | string | yes |  |
| `versions` | string[] | yes |  |
| `pipelines` | [WorkflowPipelineDto](#workflowpipelinedto)[] | yes |  |
| `secrets` | [WorkflowSecretDto](#workflowsecretdto)[] | yes |  |

### WorkflowGateDto

<a id="workflowgatedto"></a>

A gate a run pauses at: the stage it is on, its type and description.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `stage` | string | yes |  |
| `stageTitle` | string | yes |  |
| `type` | string | yes |  |
| `description` | string or null | yes |  |

### WorkflowInputDto

<a id="workflowinputdto"></a>

An input artefact a run may be given: its key, title, format (`json` or `markdown`) and, for a `json` one, its JSON Schema (`null` when it has none).

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `key` | string | yes |  |
| `title` | string | yes |  |
| `format` | string | yes |  |
| `schema` | [JsonElement](#jsonelement) or null | yes |  |

### WorkflowListDto

<a id="workflowlistdto"></a>

The workflows the app has active access to.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `items` | [WorkflowSummaryDto](#workflowsummarydto)[] | yes |  |

### WorkflowOutputDto

<a id="workflowoutputdto"></a>

An artefact the pipeline produces.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `key` | string | yes |  |
| `title` | string | yes |  |
| `format` | string | yes |  |

### WorkflowPipelineDto

<a id="workflowpipelinedto"></a>

A pipeline of the version. `id` is what a run names (`<slug>.<key>` for a published user pack, D-1.0.0-60; the pipeline id for an official pack). `triggers`: `manual`, `schedule`, `webhook`. `approvalModes`: `strict`, `advisory`, `autonomous`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `id` | string | yes |  |
| `key` | string | yes |  |
| `title` | string | yes |  |
| `triggers` | string[] | yes |  |
| `approvalModes` | string[] | yes |  |
| `defaultApprovalMode` | string or null | yes |  |
| `inputs` | [WorkflowInputDto](#workflowinputdto)[] | yes |  |
| `gates` | [WorkflowGateDto](#workflowgatedto)[] | yes |  |
| `outputs` | [WorkflowOutputDto](#workflowoutputdto)[] | yes |  |

### WorkflowSecretDto

<a id="workflowsecretdto"></a>

A secret this app may or must provide. `providedBy`: `either` or `consumer`. `state`: `not_set`, `set` or `needs_confirming` (a value is stored but this version sends it to a host the owner hasn't confirmed); `set` is `state == "set"`.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `name` | string | yes |  |
| `description` | string or null | yes |  |
| `providedBy` | string | yes |  |
| `hosts` | string[] | yes |  |
| `set` | boolean | yes |  |
| `state` | string | yes |  |

### WorkflowSummaryDto

<a id="workflowsummarydto"></a>

A workflow the app may use: its slug, title, listing summary, whether it is an official pack, its scope (`pack:<slug>`, to request in the token) and its latest published version.

| Property | Type | Required | Description |
| --- | --- | --- | --- |
| `slug` | string | yes |  |
| `title` | string | yes |  |
| `summary` | string | yes |  |
| `official` | boolean | yes |  |
| `scope` | string | yes |  |
| `latestVersion` | string or null | yes |  |

{% endraw %}
