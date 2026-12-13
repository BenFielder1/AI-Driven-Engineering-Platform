#!/usr/bin/env bash
# FR-111: smoke test for a deployed environment (Railway preview/production), through the public web URL, and (FR-540)
# the auth host's sign-in pages.
# Usage: deploy/scripts/smoke-remote.sh <base-url> [auth-url]     e.g. https://tevrin.benfielder.com https://auth.tevrin.benfielder.com
#   auth-url  the auth host's origin (or env SMOKE_AUTH_URL). Optional: without it, the origin web's /api/auth/signin
#             redirects to is used (https only), and check 5b is skipped.
#
# Read-only checks (always):
#   1. GET  /healthz              -> 200, body "ok"
#   2. GET  /api/health/ready     -> 200 via the web server's /api proxy (DB reachable, migrations applied)
#   3. GET  /login                -> 200 with the FR-99 headers (CSP 'nonce-…', X-Frame-Options DENY, nosniff)
#   4. GET  /api/auth/me          -> 401 application/problem+json, errorCode UNAUTHENTICATED (no cookie sent)
#   5. API not public             -> with API_PUBLIC_URL set (a URL the API must NOT answer on), GET
#                                    $API_PUBLIC_URL/api/health/live must not reach the API; skipped otherwise. In CI,
#                                    deploy.yml asserts it from Railway first (api has no domain and no TCP proxy).
#   5b. GET <auth-url>/account/signin -> 200 with the FR-540 CSP (default-src 'none', form-action naming base-url,
#                                    frame-ancestors 'none'); only with an auth URL
# Sign-in round trip (only when SMOKE_EMAIL and SMOKE_PASSWORD are set; a non-admin account):
#   6. GET  /api/auth/signin      -> through auth's Sign in page (curl and a cookie jar, deploy/scripts/sign-in-via-auth.sh,
#                                    FR-540, §4.123) and back through /api/auth/oidc/callback: the tevrin.auth cookie.
#                                    If the Sign in page refuses the credentials, the account is created on auth's
#                                    Create an account page (SMOKE_REGISTER=0 turns that off). FR-3: on an empty database
#                                    the first account becomes Admin, so deploy to an environment that has its admin.
#   7. GET  /api/projects         -> 200
#   8. WS   /api/hubs/projects    -> SignalR handshake completes (deploy/scripts/smoke-ws.mjs, Node 24)
#   9. POST /api/auth/logout      -> 200 with X-XSRF-TOKEN and { endSessionUrl } on the auth host (FR-536), which is
#                                    then followed so the auth session ends too
# Never prints cookies, tokens or the password. A refused password isn't retried (the account would lock out).
# Retries failing checks until SMOKE_TIMEOUT seconds (default 180) after the start, then exits 1 naming the checks.
# Needs: bash, curl (7.55+ for `-H @file`), grep, sed, awk; node 24 for checks 8 and 9.
set -euo pipefail

usage() { echo "Usage: $0 <base-url> [auth-url]   (env: SMOKE_EMAIL, SMOKE_PASSWORD, SMOKE_AUTH_URL, SMOKE_REGISTER, API_PUBLIC_URL, SMOKE_TIMEOUT)" >&2; exit 2; }
[[ $# -ge 1 && $# -le 2 ]] || usage
BASE_URL="${1%/}"
[[ "$BASE_URL" =~ ^https?://[^/]+$ ]] || { echo "base-url must be an origin like https://host (no path)" >&2; usage; }
AUTH_URL="${2:-${SMOKE_AUTH_URL:-}}"
AUTH_URL="${AUTH_URL%/}"
[[ -z "$AUTH_URL" || "$AUTH_URL" =~ ^https?://[^/]+$ ]] || { echo "auth-url must be an origin like https://host (no path)" >&2; usage; }

TIMEOUT="${SMOKE_TIMEOUT:-180}"
START="$(date +%s)"
DEADLINE=$(( START + TIMEOUT ))
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

WORK="$(mktemp -d "${TMPDIR:-/tmp}/tevrin-smoke-remote.XXXXXX")"
chmod 700 "$WORK"
cleanup() { [[ -n "${WORK:-}" && -d "$WORK" && "$WORK" == *tevrin-smoke-remote.* ]] && rm -rf -- "$WORK"; }
trap cleanup EXIT
JAR="$WORK/cookies"
FAILED=()

pass() { printf 'PASS  %-28s %s\n' "$1" "$2"; }
skip() { printf 'SKIP  %-28s %s\n' "$1" "$2"; }
failed() {
  printf 'FAIL  %-28s %s\n' "$1" "$2" >&2
  FAILED+=("$1")
}
out_of_time() { [[ $(date +%s) -ge $DEADLINE ]]; }

# request METHOD PATH [curl args...]: one request to BASE_URL with the session cookie jar. Sets STATUS (000 on a
# transport error) and CURL_ERR; body in $WORK/body, headers in $WORK/headers (CR stripped).
request() {
  local method="$1" path="$2"
  shift 2
  local code=0
  STATUS="$(curl -sS --max-time 15 -X "$method" -b "$JAR" -c "$JAR" -o "$WORK/body" -D "$WORK/headers.raw" \
    -w '%{http_code}' "$@" "$BASE_URL$path" 2>"$WORK/err")" || code=$?
  CURL_ERR=""
  if [[ $code -ne 0 ]]; then
    STATUS="000"
    CURL_ERR="curl exit $code: $(head -c 200 "$WORK/err")"
  fi
  tr -d '\r' <"$WORK/headers.raw" >"$WORK/headers" 2>/dev/null || : >"$WORK/headers"
}

has_header() { grep -qiE "$1" "$WORK/headers"; }

# xsrf_header_file: writes the X-XSRF-TOKEN request header to a file in the private temp dir and prints its path. curl
# reads it with `-H @file`, so the token never appears in argv (visible to other processes on the machine).
xsrf_header_file() {
  printf 'X-XSRF-TOKEN: %s\n' "$(cookie XSRF-TOKEN)" >"$WORK/xsrf-header"
  printf '%s' "$WORK/xsrf-header"
}

# The jar also holds the auth host's cookies (tevrin.idp, its antiforgery cookie) since FR-540's sign-in: only web's are
# read below. WEB_HOST is BASE_URL's host, lower-cased and without the port (cookies ignore ports).
WEB_HOST="$(printf '%s' "${BASE_URL#*://}" | sed -E 's/:[0-9]+$//' | tr '[:upper:]' '[:lower:]')"

# cookie NAME: the value of one of web's cookies in the jar (Netscape format; HttpOnly lines start with #HttpOnly_).
cookie() {
  awk -v n="$1" -v host="$WEB_HOST" 'BEGIN { FS = "\t" } { sub(/^#HttpOnly_/, "", $1); d = tolower($1); sub(/^\./, "", d) }
    $0 !~ /^#/ && NF >= 7 && $6 == n && d == host { v = $7 } END { print v }' "$JAR" 2>/dev/null
}

# cookie_header: "a=1; b=2" for web's cookies in the jar (for the WebSocket request).
cookie_header() {
  awk -v host="$WEB_HOST" 'BEGIN { FS = "\t"; s = "" } { sub(/^#HttpOnly_/, "", $1); d = tolower($1); sub(/^\./, "", d) }
    $0 !~ /^#/ && NF >= 7 && d == host { s = s (s == "" ? "" : "; ") $6 "=" $7 } END { print s }' "$JAR" 2>/dev/null
}

# retry NAME FN: runs FN (which sets REASON, empty on success) until it passes or the deadline is reached.
# Every check gets at least one attempt. FN may set FATAL=1 for failures that retrying can't fix.
retry() {
  local name="$1" fn="$2"
  while :; do
    REASON="" FATAL=0
    "$fn"
    if [[ -z "$REASON" ]]; then pass "$name" "$DETAIL"; return 0; fi
    if [[ $FATAL -eq 1 ]] || out_of_time; then failed "$name" "$REASON"; return 1; fi
    sleep 5
  done
}

# --- Read-only checks --------------------------------------------------------------------------------------------
check_healthz() {
  request GET /healthz; DETAIL="/healthz -> $STATUS"
  if [[ $STATUS != 200 ]]; then REASON="status $STATUS, want 200 ${CURL_ERR}"
  elif ! grep -qE '^ok$' "$WORK/body"; then REASON='body is not "ok"'; fi
}

check_ready() {
  request GET /api/health/ready; DETAIL="/api/health/ready -> $STATUS"
  if [[ $STATUS != 200 ]]; then REASON="status $STATUS, want 200 (502: api down; 503: DB or migrations) ${CURL_ERR}"; fi
}

check_login_page() {
  request GET /login; DETAIL="/login -> $STATUS (CSP nonce, XFO DENY, nosniff)"
  if [[ $STATUS != 200 ]]; then REASON="status $STATUS, want 200 ${CURL_ERR}"
  elif ! has_header "^content-security-policy:.*'nonce-[A-Za-z0-9+/=]+'"; then REASON="no CSP header with a 'nonce-…' source"
  elif ! has_header '^x-frame-options:[[:space:]]*DENY[[:space:]]*$'; then REASON='X-Frame-Options is not DENY'
  elif ! has_header '^x-content-type-options:[[:space:]]*nosniff[[:space:]]*$'; then REASON='X-Content-Type-Options is not nosniff'; fi
}

check_me_anonymous() {
  : >"$JAR"  # no cookies at all
  request GET /api/auth/me; DETAIL="/api/auth/me (no cookie) -> $STATUS problem+json"
  if [[ $STATUS != 401 ]]; then REASON="status $STATUS, want 401 ${CURL_ERR}"
  elif ! has_header '^content-type:[[:space:]]*application/problem\+json'; then REASON='content type is not application/problem+json'
  elif ! grep -q '"errorCode":"UNAUTHENTICATED"' "$WORK/body"; then REASON='body has no errorCode UNAUTHENTICATED'; fi
}

# FR-540: auth's Sign in page, with its CSP (the form may post only to itself and to the web app).
check_auth_page() {
  local status code=0 csp
  DETAIL="$AUTH_URL/account/signin -> CSP default-src 'none', form-action $BASE_URL"
  status="$(curl -sS --max-time 15 -o "$WORK/auth-body" -D "$WORK/auth-headers.raw" -w '%{http_code}' "$AUTH_URL/account/signin" 2>"$WORK/err")" || code=$?
  if [[ $code -ne 0 ]]; then REASON="curl exit $code: $(head -c 200 "$WORK/err")"; return; fi
  csp="$(tr -d '\r' <"$WORK/auth-headers.raw" | grep -iE '^content-security-policy:' | head -n 1 || true)"
  if [[ $status != 200 ]]; then REASON="status $status, want 200"
  elif [[ -z "$csp" ]]; then REASON='no Content-Security-Policy header'
  elif [[ "$csp" != *"default-src 'none'"* || "$csp" != *"frame-ancestors 'none'"* ]]; then REASON="CSP isn't the FR-540 policy: ${csp#*: }"
  elif [[ "$csp" != *"form-action 'self' "*"$BASE_URL"* ]]; then REASON="CSP form-action doesn't name $BASE_URL (App__PublicBaseUrl or the redirect URI on auth): ${csp#*: }"
  fi
}

check_api_not_public() {
  local url="${API_PUBLIC_URL%/}/api/health/live" status code=0
  DETAIL="$url not served by the API"
  status="$(curl -sS --max-time 10 -o "$WORK/api-body" -w '%{http_code}' "$url" 2>/dev/null)" || code=$?
  # A transport error or Railway's edge 404 ("Application not found") means nothing public answers. A 2xx, or a
  # problem+json from ASP.NET, means the API is publicly reachable. Retrying can't change that, so it fails at once.
  if [[ $code -eq 0 && ( $status == 2* || $status == 401 || $status == 403 ) ]]; then
    REASON="the API answered $status at a public URL: remove its public domain/TCP proxy"; FATAL=1
  fi
  DETAIL="$DETAIL (${status:-no response}"; [[ $code -ne 0 ]] && DETAIL="$DETAIL, curl exit $code"; DETAIL="$DETAIL)"
}

# --- Sign-in round trip ------------------------------------------------------------------------------------------
# FR-540: the whole browser flow through the auth host's pages (deploy/scripts/sign-in-via-auth.sh, a fresh jar).
check_sign_in() {
  local code=0
  : >"$JAR"
  DETAIL="/api/auth/signin -> ${AUTH_URL:-auth}/account/signin -> /api/auth/oidc/callback (tevrin.auth, XSRF-TOKEN)"
  SIGN_IN_EMAIL="$SMOKE_EMAIL" SIGN_IN_PASSWORD="$SMOKE_PASSWORD" SIGN_IN_REGISTER="${SMOKE_REGISTER:-1}" \
    SIGN_IN_NAME="Tevrin smoke" SIGN_IN_RETURN_URL=/home \
    bash "$SCRIPT_DIR/sign-in-via-auth.sh" "$BASE_URL" "$JAR" ${AUTH_URL:+"$AUTH_URL"} 2>"$WORK/sign-in.log" || code=$?
  case "$code" in
    0) [[ -n "$(cookie XSRF-TOKEN)" ]] || REASON='signed in, but web set no XSRF-TOKEN cookie' ;;
    2) REASON="credentials refused and the account couldn't be created (check SMOKE_EMAIL/SMOKE_PASSWORD): $(tail -n 2 "$WORK/sign-in.log" | tr '\n' ' ')"; FATAL=1 ;;
    3) REASON="rate limited by the auth host (429): $(tail -n 1 "$WORK/sign-in.log")"; FATAL=1 ;;
    *) REASON="exit $code: $(tail -n 2 "$WORK/sign-in.log" | tr '\n' ' ')" ;;
  esac
}

check_projects() {
  request GET /api/projects; DETAIL="/api/projects -> $STATUS"
  if [[ $STATUS != 200 ]]; then REASON="status $STATUS, want 200 ${CURL_ERR}"; fi
}

check_hub() {
  local out code=0
  DETAIL="/api/hubs/projects WebSocket + SignalR handshake"
  out="$(SMOKE_WS_BASE_URL="$BASE_URL" SMOKE_WS_COOKIE="$(cookie_header)" node "$SCRIPT_DIR/smoke-ws.mjs" 2>&1)" || code=$?
  if [[ $code -ne 0 ]]; then REASON="${out:-node exit $code}"; fi
}

check_logout() {
  local end_session end_status code=0
  request POST /api/auth/logout -H "@$(xsrf_header_file)"; DETAIL="/api/auth/logout -> $STATUS"
  if [[ $STATUS != 200 ]]; then REASON="status $STATUS, want 200 (403: antiforgery) ${CURL_ERR}"; return; fi
  # FR-536: { endSessionUrl } is auth's /connect/endsession; following it ends the auth session (tevrin.idp) too.
  end_session="$(node -e 'let s = ""; process.stdin.on("data", (d) => (s += d)).on("end", () => {
      try { process.stdout.write(String(JSON.parse(s).endSessionUrl ?? "")) } catch { process.stdout.write("") } })' <"$WORK/body")"
  if [[ "$end_session" != http*://*/connect/endsession* ]]; then REASON='the response has no endSessionUrl on the auth host'; return; fi
  if [[ -n "$AUTH_URL" && "${end_session,,}" != "${AUTH_URL,,}/"* ]]; then REASON="endSessionUrl isn't on $AUTH_URL (Auth__Issuer on api)"; FATAL=1; return; fi
  end_status="$(curl -sS -L --max-redirs 5 --max-time 15 -b "$JAR" -c "$JAR" -o /dev/null -w '%{http_code}' "$end_session" 2>/dev/null)" || code=$?
  DETAIL="$DETAIL, end session -> ${end_status:-no response}"
  if [[ $code -ne 0 || $end_status != 200 ]]; then REASON="following endSessionUrl gave ${end_status:-curl exit $code}, want 200"; fi
}

# --- Run -----------------------------------------------------------------------------------------------------------
echo "Smoke test (FR-111): $BASE_URL (retrying for up to ${TIMEOUT}s)"
retry "Web liveness" check_healthz || true
retry "API readiness (via web)" check_ready || true
retry "Login page + FR-99 headers" check_login_page || true
retry "Anonymous /api/auth/me" check_me_anonymous || true
if [[ -n "$AUTH_URL" ]]; then
  retry "Auth sign-in page + CSP" check_auth_page || true
else
  skip "Auth sign-in page + CSP" "no auth URL (pass it as the second argument or SMOKE_AUTH_URL)"
fi
if [[ -n "${API_PUBLIC_URL:-}" ]]; then
  retry "API has no public URL" check_api_not_public || true
else
  skip "API has no public URL" "set API_PUBLIC_URL to probe a URL; the deploy workflow checks api has no domain or TCP proxy"
fi

if [[ -n "${SMOKE_EMAIL:-}" && -n "${SMOKE_PASSWORD:-}" ]]; then
  command -v node >/dev/null 2>&1 || { failed "Sign-in round trip" "node (24+) is required"; }
  if command -v node >/dev/null 2>&1; then
    if retry "Sign in through auth" check_sign_in; then
      retry "Projects list" check_projects || true
      retry "SignalR WebSocket" check_hub || true
      retry "Sign out" check_logout || true
    fi
  fi
else
  skip "Sign-in round trip" "SMOKE_EMAIL and SMOKE_PASSWORD not set"
fi

if [[ ${#FAILED[@]} -gt 0 ]]; then
  {
    echo "Smoke test FAILED ($BASE_URL): ${FAILED[*]}"
    echo "Look at the Railway deploy and runtime logs for web, api and auth (railway logs --service <name>)."
    echo "Rollback: deploy/railway/README.md#rollback (redeploy the previous deployment in Railway)."
  } >&2
  exit 1
fi
echo "Smoke test passed: $BASE_URL"
