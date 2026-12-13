#!/usr/bin/env bash
# FR-540 (1.0.0): signs a browser-like client in to Tevrin web through the auth host's pages, with curl and a cookie jar,
# the way a person does (§4.123). Shared by smoke-remote.sh; scripts/perf/sign-in-via-auth.mjs is the same flow in Node.
# Usage: deploy/scripts/sign-in-via-auth.sh <web-url> <cookie-jar> [auth-url]
#   web-url     the web app's origin, e.g. https://www.tevrin.dev or http://localhost:8080
#   cookie-jar  a curl cookie jar (Netscape format), read and written. On success it holds web's tevrin.auth session
#               cookie and XSRF-TOKEN, and auth's tevrin.idp.
#   auth-url    the auth host's origin, e.g. https://auth.tevrin.dev. Credentials are only ever posted to this origin.
#               Optional: without it, the origin web redirects to is used (it must be https, or http on localhost).
# Env:
#   SIGN_IN_EMAIL, SIGN_IN_PASSWORD   the account (required). Never printed, and never put in argv: curl reads them from
#                                     files in a private temp dir.
#   SIGN_IN_REGISTER=1                when the Sign in page refuses the credentials, create the account on the Create an
#                                     account page (prompt=create) and sign in with it (default 1; 0 = never register).
#                                     FR-3: the first account of an empty database becomes Admin.
#   SIGN_IN_NAME                      the name for a new account (default "Tevrin smoke").
#   SIGN_IN_RETURN_URL                where web sends the browser afterwards (default /home).
# The flow, each hop with the jar (redirects followed by curl):
#   1. GET  <web>/api/auth/signin?returnUrl=…  -> 302 <auth>/connect/authorize?client_id=tevrin-web…
#                                              -> 302 <auth>/account/signin?ReturnUrl=…  (200, the form)
#      With a live tevrin.idp the authorize request completes at once: back on web, signed in, no form.
#   2. scrape the form's action and its antiforgery token (__RequestVerificationToken)
#   3. POST <auth>/account/signin (Email, Password, token) -> 302 /connect/authorize -> 302 <web>/api/auth/oidc/callback
#                                              -> 302 <web><returnUrl>, with Set-Cookie tevrin.auth on the way
# Exit: 0 signed in; 1 failed, worth retrying (network, 5xx, unexpected page); 2 the credentials were refused and no
# account could be created (don't retry: retries would lock the account out); 3 rate limited (429; wait a minute).
# Needs: bash, curl, grep, sed, awk, mktemp.
set -euo pipefail

usage() { echo "Usage: $0 <web-url> <cookie-jar> [auth-url]   (env: SIGN_IN_EMAIL, SIGN_IN_PASSWORD, SIGN_IN_REGISTER, SIGN_IN_NAME, SIGN_IN_RETURN_URL)" >&2; exit 64; }
[[ $# -ge 2 && $# -le 3 ]] || usage
WEB_URL="${1%/}"
JAR="$2"
AUTH_URL="${3:-}"
AUTH_URL="${AUTH_URL%/}"
[[ "$WEB_URL" =~ ^https?://[^/]+$ ]] || { echo "web-url must be an origin like https://host (no path)" >&2; usage; }
[[ -z "$AUTH_URL" || "$AUTH_URL" =~ ^https?://[^/]+$ ]] || { echo "auth-url must be an origin like https://host (no path)" >&2; usage; }
[[ -n "${SIGN_IN_EMAIL:-}" && -n "${SIGN_IN_PASSWORD:-}" ]] || { echo "SIGN_IN_EMAIL and SIGN_IN_PASSWORD must be set" >&2; exit 64; }
REGISTER="${SIGN_IN_REGISTER:-1}"
RETURN_URL="${SIGN_IN_RETURN_URL:-/home}"
[[ "$RETURN_URL" == /* ]] || { echo "SIGN_IN_RETURN_URL must be a local path" >&2; exit 64; }
touch "$JAR"

WORK="$(mktemp -d "${TMPDIR:-/tmp}/tevrin-sign-in.XXXXXX")"
chmod 700 "$WORK"
cleanup() { [[ -n "${WORK:-}" && -d "$WORK" && "$WORK" == *tevrin-sign-in.* ]] && rm -rf -- "$WORK"; }
trap cleanup EXIT

say() { printf '  sign-in: %s\n' "$*" >&2; }
# native_path PATH: PATH as the curl binary reads it. Git Bash on Windows rewrites a whole argument that is a path for
# native programs, but not one inside `name@path`, so convert it there (C:/...); elsewhere it is unchanged.
native_path() { if command -v cygpath >/dev/null 2>&1; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

lower() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]'; }
# origin_of URL: scheme://host[:port], lower-cased.
origin_of() { lower "$(printf '%s' "$1" | sed -E 's#^([A-Za-z][A-Za-z0-9+.-]*://[^/?#]+).*#\1#')"; }
# urlencode TEXT: percent-encodes everything but unreserved characters (for the returnUrl query value).
urlencode() {
  local s="$1" out="" c i
  for (( i = 0; i < ${#s}; i++ )); do
    c="${s:i:1}"
    case "$c" in [A-Za-z0-9.~_-]) out+="$c" ;; *) out+="$(printf '%%%02X' "'$c")" ;; esac
  done
  printf '%s' "$out"
}

# fetch [curl args...] URL: follows redirects with the jar. Sets STATUS (000 on a transport error) and FINAL_URL; the
# last response's body is in $WORK/body.
fetch() {
  local out code=0
  out="$(curl -sS -L --max-redirs 10 --max-time 20 -b "$JAR" -c "$JAR" -o "$WORK/body" \
    -w '%{http_code} %{url_effective}' "$@" 2>"$WORK/err")" || code=$?
  if [[ $code -ne 0 ]]; then
    STATUS=000; FINAL_URL=""
    say "curl exit $code: $(head -c 200 "$WORK/err")"
    return 0
  fi
  STATUS="${out%% *}"; FINAL_URL="${out#* }"
}

# has_session: web's tevrin.auth cookie is in the jar (auth sets tevrin.idp, never tevrin.auth).
has_session() {
  awk 'BEGIN { FS = "\t"; found = 0 } { sub(/^#HttpOnly_/, "", $1) } $0 !~ /^#/ && NF >= 7 && $6 == "tevrin.auth" && $7 != "" { found = 1 } END { exit found ? 0 : 1 }' "$JAR"
}

WEB_ORIGIN="$(origin_of "$WEB_URL")"

# allowed_auth_origin ORIGIN: whether credentials may be posted there.
allowed_auth_origin() {
  local origin="$1"
  if [[ -n "$AUTH_URL" ]]; then [[ "$origin" == "$(origin_of "$AUTH_URL")" ]]; return; fi
  [[ "$origin" == https://* || "$origin" =~ ^http://(localhost|127\.0\.0\.1)(:[0-9]+)?$ ]]
}

# start PROMPT: step 1, from web to auth's page (signin, or register with PROMPT=create). Returns 0 with PAGE_ORIGIN and
# FINAL_URL set when a form is shown, 10 when the session came back with no form, else the exit code to return.
start() {
  local query
  query="returnUrl=$(urlencode "$RETURN_URL")"
  [[ "$1" != create ]] || query="$query&prompt=create"
  : >"$WORK/body"
  fetch "$WEB_URL/api/auth/signin?$query"
  if [[ "$STATUS" == 000 ]]; then return 1; fi
  if [[ "$STATUS" == 429 ]]; then say "rate limited (429) at $(origin_of "$FINAL_URL")"; return 3; fi
  PAGE_ORIGIN="$(origin_of "$FINAL_URL")"
  if [[ "$PAGE_ORIGIN" == "$WEB_ORIGIN" ]]; then
    if has_session; then say "signed in with the auth host's live session (no form)"; return 10; fi
    say "web answered $STATUS at ${FINAL_URL%%\?*} without a session (want the auth host's page; /login?error=SIGN_IN_FAILED means api couldn't start the flow)"
    return 1
  fi
  if [[ "$STATUS" != 200 ]]; then say "the auth host answered $STATUS at ${FINAL_URL%%\?*}"; return 1; fi
  if ! allowed_auth_origin "$PAGE_ORIGIN"; then
    say "web redirected to $PAGE_ORIGIN, which isn't the expected auth host${AUTH_URL:+ ($AUTH_URL)}: not posting credentials there"
    return 2
  fi
  return 0
}

# form_fields: sets ACTION (absolute, on PAGE_ORIGIN) and writes the antiforgery token to $WORK/token.
form_fields() {
  local action token
  action="$(grep -oE '<form[^>]* action="[^"]*"' "$WORK/body" | head -n 1 | sed -E 's/.*action="([^"]*)"/\1/')" || action=""
  token="$(grep -oE 'name="__RequestVerificationToken"[^>]*value="[^"]*"' "$WORK/body" | head -n 1 | sed -E 's/.*value="([^"]*)"/\1/')" || token=""
  if [[ -z "$action" || -z "$token" ]]; then say "no sign-in form on ${FINAL_URL%%\?*} (form action or antiforgery token missing)"; return 1; fi
  # HTML attribute decoding: Razor writes & as &amp; (the rest of the URL is percent-encoded).
  action="$(printf '%s' "$action" | sed -e 's/&amp;/\&/g' -e 's/&#x2B;/+/g' -e 's/&#x3D;/=/g' -e 's/&#x2F;/\//g')"
  case "$action" in
    /*) ACTION="$PAGE_ORIGIN$action" ;;
    http://*|https://*)
      [[ "$(origin_of "$action")" == "$PAGE_ORIGIN" ]] || { say "the form posts to $(origin_of "$action"), not $PAGE_ORIGIN: refusing"; return 2; }
      ACTION="$action" ;;
    *) say "unexpected form action on ${FINAL_URL%%\?*}"; return 1 ;;
  esac
  printf '%s' "$token" >"$WORK/token"
}

# submit FIELD...: posts the form (each FIELD's value is in $WORK/<FIELD>) and follows the redirects back to web.
# Returns 0 signed in, 2 refused (the form came back), 3 rate limited, 1 anything else.
submit() {
  local args=() field
  for field in "$@"; do args+=(--data-urlencode "$field@$(native_path "$WORK/$field")"); done
  args+=(--data-urlencode "__RequestVerificationToken@$(native_path "$WORK/token")")
  # The POST itself follows no redirect, so the credentials can never be re-posted elsewhere (a 307/308 keeps the body).
  # Only then are the redirects followed, as GETs.
  local out code=0 next
  out="$(curl -sS --max-time 20 -b "$JAR" -c "$JAR" -o "$WORK/body" -w '%{http_code} %{redirect_url}' \
    "${args[@]}" "$ACTION" 2>"$WORK/err")" || code=$?
  rm -f -- "$WORK/Password"
  if [[ $code -ne 0 ]]; then say "curl exit $code: $(head -c 200 "$WORK/err")"; return 1; fi
  STATUS="${out%% *}"; next="${out#* }"; FINAL_URL="$ACTION"
  if [[ "$STATUS" == 307 || "$STATUS" == 308 ]]; then
    say "the auth host answered $STATUS to the post (would re-post the credentials to $(origin_of "$next")): refusing"
    return 1
  fi
  if [[ "$STATUS" == 3* && -n "$next" ]]; then fetch "$next"; fi
  if [[ "$STATUS" == 000 ]]; then return 1; fi
  if [[ "$STATUS" == 429 ]]; then say "rate limited (429) by the auth host"; return 3; fi
  if [[ "$(origin_of "$FINAL_URL")" == "$WEB_ORIGIN" ]]; then
    if has_session; then return 0; fi
    say "back on web (${FINAL_URL%%\?*}, $STATUS) without a tevrin.auth cookie (the callback failed: see api's log for the reason)"
    return 1
  fi
  if [[ "$STATUS" == 200 || "$STATUS" == 400 ]] && grep -qE '<form[^>]* method="post"' "$WORK/body"; then return 2; fi
  say "the auth host answered $STATUS at ${FINAL_URL%%\?*} after the post"
  return 1
}

write_credentials() {
  printf '%s' "$SIGN_IN_EMAIL" >"$WORK/Email"
  printf '%s' "$SIGN_IN_PASSWORD" >"$WORK/Password"
}

# --- Sign in ---------------------------------------------------------------------------------------------------------
rc=0; start login || rc=$?
if [[ $rc -eq 10 ]]; then exit 0; fi
if [[ $rc -ne 0 ]]; then exit "$rc"; fi
form_fields || exit $?
write_credentials
rc=0; submit Email Password || rc=$?
if [[ $rc -eq 0 ]]; then say "signed in on $PAGE_ORIGIN/account/signin"; exit 0; fi
if [[ $rc -ne 2 ]]; then exit "$rc"; fi
if [[ "$REGISTER" != 1 ]]; then say "the Sign in page refused the credentials (SIGN_IN_REGISTER=0: not creating the account)"; exit 2; fi

# --- Create the account (prompt=create), then it continues signed in --------------------------------------------------
say "the Sign in page refused the credentials; creating the account on the Create an account page"
rc=0; start create || rc=$?
if [[ $rc -eq 10 ]]; then exit 0; fi
if [[ $rc -ne 0 ]]; then exit "$rc"; fi
form_fields || exit $?
write_credentials
printf '%s' "${SIGN_IN_NAME:-Tevrin smoke}" >"$WORK/Name"
rc=0; submit Email Name Password || rc=$?
if [[ $rc -eq 0 ]]; then say "created the account and signed in on $PAGE_ORIGIN/account/register"; exit 0; fi
if [[ $rc -eq 2 ]]; then
  say "the Create an account page refused it too: the account exists with another password, or the password doesn't meet the rule"
fi
exit "$rc"
