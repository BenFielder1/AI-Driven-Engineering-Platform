---
title: Error codes
parent: Reference
nav_order: 5
---

# Error codes

API errors are RFC 9457 problem details with an `errorCode` extension. The backend defines the codes in [`ErrorCodes.cs`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/backend/src/Tevrin.Domain/Common/ErrorCodes.cs), with the engine's own in `EngineErrorCodes.cs` under `Tevrin.Engine.Domain`. The frontend maps them to user copy in one place, `frontend/src/lib/errors.ts`. Each spec lists the codes it introduced with their status and copy.

## Common codes

| Code | Status | Meaning |
| --- | --- | --- |
| `VALIDATION` | 400 | A field is invalid. Field errors are in the response |
| `UNAUTHENTICATED` | 401 | No valid session or token |
| `FORBIDDEN` | 403 | You lack permission |
| `NOT_FOUND` | 404 | Missing, or hidden from you |
| `CONFLICT` | 409 | Someone changed the resource first. Reload and retry |
| `ANTIFORGERY` | 403 | A browser mutation without a valid antiforgery token |
| `RATE_LIMITED` | 429 | Too many register or login attempts. Wait for `Retry-After` |
| `UPSTREAM_ERROR` | 502 | An external service failed or was unreachable |
| `DEFINITION_UNAVAILABLE` | 409 | The run's pinned pipeline definition names guards, handlers or tools this build doesn't register |

## Codes added in 0.8.0

HTTP errors of the engine's run control, triggers and gates. [Triggers and webhooks](../guides/triggers-and-webhooks.md) shows where each appears.

| Code | Status | Meaning |
| --- | --- | --- |
| `RUN_CONTROLLED_BY_HOST` | 409 | This pipeline's runs are started and moved from its own pages, not the generic API |
| `RUN_ALREADY_ACTIVE` | 409 | The project already has an active run of this pipeline |
| `RUN_NOT_ACTIVE` | 409 | The run has finished |
| `INVALID_TARGET_VERSION` | 400 | The rollback checkpoint isn't valid. Not new, but now also used by engine runs |
| `INPUT_INVALID` | 400 | An input doesn't match its schema. The details list the failing paths |
| `SOURCE_ARTIFACT_MISSING` | 409 | A project-wide artifact the run needs has no locked version |
| `SCHEDULE_INVALID` | 400 | The cron expression or timezone is invalid |
| `TRIGGER_NOT_SUPPORTED` | 409 | The pipeline doesn't declare that trigger |
| `WEBHOOK_SIGNATURE_INVALID` | 401 | The signature is bad, missing or stale, or the webhook is unknown. API only |
| `WEBHOOK_REPLAY` | 409 | The delivery id was already received in the last 24 hours. API only |
| `VARIANT_CHOICE_INVALID` | 400 | A variant choice is outside `v1` to `vn` |

These codes aren't HTTP errors. They appear on stage executions and in the run timeline:

| Code | Meaning |
| --- | --- |
| `VALIDATOR_INVALID_OUTPUT` | A validator agent didn't return valid JSON in the expected shape |
| `FANOUT_ISOLATION_BROKEN` | A fan-out or map branch's input contained a sibling's output |
| `MAP_TOO_MANY_ITEMS` | A map stage's array is longer than `max_items` |
| `TOOL_STATE_TOO_LARGE` | A paused tool loop's saved state is over 1 MB |
| `EXTERNAL_ACTION_REJECTED` | An external action's gate was rejected, or timed out |

Definition problems use `DEF_*` codes (such as `DEF_TOOL_TIER`). Those are start-up errors, not API errors: see [Pipelines and packs](../guides/pipelines-and-packs.md#validator-codes).

## Codes added in 0.9.0

| Code | Status | Meaning |
| --- | --- | --- |
| `OUTCOME_TARGET_MISSING` | 409 | The run has no prediction to score for this outcome |
| `UNAUTHENTICATED` | 401 | Also returned for API tokens and sign-ins from before 0.8.0, which no longer work ([Upgrading to 0.9.0](../operations/upgrading-to-0.9.0.md)) |

These codes aren't HTTP errors. They are the `errorCode` of a failed stage execution or job, shown in the timeline:

| Code | Meaning |
| --- | --- |
| `MARKET_DATA_UNAVAILABLE` | A market data adapter isn't configured, timed out or failed after retries. See [Market data](../operations/market-data.md) |
| `MARKET_DATA_NOT_FOUND` | The market or symbol doesn't exist at the source |

New validator codes are `DEF_OUTCOME_TARGET`, `DEF_OUTCOME_KIND`, `DEF_OUTCOME_METRIC` and `DEF_FOLLOWUP_REPEAT`. Guard and veto findings aren't error codes.

## Codes added in 1.0.0

HTTP errors of engine projects, user packs, the marketplace, apps and the consumer API. The [Integrate a workflow](../guides/integrate-a-workflow.md) guide shows where the consumer API ones appear.

| Code | Status | Meaning |
| --- | --- | --- |
| `PROJECT_KIND_MISMATCH` | 409 | The pipeline or endpoint doesn't apply to this kind of project |
| `LIMIT_EXCEEDED` | 409 | A count or size limit was reached. `detail` names it |
| `IMPORT_INVALID` | 400 | An uploaded pack failed one or more checks. `problems[]` lists them |
| `PACK_INVALID` | 409 | The pack has validation errors, so it can't run or be published |
| `PACK_SLUG_TAKEN` | 409 | The slug is in use or reserved |
| `PACK_NOT_LISTED` | 409 | The listing is unlisted, so it gives no new access |
| `PACK_VERSION_UNAVAILABLE` | 409 | The pack or version is withdrawn or doesn't exist |
| `ACCESS_BLOCKED` | 403 | The publisher blocked this app |
| `ACCESS_REVOKED` | 403 | The app's access to the workflow has ended |
| `SECRET_REQUIRED` | 409 | The workflow needs a secret the app hasn't provided, or hasn't confirmed for the hosts it is sent to. `secrets[]` names them |
| `INSUFFICIENT_SCOPE` | 403 | The token lacks the workflow's scope |
| `APP_DISABLED` | 403 | The app is disabled or deleted |
| `IDEMPOTENCY_CONFLICT` | 409 | The idempotency key was used with a different request |
| `QUOTA_EXCEEDED` | 429 | A run or workspace quota was reached. `detail` names it |
| `TOOL_CALL_BLOCKED` | 400 or stage error | A tool call targeted an address that isn't allowed |

`TOOL_RESPONSE_TOO_LARGE` is a tool result (the response was over 256 KB), not an HTTP error. `SIGN_IN_FAILED` is the `error` query value on `/login` after a failed OIDC callback or Git host link, not an HTTP error. The password sign-in and registration endpoints on `api` were removed: sign-in goes through `auth`. OAuth errors such as `invalid_scope` are protocol values, listed in [OAuth](oauth.md), and aren't `errorCode`s.

### Rules, formulas and data sources

These codes aren't HTTP errors. They are the `errorCode` of a failed stage execution, shown in the timeline:

| Code | Status | Meaning |
| --- | --- | --- |
| `FETCH_NOT_FOUND` | stage error | A data source's request answered with a status listed as not found |
| `FETCH_UNAVAILABLE` | stage error | A data source timed out, failed after retries, was too large or wasn't JSON |

An official pack can map these two to its own codes, such as `MARKET_DATA_NOT_FOUND`. See the [Rules and formulas guide](../guides/rules-and-formulas.md).

New definition diagnostics are `FORMULA_SYNTAX`, `FORMULA_UNKNOWN_NAME`, `DEF_RULE_INPUT` and `RULE_EXAMPLE_FAILED`. They are reported with a path when a rule or definition is saved or validated, not as HTTP errors. The run-time formula errors `FORMULA_EVAL` and `FORMULA_LIMIT` appear in findings, and as stage errors in a computation or data source. `SOURCE_ARTIFACT_MISSING` also fails a stage whose required rule input has no artifact.

## Families

| Family | Examples |
| --- | --- |
| Accounts and members | `EMAIL_TAKEN`, `INVALID_CREDENTIALS`, `LAST_OWNER` |
| Lifecycle, gates, artifacts | `PHASE_PRECONDITION_FAILED`, `GATE_PENDING`, `ARTIFACT_LOCKED`, `RESTORE_NOT_ALLOWED`, `BUDGET_EXCEEDED` |
| Review, release, rollback | `REVIEW_IN_PROGRESS`, `MERGE_CONFLICT`, `ROLLBACK_BLOCKED`, `TAG_EXISTS`, `VERSION_NOT_GREATER` |
| Credentials and Git hosts | `CREDENTIAL_INVALID`, `GITHUB_NOT_CONNECTED`, `GITHUB_APP_NOT_INSTALLED`, `GITHUB_RATE_LIMITED` |
| Deployments | `PLATFORM_GIT_NOT_CONNECTED`, `PLATFORM_PLAN_LIMIT`, `DEPLOYMENT_NOT_CONFIGURED`, `PLATFORM_ERROR` |
| Issue trackers | `TRACKER_NOT_CONNECTED`, `TRACKER_QUERY_INVALID`, `SOURCE_ITEMS_TOO_LARGE` |
| Stacks and analysis | `STACK_INCOMPATIBLE`, `STACK_LOCKED`, `STACK_INFER_NO_CODE`, `STACK_PROFILE_INCOMPLETE`, `DEPLOYMENT_GROUP_INVALID` |
| Agent runs (recorded on the run) | `MISSING_INPUT`, `INVALID_PLAN`, `MISSING_SECTIONS`, `MISSING_REQUIREMENT_IDS` |
| Pipeline runs and triggers (0.8.0) | `RUN_CONTROLLED_BY_HOST`, `RUN_ALREADY_ACTIVE`, `INPUT_INVALID`, `SCHEDULE_INVALID`, `WEBHOOK_SIGNATURE_INVALID` |
| Outcomes and market data (0.9.0) | `OUTCOME_TARGET_MISSING`, `MARKET_DATA_UNAVAILABLE`, `MARKET_DATA_NOT_FOUND` |
| Engine run failures (0.8.0, recorded on the run) | `VALIDATOR_INVALID_OUTPUT`, `FANOUT_ISOLATION_BROKEN`, `MAP_TOO_MANY_ITEMS`, `TOOL_STATE_TOO_LARGE`, `EXTERNAL_ACTION_REJECTED` |

The retired command-line tool mapped some of these to exit codes: see [Retired CLI](retired-cli.md).

## Where each code is specified

| Version | Error table |
| --- | --- |
| 0.1.0 to 0.5.0 | Section 6, API, in [0.1.0](../0.1.0/SPEC.md), [0.2.0](../0.2.0/SPEC.md), [0.3.0](../0.3.0/SPEC.md), [0.4.0](../0.4.0/SPEC.md) and [0.5.0](../0.5.0/SPEC.md) |
| 0.6.0 | No new codes. Copy that names the product now says Tevrin |
| 0.6.1 | No new codes. An out-of-range `maxBuildFixAttempts` is `VALIDATION`. `BUILD_ERRORS_SUPPRESSED` is a Guardian violation on a build-fix step, not an API error ([0.6.1](../0.6.1/SPEC.md)) |
| 0.7.0 | New code `DEFINITION_UNAVAILABLE` (409). Every other error keeps its code and status ([0.7.0](../0.7.0/SPEC.md)) |
| 0.8.0 | Section 6, Error codes, in [0.8.0](../0.8.0/SPEC.md): run control, schedule and webhook codes, and the engine run failure codes. Definition validator codes are in section 4.49 |
| 0.9.0 | Section 6, Error codes, in [0.9.0](../0.9.0/SPEC.md): `OUTCOME_TARGET_MISSING`, the two market data stage errors, and the outcome and follow-up validator codes |
| 1.0.0 | Section 6, Error codes, in [1.0.0](../1.0.0/SPEC.md): the pack, marketplace, app and consumer API codes, the data source stage errors, and the canvas, user pack and formula diagnostics |
