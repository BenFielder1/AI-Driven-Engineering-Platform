---
title: OAuth and registration
parent: Reference
nav_order: 10
---

# OAuth and registration

The auth host (`Tevrin.Auth`, OpenIddict) issues access tokens to developer apps. It also signs people in to the Tevrin web app (1.0.0). It is a separate public service from the web app and the consumer API. Developer apps use the client credentials grant only. **Only the web app's client, `tevrin-web`, uses the authorization code flow.** A developer app that tries it gets `unauthorized_client`. Its answers follow the OAuth wire formats (RFC 6749, RFC 7591), not the API's problem details. The OAuth error values on this page are protocol values, not `errorCode`s.

For a walk-through with code, see [Integrate a workflow](../guides/integrate-a-workflow.md). The routes you call with the token are in the [Consumer API](consumer-api.md) reference.

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/.well-known/openid-configuration` | Discovery: `issuer`, `token_endpoint`, `jwks_uri`, `registration_endpoint`, `authorization_endpoint`, `end_session_endpoint` |
| GET | `/.well-known/jwks` | The public signing keys. The consumer API reads them to validate tokens |
| POST | `/connect/token` | Exchange client credentials for an access token |
| POST | `/connect/register` | Register an app (RFC 7591) with an initial access token |
| GET, POST | `/connect/authorize` | Start the authorization code flow. `tevrin-web` only |
| GET, POST | `/connect/endsession` | End the person's sign-in session and return to the web app. `tevrin-web` only |
| GET, POST | `/account/signin`, `/account/register` | The sign-in and create-an-account pages (HTML) |
| GET | `/account/external`, `/account/signedout`, `/account/error` | Git-host hand-off, signed-out and error pages (HTML) |
| GET | `/health/live`, `/health/ready` | Health checks |

Addresses:

| Environment | Auth host | Issuer |
| --- | --- | --- |
| Production | `https://auth.tevrin.dev` | `https://auth.tevrin.dev/` |
| Preview | `https://auth.tevrin.benfielder.com` | `https://auth.tevrin.benfielder.com/` |
| Docker Desktop Kubernetes | `http://localhost:8081` | set by `Auth__Issuer` |
| Dev loop | `http://localhost:5081` | set by `Auth__Issuer` |

The issuer string, trailing slash included, is the `iss` claim of every token. The addresses in the discovery document are built from the configured issuer, not from the request. The Apps page shows the exact URLs for your instance.

Only the endpoints above exist. Device, refresh tokens, introspection, revocation and user info are off, and so are the implicit and hybrid flows. The `/account` pages are pages, not an API: see [Auth host](../operations/auth-host.md).

## The client credentials grant

```http
POST /connect/token
Authorization: Basic base64(client_id:client_secret)
Content-Type: application/x-www-form-urlencoded

grant_type=client_credentials&scope=pack:acme-triage
```

| Field | Rules |
| --- | --- |
| `grant_type` | `client_credentials`. Any other value is `unsupported_grant_type`. (`authorization_code` exists for `tevrin-web` only) |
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
| 400 | `unsupported_grant_type` | Any grant other than `client_credentials`, for a developer app |
| 400 | `invalid_request` | A malformed request |
| 429 | `rate_limited` | Too many requests. The body is `{"error":"rate_limited"}` and `Retry-After` gives the wait in seconds |

Error bodies are `{ "error": "…", "error_description": "…" }`. Failed client authentication writes an audit event. No log line contains the secret.

## Web sign-in: the authorization code flow

The web app's `api` is a confidential OpenID Connect client named `tevrin-web`. People sign in on the auth host, and `api` then sets its own session cookie. The sequence is in [Architecture](architecture.md#web-sign-in).

| Rule | Value |
| --- | --- |
| Grant and response | `authorization_code` with `response_type=code` and `response_mode=query` |
| PKCE | Always required, `S256` only. No challenge or `plain` gives `invalid_request` |
| Scopes | `openid`, `email` and `profile` |
| Redirect URI | Matched exactly against `Auth__WebClient__RedirectUris`. An unknown one shows the Error page and never redirects |
| Code | Single use, 5 minutes, bound to the client, the redirect URI and the PKCE verifier. A second use gives `invalid_grant` |
| Client authentication | The `tevrin-web` secret (`Auth__WebClient__ClientSecret`) |
| Consent | None: it is a first-party client |
| Refresh tokens, user info, implicit, hybrid | Not available |

`/connect/authorize` takes `client_id`, `redirect_uri`, `state`, `nonce`, `code_challenge`, `code_challenge_method=S256`, `response_type=code` and `scope`. `prompt=login` forces the Sign in page, and `prompt=create` opens the Create an account page when the person has no session.

`/connect/endsession` takes `client_id` and `post_logout_redirect_uri`. When both are registered, it clears the auth host's session cookie and redirects to the web app's home page with no confirmation page. Otherwise it shows the Signed out page.

| Request | Result |
| --- | --- |
| A registered redirect URI, an `S256` challenge and a session | 302 to the redirect URI with `code` and `state` |
| No session, or `prompt=login` | The Sign in page, then as above |
| An unregistered `redirect_uri` | The Error page |
| No `code_challenge`, or `plain` | 302 to the redirect URI with `error=invalid_request` |
| A developer app's `client_id` | `unauthorized_client` |

### Identity token claims

The code exchange returns an identity token. It is signed with the auth host's signing certificates and lasts 5 minutes. `api` checks its issuer, audience, signature, nonce and lifetime.

| Claim | Value |
| --- | --- |
| `iss`, `aud` | The issuer, and `tevrin-web` |
| `sub` | The Tevrin user id |
| `email`, `email_verified`, `name` | From the account |
| `nonce` | The request's nonce |
| `auth_time` | When the person signed in |
| `amr` | `pwd` for a password, `ext` for a Git host |
| `idp` | `local`, `github`, `gitlab:<instanceId>` or `bitbucket` |

Any access token in the code response has no resource. `api` never accepts it, and the consumer API refuses it by audience.

## Token claims

These claims are for developer apps' access tokens.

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
| Account pages | 5 sign-ins and 5 account creations per minute per IP |
| Token requests | 30 per minute per IP, and 30 per minute per client and IP. Counted after the client authenticates, so a caller who only knows a client id can't spend its budget |
| Registrations | 10 per hour per IP, and 10 per hour per initial access token |
| Registration body | At most 64 KB |
| Stored tokens | Tokens older than 14 days are deleted by a daily service |
| Consumer API rate limit | 120 requests per minute per app. See the [Consumer API](consumer-api.md) reference |

The limits are options with these defaults. See [Configuration](configuration.md) and [Auth certificates](../operations/auth-certificates.md) for the signing keys.
