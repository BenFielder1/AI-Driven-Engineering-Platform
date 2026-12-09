#!/usr/bin/env bash
# FR-501: smoke test for the consumer API (Tevrin.ConsumerApi), by HTTP only: no kubectl and no Railway CLI, so it never
# touches a cluster or a platform. Used by smoke.sh (Docker Desktop), CI's image job and deploy-environment.yml (Railway).
# Usage: deploy/scripts/smoke-consumer.sh <consumer-url>
#   consumer-url   origin the host answers on, e.g. http://localhost:8082 or https://api.tevrin.benfielder.com
#
# Basic checks (always; each retried until SMOKE_TIMEOUT seconds after the start, default 120):
#   1. GET /health/live                 -> 200
#   2. GET /health/ready                -> 200 (database reachable, migrations applied, official packs loaded)
#   3. GET /v1/workflows, no token      -> 401, WWW-Authenticate: Bearer, errorCode UNAUTHENTICATED (FR-489, §4.111)
#
# Quick-start mode (opt-in: runs only when SMOKE_CONSUMER_CLIENT_ID is set). SPEC §3.7's quick start against a seeded
# pack, with an app that is already registered (Apps page, or POST /connect/register) and, unless the access step
# below runs, already has access to the pack. Needs jq. Each step runs once (no retries):
#   a. (optional) request access: POST <web>/api/apps/<appId>/access {packSlug} with a personal access token -> 200/201
#   b. token: POST <auth>/connect/token, client_credentials, scope pack:<slug>     -> 200 with an access_token
#   c. GET /v1/workflows                -> 200, lists <slug>
#   d. GET /v1/workflows/<slug>         -> 200 (the pipeline defaults to the first one it describes)
#   e. POST /v1/workflows/<slug>/runs   -> 201 with a Location header (FR-492). This starts a real run: on Railway it uses
#                                          the app owner's LLM keys (D-1.0.0-3), so seed a pack that is cheap to run.
#   f. GET <Location>                   -> 200
#   Env (secrets are never printed and never passed on a command line: curl reads them from a 0600 file):
#     SMOKE_CONSUMER_CLIENT_ID          the app's client id (turns the mode on)
#     SMOKE_CONSUMER_CLIENT_SECRET      the app's client secret (secret)
#     SMOKE_CONSUMER_SLUG               the seeded pack's slug
#     SMOKE_CONSUMER_AUTH_URL           the auth host's origin (http://localhost:8081, https://auth.tevrin.benfielder.com)
#     SMOKE_CONSUMER_PIPELINE           optional: the pipeline id (default: the first in GET /v1/workflows/<slug>)
#     SMOKE_CONSUMER_INPUTS             optional: a JSON object sent as `inputs`
#     SMOKE_CONSUMER_SUBJECT            optional: the run's `subject` (default smoke, so smoke runs share one workspace)
#     SMOKE_CONSUMER_APP_ID, SMOKE_API_TOKEN, SMOKE_WEB_URL
#                                       optional, all three: step a, with the app owner's PAT (secret) on the web origin
# Needs: bash, curl, grep; jq for the quick-start mode.
set -euo pipefail

usage() { echo "Usage: $0 <consumer-url>   (env: SMOKE_TIMEOUT; quick start: SMOKE_CONSUMER_*, see the header)" >&2; exit 2; }
[[ $# -eq 1 ]] || usage
CONSUMER_URL="${1%/}"
[[ "$CONSUMER_URL" =~ ^https?://[^/]+$ ]] || { echo "consumer-url must be an origin like https://host (no path)" >&2; usage; }
TIMEOUT="${SMOKE_TIMEOUT:-120}"
DEADLINE=$(( $(date +%s) + TIMEOUT ))

WORK="$(mktemp -d "${TMPDIR:-/tmp}/tevrin-smoke-consumer.XXXXXX")"
cleanup() { [[ -n "${WORK:-}" && -d "$WORK" && "$WORK" == *tevrin-smoke-consumer.* ]] && rm -rf -- "$WORK"; }
trap cleanup EXIT
chmod 700 "$WORK"

# check NAME PATH STATUS [HEADER_REGEX] [BODY_REGEX]: GET CONSUMER_URL+PATH (no credentials) until the status matches
# (and the header and body regexes, case-insensitive for the header) or the deadline.
check() {
  local name="$1" path="$2" want="$3" header_re="${4:-}" body_re="${5:-}" status code reason
  while :; do
    code=0; reason=""
    status="$(curl -sS --max-time 10 -o "$WORK/body" -D "$WORK/headers" -w '%{http_code}' "$CONSUMER_URL$path" 2>"$WORK/err")" || code=$?
    if [[ $code -ne 0 ]]; then
      reason="curl exit $code: $(head -c 200 "$WORK/err")"
    elif [[ "$status" != "$want" ]]; then
      reason="status $status, want $want"
    elif [[ -n "$header_re" ]] && ! tr -d '\r' <"$WORK/headers" | grep -qiE "$header_re"; then
      reason="missing header /$header_re/"
    elif [[ -n "$body_re" ]] && ! grep -qE "$body_re" "$WORK/body"; then
      reason="body does not match /$body_re/"
    fi
    if [[ -z "$reason" ]]; then
      printf 'PASS  %-28s %s%s -> %s\n' "$name" "$CONSUMER_URL" "$path" "$status"
      return 0
    fi
    if [[ $(date +%s) -ge $DEADLINE ]]; then
      printf 'FAIL  %-28s %s%s -> %s\n' "$name" "$CONSUMER_URL" "$path" "$reason" >&2
      [[ -s "$WORK/body" ]] && { head -c 1500 "$WORK/body" >&2; echo >&2; }
      return 1
    fi
    sleep 3
  done
}

fail=0
check "Consumer liveness" "/health/live" 200 || fail=1
check "Consumer readiness" "/health/ready" 200 || fail=1
check "No token -> 401 (FR-489)" "/v1/workflows" 401 '^www-authenticate:[[:space:]]*Bearer' '"UNAUTHENTICATED"' || fail=1

if [[ $fail -ne 0 ]]; then
  echo "Consumer API smoke test FAILED: $CONSUMER_URL" >&2
  exit 1
fi

if [[ -z "${SMOKE_CONSUMER_CLIENT_ID:-}" ]]; then
  printf 'SKIP  %-28s %s\n' "Quick start (§3.7)" "SMOKE_CONSUMER_CLIENT_ID is not set (opt-in)"
  echo "Consumer API smoke test passed: $CONSUMER_URL"
  exit 0
fi

# ---------------------------------------------------------------------------------------------------------------------
# Quick-start mode.
command -v jq >/dev/null 2>&1 || { echo "FAIL  quick start needs jq" >&2; exit 1; }
for var in SMOKE_CONSUMER_CLIENT_SECRET SMOKE_CONSUMER_SLUG SMOKE_CONSUMER_AUTH_URL; do
  [[ -n "${!var:-}" ]] || { echo "FAIL  quick start: $var is not set (SMOKE_CONSUMER_CLIENT_ID is)" >&2; exit 1; }
done
AUTH_URL="${SMOKE_CONSUMER_AUTH_URL%/}"
SLUG="$SMOKE_CONSUMER_SLUG"
SUBJECT="${SMOKE_CONSUMER_SUBJECT:-smoke}"
[[ "$SLUG" =~ ^[A-Za-z0-9._-]+$ ]] || { echo "FAIL  quick start: SMOKE_CONSUMER_SLUG is not a slug" >&2; exit 1; }
if [[ -n "${SMOKE_CONSUMER_INPUTS:-}" ]] && ! jq -e 'type == "object"' >/dev/null 2>&1 <<<"$SMOKE_CONSUMER_INPUTS"; then
  echo "FAIL  quick start: SMOKE_CONSUMER_INPUTS is not a JSON object" >&2; exit 1
fi

# curl_conf FILE LINE...: a curl config file only this user can read (secrets stay out of argv and the process list).
curl_conf() {
  local file="$1"; shift
  (umask 077; printf '%s\n' "$@" > "$file")
}
# conf_quote VALUE: VALUE as a double-quoted curl config string.
conf_quote() { local v="${1//\\/\\\\}"; printf '"%s"' "${v//\"/\\\"}"; }

# step NAME WANT_REGEX CURL_ARGS...: one request; prints PASS or FAIL (with the body) and returns non-zero on FAIL.
step() {
  local name="$1" want="$2" status code=0
  shift 2
  status="$(curl -sS --max-time 30 -o "$WORK/body" -D "$WORK/headers" -w '%{http_code}' "$@" 2>"$WORK/err")" || code=$?
  if [[ $code -ne 0 ]]; then
    printf 'FAIL  %-28s curl exit %s: %s\n' "$name" "$code" "$(head -c 200 "$WORK/err")" >&2; return 1
  fi
  if ! [[ "$status" =~ ^($want)$ ]]; then
    printf 'FAIL  %-28s status %s, want %s\n' "$name" "$status" "$want" >&2
    [[ -s "$WORK/body" ]] && { head -c 1500 "$WORK/body" >&2; echo >&2; }
    return 1
  fi
  printf 'PASS  %-28s %s\n' "$name" "$status"
}

# a. Request access (FR-486): idempotent, 201 for a new grant and 200 when it is already active.
if [[ -n "${SMOKE_CONSUMER_APP_ID:-}" || -n "${SMOKE_API_TOKEN:-}" ]]; then
  [[ -n "${SMOKE_CONSUMER_APP_ID:-}" && -n "${SMOKE_API_TOKEN:-}" && -n "${SMOKE_WEB_URL:-}" ]] \
    || { echo "FAIL  quick start: the access step needs SMOKE_CONSUMER_APP_ID, SMOKE_API_TOKEN and SMOKE_WEB_URL together" >&2; exit 1; }
  curl_conf "$WORK/pat.conf" "header = $(conf_quote "Authorization: Bearer $SMOKE_API_TOKEN")"
  step "Request access (FR-486)" '200|201' -K "$WORK/pat.conf" -X POST -H 'Content-Type: application/json' \
    --data "$(jq -cn --arg s "$SLUG" '{packSlug: $s}')" "${SMOKE_WEB_URL%/}/api/apps/$SMOKE_CONSUMER_APP_ID/access" || exit 1
else
  printf 'SKIP  %-28s %s\n' "Request access (FR-486)" "SMOKE_CONSUMER_APP_ID/SMOKE_API_TOKEN not set: the app must already have access"
fi

# b. Token (FR-468, §4.110): client_secret_basic.
curl_conf "$WORK/client.conf" "user = $(conf_quote "$SMOKE_CONSUMER_CLIENT_ID:$SMOKE_CONSUMER_CLIENT_SECRET")"
step "Token (client_credentials)" 200 -K "$WORK/client.conf" -X POST \
  --data-urlencode grant_type=client_credentials --data-urlencode "scope=pack:$SLUG" "$AUTH_URL/connect/token" || exit 1
token="$(jq -r '.access_token // empty' "$WORK/body")"
[[ -n "$token" ]] || { echo "FAIL  the token response has no access_token" >&2; exit 1; }
curl_conf "$WORK/bearer.conf" "header = $(conf_quote "Authorization: Bearer $token")"
unset token
rm -f -- "$WORK/body"

# c. Discover (FR-491).
step "List workflows (FR-491)" 200 -K "$WORK/bearer.conf" "$CONSUMER_URL/v1/workflows" || exit 1
grep -qF "\"$SLUG\"" "$WORK/body" || { echo "FAIL  GET /v1/workflows doesn't list '$SLUG'" >&2; head -c 1500 "$WORK/body" >&2; exit 1; }
step "Describe workflow (FR-491)" 200 -K "$WORK/bearer.conf" "$CONSUMER_URL/v1/workflows/$SLUG" || exit 1
pipeline="${SMOKE_CONSUMER_PIPELINE:-$(jq -r '(.pipelines // [])[0].id // empty' "$WORK/body")}"
[[ -n "$pipeline" ]] || { echo "FAIL  no pipeline: GET /v1/workflows/$SLUG describes none; set SMOKE_CONSUMER_PIPELINE" >&2; exit 1; }

# e. Start a run (FR-492).
body="$(jq -cn --arg p "$pipeline" --arg s "$SUBJECT" --arg i "${SMOKE_CONSUMER_INPUTS:-}" \
  '{pipeline: $p, subject: $s} + (if $i == "" then {} else {inputs: ($i | fromjson)} end)')"
step "Start a run (FR-492)" 201 -K "$WORK/bearer.conf" -X POST -H 'Content-Type: application/json' --data "$body" \
  "$CONSUMER_URL/v1/workflows/$SLUG/runs" || exit 1
location="$(tr -d '\r' <"$WORK/headers" | sed -n 's/^[Ll]ocation:[[:space:]]*//p' | tail -n 1)"
[[ -n "$location" ]] || { echo "FAIL  the 201 has no Location header" >&2; exit 1; }
[[ "$location" =~ ^https?:// ]] || location="$CONSUMER_URL/${location#/}"

# f. Read it back (FR-493).
step "Read the run (FR-493)" 200 -K "$WORK/bearer.conf" "$location" || exit 1

echo "Consumer API smoke test passed with the quick start: $CONSUMER_URL (pack $SLUG, pipeline $pipeline, run $location)"
