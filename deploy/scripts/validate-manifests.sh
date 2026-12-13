#!/usr/bin/env bash
# Offline validation of the local overlay (no cluster access, no real secrets needed). Used by the gate and CI.
#   1. copies deploy/k8s (minus the real secrets.env and the generated overlay) to a temp dir
#   2. puts secrets.env.example in place as secrets.env in the COPY (the real file is never created or modified)
#   3. renders overlays/local and overlays/local-e2e with `kubectl kustomize`; fails if empty, mode config is wrong
#      or the web wiring (FR-104: BACKEND_URL, /healthz probes, uid 1000), the auth host (FR-478), the web sign-in
#      client on auth and api (FR-531, FR-535, FR-540) or the consumer API (FR-501) wiring is missing
#   4. runs kubeconform if it is installed
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SRC="$REPO_ROOT/deploy/k8s"

command -v kubectl >/dev/null 2>&1 || { echo "ERROR: kubectl not found." >&2; exit 1; }

WORK="$(mktemp -d "${TMPDIR:-/tmp}/tevrin-k8s-validate.XXXXXX")"
cleanup() { [[ -n "${WORK:-}" && -d "$WORK" && "$WORK" == *tevrin-k8s-validate.* ]] && rm -rf -- "$WORK"; }
trap cleanup EXIT

# Copy without the real secrets file or generated output (tar keeps relative layout; works in Git Bash and Linux).
tar -C "$SRC" --exclude='./overlays/local/secrets.env' --exclude='./overlays/local/auth-secrets.env' --exclude='./.generated' \
  -cf - . | tar -C "$WORK" -xf -
cp "$WORK/overlays/local/secrets.env.example" "$WORK/overlays/local/secrets.env"
cp "$WORK/overlays/local/auth-secrets.env.example" "$WORK/overlays/local/auth-secrets.env"

command -v kubeconform >/dev/null 2>&1 || echo "kubeconform not installed; schema validation skipped."

# doc_of KIND NAME < rendered: prints the one YAML document (split on `---`) with top-level `kind: KIND` and
# `metadata.name: NAME` (kustomize output: two-space indent, no comments).
doc_of() {
  awk -v kind="$1" -v name="$2" '
    function flush() { if (k && n) printf "%s", buf; buf = ""; k = 0; n = 0; inmeta = 0 }
    /^---$/ { flush(); next }
    { buf = buf $0 "\n" }
    $0 == "kind: " kind { k = 1 }
    /^metadata:/ { inmeta = 1; next }
    /^[^ ]/ { inmeta = 0 }
    inmeta && $0 == "  name: " name { n = 1 }
    END { flush() }'
}

# secret_of PREFIX < rendered: the Secret document named PREFIX or PREFIX-<hash> (the secretGenerator suffix).
secret_of() {
  awk -v prefix="$1" '
    function flush() { if (k && n) printf "%s", buf; buf = ""; k = 0; n = 0; inmeta = 0 }
    /^---$/ { flush(); next }
    { buf = buf $0 "\n" }
    $0 == "kind: Secret" { k = 1 }
    /^metadata:/ { inmeta = 1; next }
    /^[^ ]/ { inmeta = 0 }
    inmeta && ($0 == "  name: " prefix || index($0, "  name: " prefix "-") == 1) { n = 1 }
    END { flush() }'
}

# Both variants: overlays/local (normal deploy) and overlays/local-e2e (deploy-local.sh --e2e).
for overlay in overlays/local overlays/local-e2e; do
  # Relative paths from inside the copy: no host-path translation issues with kubectl.exe under Git Bash.
  RENDERED="$(cd "$WORK" && kubectl kustomize "$overlay")"
  if [[ -z "${RENDERED//[[:space:]]/}" ]]; then
    echo "ERROR: kubectl kustomize $overlay rendered nothing." >&2
    exit 1
  fi
  COUNT="$(grep -c '^kind:' <<<"$RENDERED" || true)"
  echo "kustomize: $overlay rendered $COUNT resources"

  # Mode-specific config must be where expected: Fake deployments only in the E2E variant.
  if [[ "$overlay" == overlays/local-e2e ]]; then
    for kv in 'Deployments__Provider: Fake' 'Databases__Provider: Fake' 'Deployments__AllowFake: "true"' 'Git__Local__ImportRoot: /data/import' \
              'Trackers__Provider: Fake' 'App__PublicBaseUrl: http://localhost:8080'; do
      grep -qF "$kv" <<<"$RENDERED" || { echo "ERROR: $overlay is missing '$kv'." >&2; exit 1; }
    done
  elif grep -qE 'Deployments__(Provider|AllowFake)|Databases__Provider|Trackers__Provider|Git__Local__ImportRoot' <<<"$RENDERED"; then
    echo "ERROR: $overlay (normal deploy) must not set Fake deployments, databases or trackers, or a Local import root." >&2
    exit 1
  fi

  # FR-104: web is the Next.js server, wired to the API through app-config, probed on /healthz, non-root (uid 1000).
  # Asserted inside the web Deployment and the app-config ConfigMap documents only, not across the whole render.
  WEB_DEPLOY="$(doc_of Deployment web <<<"$RENDERED")"
  APP_CONFIG="$(doc_of ConfigMap app-config <<<"$RENDERED")"
  [[ -n "$WEB_DEPLOY" ]] || { echo "ERROR: $overlay has no Deployment 'web'." >&2; exit 1; }
  [[ -n "$APP_CONFIG" ]] || { echo "ERROR: $overlay has no ConfigMap 'app-config'." >&2; exit 1; }
  for kv in 'runAsUser: 1000' 'runAsGroup: 1000' 'name: BACKEND_URL' 'key: BACKEND_URL' 'name: app-config' \
            'readOnlyRootFilesystem: true' 'mountPath: /tmp'; do
    grep -qF "$kv" <<<"$WEB_DEPLOY" || { echo "ERROR: $overlay web Deployment is missing '$kv' (FR-104)." >&2; exit 1; }
  done
  for probe in startupProbe readinessProbe livenessProbe; do
    grep -A3 -E "^ +${probe}:" <<<"$WEB_DEPLOY" | grep -qF 'path: /healthz' \
      || { echo "ERROR: $overlay web Deployment: $probe must probe /healthz (FR-104)." >&2; exit 1; }
  done
  grep -qE '^  BACKEND_URL: "?http://api:8080"?$' <<<"$APP_CONFIG" \
    || { echo "ERROR: $overlay app-config must set BACKEND_URL: http://api:8080 (FR-104)." >&2; exit 1; }
  # No nginx leftovers in the web Deployment or in app-config values (keys stripped), and no edge-proxy trust here.
  if grep -qiE 'nginx|TRUST_EDGE_FORWARDED' <<<"$WEB_DEPLOY" \
     || sed -nE '/^data:/,/^[^ ]/{s/^  [^:]+: *//p}' <<<"$APP_CONFIG" | grep -qi 'nginx' \
     || grep -qE '^  TRUST_EDGE_FORWARDED:' <<<"$APP_CONFIG"; then
    echo "ERROR: $overlay: web/app-config mention nginx or set TRUST_EDGE_FORWARDED (no edge proxy on Docker Desktop)." >&2
    exit 1
  fi

  # FR-163: Tevrin's own database is postgres:18 on the 18 data layout, with no 17 image or path left in the render.
  DB_STATEFULSET="$(doc_of StatefulSet db <<<"$RENDERED")"
  [[ -n "$DB_STATEFULSET" ]] || { echo "ERROR: $overlay has no StatefulSet 'db'." >&2; exit 1; }
  if grep -qE 'postgres:17|/var/lib/postgresql/data' <<<"$RENDERED"; then
    echo "ERROR: $overlay still references postgres:17 or its data path /var/lib/postgresql/data (FR-163)." >&2
    exit 1
  fi
  for kv in 'image: postgres:18' 'value: /var/lib/postgresql/18/docker' 'readOnlyRootFilesystem: true'; do
    grep -qF "$kv" <<<"$DB_STATEFULSET" || { echo "ERROR: $overlay db StatefulSet is missing '$kv' (FR-163)." >&2; exit 1; }
  done
  grep -qE 'mountPath: /var/lib/postgresql$' <<<"$DB_STATEFULSET" \
    || { echo "ERROR: $overlay db StatefulSet must mount its volume at /var/lib/postgresql (FR-163)." >&2; exit 1; }

  # FR-478: the auth host is the api image with TEVRIN_HOST=auth, public on localhost:8081 (LoadBalancer), stateless
  # (no volume, no envFrom app-secrets), probed on /health/*, and given its issuer and certificates (FR-468, FR-469).
  AUTH_DEPLOY="$(doc_of Deployment auth <<<"$RENDERED")"
  AUTH_SVC="$(doc_of Service auth <<<"$RENDERED")"
  AUTH_CONFIG="$(doc_of ConfigMap auth-config <<<"$RENDERED")"
  [[ -n "$AUTH_DEPLOY" && -n "$AUTH_SVC" && -n "$AUTH_CONFIG" ]] \
    || { echo "ERROR: $overlay needs the Deployment and Service 'auth' and the ConfigMap 'auth-config' (FR-478)." >&2; exit 1; }
  for kv in 'type: LoadBalancer' 'port: 8081'; do
    grep -qF "$kv" <<<"$AUTH_SVC" || { echo "ERROR: $overlay auth Service is missing '$kv' (FR-478)." >&2; exit 1; }
  done
  for kv in 'image: tevrin-api:' 'name: auth-config' 'runAsUser: 1654' 'runAsNonRoot: true' 'readOnlyRootFilesystem: true' \
            'key: ConnectionStrings__Tevrin'; do
    grep -qF "$kv" <<<"$AUTH_DEPLOY" || { echo "ERROR: $overlay auth Deployment is missing '$kv' (FR-478)." >&2; exit 1; }
  done
  grep -A3 -E '^ +readinessProbe:' <<<"$AUTH_DEPLOY" | grep -qF 'path: /health/ready' \
    || { echo "ERROR: $overlay auth Deployment: readinessProbe must probe /health/ready (FR-478)." >&2; exit 1; }
  # The certificates come from the auth-secrets Secret (envFrom), and only there; api's app-secrets isn't envFrom here.
  grep -qE '^ +name: auth-secrets(-[a-z0-9]+)?$' <<<"$AUTH_DEPLOY" \
    || { echo "ERROR: $overlay auth Deployment must read the Secret auth-secrets (FR-469)." >&2; exit 1; }
  if grep -qE 'persistentVolumeClaim' <<<"$AUTH_DEPLOY" || grep -A2 -E '^ +- secretRef:' <<<"$AUTH_DEPLOY" | grep -qE 'name: app-secrets'; then
    echo "ERROR: $overlay auth Deployment must have no volume claim and no envFrom app-secrets (stateless; api's secrets stay on api)." >&2
    exit 1
  fi
  for kv in 'TEVRIN_HOST: auth' 'Auth__Issuer: http://localhost:8081/' 'Auth__ConsumerAudience: http://localhost:8082/' \
            'Auth__AllowLoopbackHttp: "true"'; do
    grep -qF "$kv" <<<"$AUTH_CONFIG" || { echo "ERROR: $overlay auth-config is missing '$kv' (FR-478, §9.5)." >&2; exit 1; }
  done
  if grep -qE '^  TEVRIN_HOST:' <<<"$APP_CONFIG"; then
    echo "ERROR: $overlay app-config must not set TEVRIN_HOST (api runs with it unset; FR-478)." >&2
    exit 1
  fi
  # The private keys never reach api: not by env/secretKeyRef or envFrom auth-secrets in its Deployment, and not through
  # envFrom app-secrets (the rendered app-secrets Secret must hold no Auth__*Certificates key).
  API_DEPLOY="$(doc_of Deployment api <<<"$RENDERED")"
  APP_SECRET="$(secret_of app-secrets <<<"$RENDERED")"
  [[ -n "$API_DEPLOY" && -n "$APP_SECRET" ]] || { echo "ERROR: $overlay has no Deployment 'api' or Secret 'app-secrets'." >&2; exit 1; }
  if grep -qE 'Auth__[A-Za-z]+Certificates|auth-secrets' <<<"$API_DEPLOY" \
     || grep -qE '^  Auth__[A-Za-z]+Certificates' <<<"$APP_SECRET"; then
    echo "ERROR: $overlay: api can see the auth certificates (Auth__*Certificates in its env, envFrom auth-secrets, or app-secrets). They belong to auth-secrets, read by auth only." >&2
    exit 1
  fi

  # FR-531, FR-535, FR-540: the web sign-in client, on both hosts. auth: the redirect and post-logout URIs on the web
  # Service (localhost:8080), App__PublicBaseUrl, and the shared secret by key from app-secrets. api: the issuer, exactly
  # auth's; the metadata address on the auth Service with the http allowances; the same secret (envFrom app-secrets).
  for kv in 'Auth__WebClient__RedirectUris__0: http://localhost:8080/api/auth/oidc/callback' \
            'Auth__WebClient__PostLogoutRedirectUris__0: http://localhost:8080/' 'App__PublicBaseUrl: http://localhost:8080'; do
    grep -qF "$kv" <<<"$AUTH_CONFIG" || { echo "ERROR: $overlay auth-config is missing '$kv' (FR-531, FR-540)." >&2; exit 1; }
  done
  grep -qF 'key: Auth__WebClient__ClientSecret' <<<"$AUTH_DEPLOY" \
    || { echo "ERROR: $overlay auth Deployment must read Auth__WebClient__ClientSecret from app-secrets (FR-531, FR-540)." >&2; exit 1; }
  grep -qE '^  Auth__WebClient__ClientSecret:' <<<"$APP_SECRET" \
    || { echo "ERROR: $overlay app-secrets has no Auth__WebClient__ClientSecret (secrets.env.example; FR-540)." >&2; exit 1; }
  grep -A2 -E '^ +- secretRef:' <<<"$API_DEPLOY" | grep -qE 'name: app-secrets' \
    || { echo "ERROR: $overlay api Deployment must envFrom app-secrets (the web client secret, FR-535)." >&2; exit 1; }
  for kv in 'Auth__Issuer: http://localhost:8081/' 'Auth__MetadataAddress: http://auth:8081/.well-known/openid-configuration' \
            'Auth__AllowLoopbackHttp: "true"' 'Auth__AllowHttpMetadata: "true"'; do
    grep -qF "$kv" <<<"$APP_CONFIG" || { echo "ERROR: $overlay app-config (api) is missing '$kv' (FR-535, FR-540, D-1.0.0-63)." >&2; exit 1; }
  done
  [[ "$(grep -E '^  Auth__Issuer:' <<<"$APP_CONFIG")" == "$(grep -E '^  Auth__Issuer:' <<<"$AUTH_CONFIG")" ]] \
    || { echo "ERROR: $overlay: Auth__Issuer differs between app-config (api) and auth-config (FR-535)." >&2; exit 1; }
  # FR-538: password sign-in moved to auth; api's old limits must not come back.
  if grep -qE 'Auth__RateLimits__(Login|Register)PerMinute' <<<"$RENDERED"; then
    echo "ERROR: $overlay still sets Auth__RateLimits__LoginPerMinute/RegisterPerMinute (removed with /api/auth/login, FR-538)." >&2
    exit 1
  fi

  # FR-539, D-1.0.0-76: the test-only sign-in seam. The E2E variant runs api as Development with Testing__SignInSeam=true
  # (overlays/local-e2e/api-e2e.yaml); the normal deploy never sets the flag (api would refuse to start with it in
  # Production anyway) and keeps api in Production.
  if [[ "$overlay" == overlays/local-e2e ]]; then
    for kv in 'name: Testing__SignInSeam' 'value: Development'; do
      grep -qF "$kv" <<<"$API_DEPLOY" || { echo "ERROR: $overlay api Deployment is missing '$kv' (FR-539: Development with the sign-in seam)." >&2; exit 1; }
    done
    grep -A1 -F 'name: Testing__SignInSeam' <<<"$API_DEPLOY" | grep -qF 'value: "true"' \
      || { echo "ERROR: $overlay api Deployment must set Testing__SignInSeam to \"true\" (FR-539)." >&2; exit 1; }
    if grep -qF 'Testing__SignInSeam' <<<"$AUTH_DEPLOY$(doc_of Deployment consumer-api <<<"$RENDERED")$WEB_DEPLOY$APP_CONFIG"; then
      echo "ERROR: $overlay: Testing__SignInSeam belongs to the api Deployment only (FR-539)." >&2
      exit 1
    fi
  elif grep -qE 'Testing__SignInSeam|value: Development' <<<"$RENDERED"; then
    echo "ERROR: $overlay (normal deploy) must not set Testing__SignInSeam or run anything as Development (FR-539, D-1.0.0-76)." >&2
    exit 1
  fi

  # FR-501: the consumer API is the api image with TEVRIN_HOST=consumer, public on localhost:8082 (LoadBalancer),
  # stateless (no volume, no envFrom app-secrets or auth-secrets), probed on /health/*, with the auth host's issuer and
  # audience and its JWKS fetched from the auth Service (FR-489, §9.5).
  CONSUMER_DEPLOY="$(doc_of Deployment consumer-api <<<"$RENDERED")"
  CONSUMER_SVC="$(doc_of Service consumer-api <<<"$RENDERED")"
  CONSUMER_CONFIG="$(doc_of ConfigMap consumer-config <<<"$RENDERED")"
  [[ -n "$CONSUMER_DEPLOY" && -n "$CONSUMER_SVC" && -n "$CONSUMER_CONFIG" ]] \
    || { echo "ERROR: $overlay needs the Deployment and Service 'consumer-api' and the ConfigMap 'consumer-config' (FR-501)." >&2; exit 1; }
  for kv in 'type: LoadBalancer' 'port: 8082'; do
    grep -qF "$kv" <<<"$CONSUMER_SVC" || { echo "ERROR: $overlay consumer-api Service is missing '$kv' (FR-501)." >&2; exit 1; }
  done
  for kv in 'image: tevrin-api:' 'name: consumer-config' 'runAsUser: 1654' 'runAsNonRoot: true' 'readOnlyRootFilesystem: true' \
            'key: ConnectionStrings__Tevrin' 'automountServiceAccountToken: false'; do
    grep -qF "$kv" <<<"$CONSUMER_DEPLOY" || { echo "ERROR: $overlay consumer-api Deployment is missing '$kv' (FR-501)." >&2; exit 1; }
  done
  for probe in startupProbe:/health/live readinessProbe:/health/ready livenessProbe:/health/live; do
    grep -A3 -E "^ +${probe%%:*}:" <<<"$CONSUMER_DEPLOY" | grep -qF "path: ${probe#*:}" \
      || { echo "ERROR: $overlay consumer-api Deployment: ${probe%%:*} must probe ${probe#*:} (FR-501)." >&2; exit 1; }
  done
  if grep -qE 'persistentVolumeClaim|auth-secrets|Auth__[A-Za-z]+Certificates' <<<"$CONSUMER_DEPLOY" \
     || grep -A2 -E '^ +- secretRef:' <<<"$CONSUMER_DEPLOY" | grep -qE 'name: app-secrets'; then
    echo "ERROR: $overlay consumer-api Deployment must have no volume claim, no auth-secrets and no envFrom app-secrets (stateless; FR-502)." >&2
    exit 1
  fi
  for kv in 'TEVRIN_HOST: consumer' 'Auth__Issuer: http://localhost:8081/' 'Auth__ConsumerAudience: http://localhost:8082/' \
            'Auth__MetadataAddress: http://auth:8081/.well-known/openid-configuration' \
            'Auth__AllowLoopbackHttp: "true"' 'Auth__AllowHttpMetadata: "true"'; do
    grep -qF "$kv" <<<"$CONSUMER_CONFIG" || { echo "ERROR: $overlay consumer-config is missing '$kv' (FR-489, §9.5)." >&2; exit 1; }
  done
  # The consumer API's issuer and audience are the auth host's, character for character (tokens are refused otherwise).
  for key in Auth__Issuer Auth__ConsumerAudience; do
    [[ "$(grep -E "^  $key:" <<<"$CONSUMER_CONFIG")" == "$(grep -E "^  $key:" <<<"$AUTH_CONFIG")" ]] \
      || { echo "ERROR: $overlay: $key differs between consumer-config and auth-config (FR-489)." >&2; exit 1; }
  done

  if command -v kubeconform >/dev/null 2>&1; then
    kubeconform -strict -summary -ignore-missing-schemas <<<"$RENDERED"
  fi
done
echo "Manifests OK."
