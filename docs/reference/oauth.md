---
title: OAuth and registration
parent: Reference
nav_order: 10
---

# OAuth and registration

The auth host (`Tevrin.Auth`, OpenIddict) issues access tokens to developer apps. It is a separate public service from the web app and the consumer API. It serves only the client credentials grant. Its answers follow the OAuth wire formats (RFC 6749, RFC 7591), not the API's problem details. The OAuth error values on this page are protocol values, not `errorCode`s.

For a walk-through with code, see [Integrate a workflow](../guides/integrate-a-workflow.md). The routes you call with the token are in the [Consumer API](consumer-api.md) reference.

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/.well-known/openid-configuration` | Discovery: `issuer`, `token_endpoint`, `jwks_uri`, `registration_endpoint` |
| GET | `/.well-known/jwks` | The public signing keys. The consumer API reads them to validate tokens |
| POST | `/connect/token` | Exchange client credentials for an access token |
| POST | `/connect/register` | Register an app (RFC 7591) with an initial access token |
| GET | `/health/live`, `/health/ready` | Health checks |

Addresses:

| Environment | Auth host | Issuer |
| --- | --- | --- |
| Production | `https://auth.tevrin.dev` | `https://auth.tevrin.dev/` |
| Preview | `https://auth.tevrin.benfielder.com` | `https://auth.tevrin.benfielder.com/` |
| Docker Desktop Kubernetes | `http://localhost:8081` | set by `Auth__Issuer` |
| Dev loop | `http://localhost:5081` | set by `Auth__Issuer` |

The issuer string, trailing slash included, is the `iss` claim of every token. The addresses in the discovery document are built from the configured issuer, not from the request. The Apps page shows the exact URLs for your instance.

Only the endpoints above exist. Authorization code, device, refresh, introspection, revocation, user info and end-session are off.

## The client credentials grant

```http
POST /connect/token
Authorization: Basic base64(client_id:client_secret)
Content-Type: application/x-www-form-urlencoded

grant_type=client_credentials&scope=pack:acme-triage
```

| Field | Rules |
| --- | --- |
| `grant_type` | `client_credentials`. Any other value is `unsupported_grant_type` |
| `scope` | Optional. Space-separated pack scopes, `pack:<slug>` each (see Scopes). No scope is allowed and gives a token with no pack scope |
| Client authentication | `client_secret_basic` (the `Authorization: Basic` header, the default) or `client_secret_post` (`client_id` and `client_secret` form fields) |

A success is 200 with `Cache-Control: no-store`:

```json
{ "access_token": "eyJ…", "token_type": "Bearer", "expires_in": 1800, "scope": "pack:acme-triage" }
```

`scope` is present when scopes were requested and lists what was granted.

### Token errors

| Status | `error` | Cause |
| --- | --- | --- |
| 401 | `invalid_client` | Unknown client, wrong secret, or the app is disabled |
| 400 | `invalid_scope` | A requested scope is unknown, isn't a pack scope (`openid` is one), or the app has no active access to it. One bad scope fails the whole request. The description is the same for an unknown pack and a private pack you can't see |
| 400 | `unsupported_grant_type` | Any grant other than `client_credentials` |
| 400 | `invalid_request` | A malformed request |
| 429 | `rate_limited` | Too many requests. The body is `{"error":"rate_limited"}` and `Retry-After` gives the wait in seconds |

Error bodies are `{ "error": "…", "error_description": "…" }`. Failed client authentication writes an audit event. No log line contains the secret.

## Token claims

Access tokens are signed JWTs (`typ` `at+jwt`, RSA), not encrypted. The consumer API validates them locally against the JWKS.

| Claim | Value |
| --- | --- |
| `iss` | The issuer (`Auth__Issuer`) |
| `aud` | The consumer API audience (`Auth__ConsumerAudience`, for example `https://api.tevrin.dev/`) |
| `sub` | The client id |
| `client_id` | The client id |
| `scope` | The granted pack scopes, space-separated. Absent when none |
| `jti`, `iat`, `exp` | Token id, issue time and expiry (30 minutes later) |

A token is only half of an authorisation. The consumer API also checks the app's grant in the database on every request, so removing access takes effect before the token expires.

## Scopes

| Scope | Meaning |
| --- | --- |
| `pack:<slug>` | The workflow with that slug, every version and pipeline. Official packs: `pack:coach`, `pack:careers`, `pack:studio`, `pack:forecasting`, `pack:markets` |

An app may request a scope only while it holds an active grant for that pack. The state machine is: request gives `active`; the app's owner can remove it; the publisher can block it; a withdrawn pack, a listing turned private, or an invite removed from the owner ends it (`revoked`). See [Integrate a workflow](../guides/integrate-a-workflow.md#get-access).

## Registration profile (RFC 7591)

`POST /connect/register` creates a developer app owned by the user who made the initial access token. There is no open registration.

```http
POST /connect/register
Authorization: Bearer tevrin_iat_…
Content-Type: application/json

{ "client_name": "Acme triage bot", "grant_types": ["client_credentials"], "token_endpoint_auth_method": "client_secret_basic", "client_uri": "https://acme.test" }
```

| Member | Rule |
| --- | --- |
| `client_name` | Required, at most 100 characters. It becomes the app's name and must be unique among the owner's apps |
| `grant_types` | Required, exactly `["client_credentials"]` |
| `token_endpoint_auth_method` | Optional: `client_secret_basic` (default) or `client_secret_post` |
| `client_uri` | Optional: an absolute `http` or `https` URL |
| anything else | Refused, so nothing is dropped silently (for example `redirect_uris`, `response_types`, `scope`) |

A success is 201 with RFC 7591 client information:

```json
{
  "client_id": "app_…",
  "client_secret": "tevrin_cs_…",
  "client_id_issued_at": 1796774400,
  "client_secret_expires_at": 0,
  "client_name": "Acme triage bot",
  "grant_types": ["client_credentials"],
  "token_endpoint_auth_method": "client_secret_basic",
  "client_uri": "https://acme.test"
}
```

The secret is in this response only. Store it now. `client_secret_expires_at: 0` means it doesn't expire. Rotating it in Tevrin replaces it at once, with no overlap.

| Status | `error` | Cause |
| --- | --- | --- |
| 401 | `invalid_token` | The initial access token is missing, unknown, expired or already used. The response has `WWW-Authenticate: Bearer error="invalid_token"` |
| 400 | `invalid_client_metadata` | The body breaks the profile, is over 64 KB, the owner already has 20 apps, or the name is taken. The token stays unused |
| 429 | `rate_limited` | See Limits |

### Initial access tokens

Make one on the **Apps** page (`/apps/new`) or with `POST /api/apps/initial-access-tokens` in a browser session. It starts with `tevrin_iat_`, is shown once, and is spent by one successful registration.

## Limits and lifetimes

| Item | Value |
| --- | --- |
| Access token lifetime | 30 minutes (`expires_in: 1800`) |
| Initial access token lifetime | 1 hour. At most 5 unused, unexpired tokens per user |
| Apps per user | 20 |
| Client secret | Doesn't expire. Rotate it on the app's page |
| Token requests | 30 per minute per IP, and 30 per minute per client and IP. Counted after the client authenticates, so a caller who only knows a client id can't spend its budget |
| Registrations | 10 per hour per IP, and 10 per hour per initial access token |
| Registration body | At most 64 KB |
| Stored tokens | Tokens older than 14 days are deleted by a daily service |
| Consumer API rate limit | 120 requests per minute per app. See the [Consumer API](consumer-api.md) reference |

The limits are options with these defaults. See [Configuration](configuration.md) and [Auth certificates](../operations/auth-certificates.md) for the signing keys.
