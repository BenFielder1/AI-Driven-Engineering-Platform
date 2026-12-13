#!/usr/bin/env bash
# FR-478: smoke test for the auth host (Tevrin.Auth), by HTTP only: no kubectl and no Railway CLI, so it never touches
# a cluster or a platform. Used by smoke.sh (Docker Desktop), CI's image job and deploy-environment.yml (Railway).
# Usage: deploy/scripts/smoke-auth.sh <auth-url> [expected-issuer]
#   auth-url          origin the host answers on, e.g. http://localhost:8081 or https://auth.tevrin.benfielder.com
#   expected-issuer   the configured Auth__Issuer (default: <auth-url>/). FR-468: the issuer is fixed, never inferred
#                     from the request, so it must match exactly, trailing slash included.
# Checks (each retried until SMOKE_TIMEOUT seconds after the start, default 120):
#   1. GET /health/live                         -> 200
#   2. GET /health/ready                        -> 200 (database reachable)
#   3. GET /.well-known/openid-configuration    -> 200, issuer == expected-issuer; with jq also grant_types_supported ==
#                                                  ["authorization_code","client_credentials"] (sorted),
#                                                  code_challenge_methods_supported == ["S256"], and token_endpoint,
#                                                  jwks_uri, registration_endpoint, authorization_endpoint and
#                                                  end_session_endpoint present (FR-468, FR-474, FR-530)
#   4. GET /.well-known/jwks                    -> 200 with at least one key (jq only)
# Env: SMOKE_AUTH_HEADER, one extra request header (CI sends "X-Forwarded-Proto: https" to stand in for a TLS edge).
# Needs: bash, curl, grep; jq for the full checks 3 and 4 (without jq only the issuer is checked, with a notice).
set -euo pipefail

usage() { echo "Usage: $0 <auth-url> [expected-issuer]   (env: SMOKE_TIMEOUT, SMOKE_AUTH_HEADER)" >&2; exit 2; }
[[ $# -ge 1 && $# -le 2 ]] || usage
AUTH_URL="${1%/}"
[[ "$AUTH_URL" =~ ^https?://[^/]+$ ]] || { echo "auth-url must be an origin like https://host (no path)" >&2; usage; }
ISSUER="${2:-$AUTH_URL/}"
TIMEOUT="${SMOKE_TIMEOUT:-120}"
DEADLINE=$(( $(date +%s) + TIMEOUT ))
HEADER_ARGS=()
[[ -z "${SMOKE_AUTH_HEADER:-}" ]] || HEADER_ARGS=(-H "$SMOKE_AUTH_HEADER")
HAVE_JQ=0
command -v jq >/dev/null 2>&1 && HAVE_JQ=1

WORK="$(mktemp -d "${TMPDIR:-/tmp}/tevrin-smoke-auth.XXXXXX")"
cleanup() { [[ -n "${WORK:-}" && -d "$WORK" && "$WORK" == *tevrin-smoke-auth.* ]] && rm -rf -- "$WORK"; }
trap cleanup EXIT

# ere_escape TEXT: TEXT as a literal extended regex.
ere_escape() { printf '%s' "$1" | sed -e 's/[][\.*^$+?(){}|/]/\\&/g'; }

# body_ok NAME: extra checks on $WORK/body for the named check; prints the reason on failure.
body_ok() {
  local body="$WORK/body"
  case "$1" in
    discovery)
      if [[ $HAVE_JQ -eq 1 ]]; then
        jq -e . "$body" >/dev/null 2>&1 || { echo "body is not JSON"; return 1; }
        local got
        got="$(jq -r '.issuer // "(none)"' "$body")"
        [[ "$got" == "$ISSUER" ]] || { echo "issuer is '$got', want '$ISSUER'"; return 1; }
        jq -e '(.grant_types_supported | sort) == ["authorization_code","client_credentials"]' "$body" >/dev/null \
          || { echo "grant_types_supported is $(jq -c '.grant_types_supported' "$body"), want [\"authorization_code\",\"client_credentials\"]"; return 1; }
        jq -e '.code_challenge_methods_supported == ["S256"]' "$body" >/dev/null \
          || { echo "code_challenge_methods_supported is $(jq -c '.code_challenge_methods_supported' "$body"), want [\"S256\"]"; return 1; }
        jq -e '(.token_endpoint | type) == "string" and (.jwks_uri | type) == "string" and (.registration_endpoint | type) == "string"
               and (.authorization_endpoint | type) == "string" and (.end_session_endpoint | type) == "string"' "$body" >/dev/null \
          || { echo "token_endpoint, jwks_uri, registration_endpoint, authorization_endpoint or end_session_endpoint is missing"; return 1; }
      else
        grep -qE "\"issuer\"[[:space:]]*:[[:space:]]*\"$(ere_escape "$ISSUER")\"" "$body" \
          || { echo "issuer is not '$ISSUER'"; return 1; }
      fi ;;
    jwks)
      jq -e '(.keys | length) >= 1' "$WORK/body" >/dev/null 2>&1 || { echo "no keys in the JWKS"; return 1; } ;;
  esac
}

# check NAME PATH [BODY_CHECK]: GET AUTH_URL+PATH until 200 (and BODY_CHECK passes) or the deadline.
check() {
  local name="$1" path="$2" body_check="${3:-}" status code reason
  while :; do
    code=0; reason=""
    status="$(curl -sS --max-time 10 "${HEADER_ARGS[@]}" -o "$WORK/body" -w '%{http_code}' "$AUTH_URL$path" 2>"$WORK/err")" || code=$?
    if [[ $code -ne 0 ]]; then
      reason="curl exit $code: $(head -c 200 "$WORK/err")"
    elif [[ "$status" != 200 ]]; then
      reason="status $status, want 200"
    elif [[ -n "$body_check" ]]; then
      reason="$(body_ok "$body_check")" || true
    fi
    if [[ -z "$reason" ]]; then
      printf 'PASS  %-24s %s%s\n' "$name" "$AUTH_URL" "$path"
      return 0
    fi
    if [[ $(date +%s) -ge $DEADLINE ]]; then
      printf 'FAIL  %-24s %s%s -> %s\n' "$name" "$AUTH_URL" "$path" "$reason" >&2
      [[ -s "$WORK/body" ]] && { head -c 1500 "$WORK/body" >&2; echo >&2; }
      return 1
    fi
    sleep 3
  done
}

fail=0
check "Auth liveness" "/health/live" || fail=1
check "Auth readiness" "/health/ready" || fail=1
check "Discovery (FR-468)" "/.well-known/openid-configuration" discovery || fail=1
if [[ $HAVE_JQ -eq 1 ]]; then
  check "JWKS" "/.well-known/jwks" jwks || fail=1
else
  printf 'SKIP  %-24s %s\n' "JWKS + discovery fields" "jq not installed: only the issuer was checked"
fi

if [[ $fail -ne 0 ]]; then
  echo "Auth smoke test FAILED: $AUTH_URL (expected issuer $ISSUER)" >&2
  exit 1
fi
echo "Auth smoke test passed: $AUTH_URL (issuer $ISSUER)"
