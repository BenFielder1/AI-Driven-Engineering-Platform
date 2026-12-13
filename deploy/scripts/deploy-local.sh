#!/usr/bin/env bash
# Build the images, apply the local overlay, run migrations, roll out and smoke-test.
# Target: Docker Desktop Kubernetes (context docker-desktop) only. App: http://localhost:8080, auth host (FR-478):
# http://localhost:8081 (same image as api, TEVRIN_HOST=auth), consumer API (FR-501): http://localhost:8082
# (TEVRIN_HOST=consumer). Both run the api image, so the tevrin-api tag pinned below pins them too.
# Idempotent: safe to re-run. Never deletes data (PVCs, namespace).
# Stops before changing anything if the database volume still holds PostgreSQL 17 data (FR-164; see README.md).
#
# Sign-in (FR-540): the web app signs in only through auth (http://localhost:8081/account/signin) as the OIDC client
# tevrin-web; its secret is generated into secrets.env (Auth__WebClient__ClientSecret).
#
# Usage: deploy-local.sh [--e2e]
#   (default)  overlays/local: Vercel deployments, no Local import (normal use).
#   --e2e      overlays/local-e2e (the only switch): Deployments__Provider=Fake + Databases__Provider=Fake + Deployments__AllowFake=true,
#              Trackers__Provider=Fake (SPEC 0.5.0 §9), Git__Local__ImportRoot=/data/import, Llm__DefaultProvider=fake, api as
#              Development with the test-only sign-in seam (Testing__SignInSeam=true, FR-539), and seeds the Local import repo
#              /data/import/existing-app (tags v0.1.0, v0.2.0). For the Playwright suites (SPEC §8). Re-run without
#              --e2e to switch back; the seeded repo stays on the data volume (harmless, import is off).
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

TIMEOUT="${DEPLOY_TIMEOUT:-180}"
E2E=0
# --e2e is the only switch: a stray TEVRIN_E2E (or the pre-0.8.0 name AIDE_E2E) in the environment must never turn a
# plain deploy into an E2E one.
[[ -n "${TEVRIN_E2E:-}${AIDE_E2E:-}" ]] && TEVRIN_E2E_SET=1 || TEVRIN_E2E_SET=0
for arg in "$@"; do
  case "$arg" in
    --e2e) E2E=1 ;;
    -h|--help) sed -n '2,18p' "$0"; exit 0 ;;
    *) die "Unknown argument: $arg (see --help)" ;;
  esac
done
if [[ $TEVRIN_E2E_SET -eq 1 && $E2E -eq 0 ]]; then
  die "TEVRIN_E2E (or AIDE_E2E) is set but is not a switch. Pass --e2e for an E2E deploy, or unset it for a normal deploy."
fi
if [[ $E2E -eq 1 ]]; then MODE=e2e; OVERLAY_REF="../overlays/local-e2e"; else MODE=normal; OVERLAY_REF="../overlays/local"; fi

# ---------------------------------------------------------------------------
step "Checking Docker and the '$CTX' context"
docker info >/dev/null 2>&1 || die "Docker is not running. Start Docker Desktop."
require_context
RUNTIME="$($K get nodes -o jsonpath='{.items[0].status.nodeInfo.containerRuntimeVersion}')"
info "node runtime: $RUNTIME"
# FR-327: before 0.8.0 the app ran in namespace 'aide'. It is never touched or deleted here; its data stays put.
if $K -n aide get service web >/dev/null 2>&1; then
  # Its web LoadBalancer holds localhost:8080, so the new one would stay pending and the smoke test would reach 0.7.0.
  die "The pre-0.8.0 namespace 'aide' still serves web on localhost:8080, so '$NS' can't take the port.
       Stop it and free the port (its database volume and data are kept):
         kubectl --context $CTX -n aide scale deploy --all --replicas=0
         kubectl --context $CTX -n aide scale statefulset --all --replicas=0
         kubectl --context $CTX -n aide delete service web
       Then run this script again. See docs/operations/rename-to-tevrin.md (Local Docker Desktop)."
fi
if $K get namespace aide >/dev/null 2>&1; then
  warn "The pre-0.8.0 namespace 'aide' still exists. This deploy uses '$NS' (a new, empty database) and leaves 'aide' alone.
       Once you've checked you no longer need its data, remove it with: kubectl --context $CTX delete namespace aide"
fi

# ---------------------------------------------------------------------------
step "Checking the database volume's PostgreSQL version"
check_db_data_version

# ---------------------------------------------------------------------------
step "Checking $SECRETS_FILE"
rand_hex() { # $1 = bytes
  if command -v openssl >/dev/null 2>&1; then openssl rand -hex "$1"
  else head -c "$1" /dev/urandom | od -An -tx1 | tr -d ' \n'; fi
}
if [[ ! -f "$SECRETS_FILE" ]]; then
  [[ -f "$SECRETS_EXAMPLE" ]] || die "Missing $SECRETS_EXAMPLE"
  # PostgreSQL reads POSTGRES_PASSWORD only when it first initialises its volume. A new random password
  # would not match an existing database, so never generate one while the DB volume exists.
  if $K -n "$NS" get pvc data-db-0 >/dev/null 2>&1; then
    die "$SECRETS_FILE is missing but the database volume (PVC $NS/data-db-0) already exists and uses the old password.
       Restore your previous secrets.env, or run ./deploy/scripts/teardown-local.sh --wipe-data (deletes ALL data) first."
  fi
  db_password="$(rand_hex 24)"
  signing_key="$(rand_hex 32)"
  web_client_secret="$(rand_hex 32)"
  # Hex values are safe in sed replacements and connection strings.
  sed -e "s|^POSTGRES_PASSWORD=.*|POSTGRES_PASSWORD=${db_password}|" \
      -e "s|^ConnectionStrings__Tevrin=.*|ConnectionStrings__Tevrin=Host=db;Port=5432;Database=tevrin;Username=tevrin;Password=${db_password}|" \
      -e "s|^Approvals__SigningKey=.*|Approvals__SigningKey=${signing_key}|" \
      -e "s|^Auth__WebClient__ClientSecret=.*|Auth__WebClient__ClientSecret=${web_client_secret}|" \
      "$SECRETS_EXAMPLE" > "$SECRETS_FILE"
  unset db_password signing_key web_client_secret
  info "Created $SECRETS_FILE (git-ignored) from the example."
  info "Generated: POSTGRES_PASSWORD, ConnectionStrings__Tevrin (matching password), Approvals__SigningKey, Auth__WebClient__ClientSecret."
  info "Optional keys (LLM, GitHub OAuth, SMTP) are blank or commented out; edit the file and re-run to set them."
else
  info "Using existing $SECRETS_FILE"
fi
if grep -q $'\r' "$SECRETS_FILE"; then
  die "$SECRETS_FILE has Windows (CRLF) line endings; values would contain a stray CR. Convert it to LF and re-run."
fi
# FR-327: a pre-0.8.0 secrets.env names the key ConnectionStrings__Aide and points at database/user 'aide'. The
# '$NS' namespace starts a new database 'tevrin' (user 'tevrin'), so stop with the fix rather than rewrite values.
if grep -qE '^ConnectionStrings__Aide=' "$SECRETS_FILE" && ! grep -qE '^ConnectionStrings__Tevrin=.+' "$SECRETS_FILE"; then
  die "$SECRETS_FILE uses the pre-0.8.0 key ConnectionStrings__Aide. Rename it to ConnectionStrings__Tevrin and set
       Database=tevrin;Username=tevrin in it (keep Password equal to POSTGRES_PASSWORD), then re-run."
fi
for key in POSTGRES_PASSWORD ConnectionStrings__Tevrin; do
  grep -qE "^${key}=.+" "$SECRETS_FILE" || die "$SECRETS_FILE: $key is missing or empty."
done
grep -qE '^POSTGRES_PASSWORD=change-me$' "$SECRETS_FILE" \
  && die "$SECRETS_FILE still contains the 'change-me' POSTGRES_PASSWORD placeholder. Set a real value (it must match the password in ConnectionStrings__Tevrin and, if the DB volume exists, the database's current password)."

# FR-48: Approvals__SigningKey must be >= 32 characters (after trimming). Replace a missing, 'change-me' or too-short
# key with a random one; every other line of the file is kept byte-for-byte. Values are never printed.
signing_key_value="$(sed -n 's/^Approvals__SigningKey=//p' "$SECRETS_FILE" | tail -n 1 | tr -d '[:space:]')"
if [[ "$signing_key_value" == "change-me" || ${#signing_key_value} -lt 32 ]]; then
  new_key="$(rand_hex 32)"
  tmp="$(mktemp "$SECRETS_FILE.XXXXXX")"
  if grep -q '^Approvals__SigningKey=' "$SECRETS_FILE"; then
    sed -e "s|^Approvals__SigningKey=.*|Approvals__SigningKey=${new_key}|" "$SECRETS_FILE" > "$tmp"
  else
    { cat "$SECRETS_FILE"; [[ -z "$(tail -c 1 "$SECRETS_FILE")" ]] || echo; echo "Approvals__SigningKey=${new_key}"; } > "$tmp"
  fi
  mv -f "$tmp" "$SECRETS_FILE"
  unset new_key tmp
  info "Generated a new Approvals__SigningKey (was missing, a placeholder or shorter than 32 characters)."
fi
unset signing_key_value

# FR-531, FR-535, FR-540: the tevrin-web client secret, shared by api (envFrom app-secrets) and auth (by key). Both run as
# Production here and refuse to start without it. Same rule as the signing key: a missing, 'change-me' or shorter than
# 32-character value is replaced with a random one; every other line is kept byte-for-byte. Never printed.
web_secret_value="$(sed -n 's/^Auth__WebClient__ClientSecret=//p' "$SECRETS_FILE" | tail -n 1 | tr -d '[:space:]')"
if [[ "$web_secret_value" == "change-me" || ${#web_secret_value} -lt 32 ]]; then
  new_secret="$(rand_hex 32)"
  tmp="$(mktemp "$SECRETS_FILE.XXXXXX")"
  if grep -q '^Auth__WebClient__ClientSecret=' "$SECRETS_FILE"; then
    sed -e "s|^Auth__WebClient__ClientSecret=.*|Auth__WebClient__ClientSecret=${new_secret}|" "$SECRETS_FILE" > "$tmp"
  else
    { cat "$SECRETS_FILE"; [[ -z "$(tail -c 1 "$SECRETS_FILE")" ]] || echo; echo "Auth__WebClient__ClientSecret=${new_secret}"; } > "$tmp"
  fi
  mv -f "$tmp" "$SECRETS_FILE"
  unset new_secret tmp
  info "Generated a new Auth__WebClient__ClientSecret (was missing, a placeholder or shorter than 32 characters)."
fi
unset web_secret_value
# Required after generation: a failed rewrite must stop here, not as a crash-looping api or auth pod.
for key in Approvals__SigningKey Auth__WebClient__ClientSecret; do
  grep -qE "^${key}=.+" "$SECRETS_FILE" || die "$SECRETS_FILE: $key is missing or empty."
done

# FR-469 / FR-478: the auth host runs in Production here, so it needs a signing and an encryption certificate (base64
# PFX + password). They live in their own git-ignored file, $AUTH_SECRETS_FILE (Secret auth-secrets, read by the auth
# pod only, never by api). Create it from the example if missing, then generate a self-signed local pair with openssl
# for a kind whose Pfx or Password is missing, blank or 'change-me'; a set pair is kept byte-for-byte. Values are never
# printed. Local only: never reuse them on Railway.
if [[ ! -f "$AUTH_SECRETS_FILE" ]]; then
  [[ -f "$AUTH_SECRETS_EXAMPLE" ]] || die "Missing $AUTH_SECRETS_EXAMPLE"
  cp "$AUTH_SECRETS_EXAMPLE" "$AUTH_SECRETS_FILE"
  info "Created $AUTH_SECRETS_FILE (git-ignored) from the example."
fi
git check-ignore -q "$AUTH_SECRETS_FILE" || die "$AUTH_SECRETS_FILE is not git-ignored. Refusing to continue."
if grep -q $'\r' "$AUTH_SECRETS_FILE"; then die "$AUTH_SECRETS_FILE has Windows (CRLF) line endings. Convert it to LF and re-run."; fi
# The certificates must not reach the api pod (it reads all of app-secrets): refuse them in secrets.env.
if grep -qE '^Auth__[A-Za-z]+Certificates__' "$SECRETS_FILE"; then
  die "$SECRETS_FILE contains Auth__*Certificates__* lines, which would expose the auth host's private keys to api.
       Move them to $AUTH_SECRETS_FILE (or delete them: a new local pair is generated there) and re-run."
fi
# set_secret KEY VALUE: replace KEY's line in the auth secrets file, or append it.
set_secret() {
  local tmp
  tmp="$(mktemp "$AUTH_SECRETS_FILE.XXXXXX")"
  if grep -q "^$1=" "$AUTH_SECRETS_FILE"; then
    awk -v key="$1" -v value="$2" 'index($0, key "=") == 1 { print key "=" value; next } { print }' "$AUTH_SECRETS_FILE" > "$tmp"
  else
    { cat "$AUTH_SECRETS_FILE"; [[ -z "$(tail -c 1 "$AUTH_SECRETS_FILE")" ]] || echo; echo "$1=$2"; } > "$tmp"
  fi
  mv -f "$tmp" "$AUTH_SECRETS_FILE"
}
secret_value() { sed -n "s/^$1=//p" "$AUTH_SECRETS_FILE" | tail -n 1 | tr -d '[:space:]'; }
for kind in Signing:digitalSignature Encryption:keyEncipherment; do
  name="${kind%%:*}"; usage="${kind#*:}"
  pfx="$(secret_value "Auth__${name}Certificates__0__Pfx")"
  pw="$(secret_value "Auth__${name}Certificates__0__Password")"
  if [[ -n "$pfx" && "$pfx" != change-me && -n "$pw" && "$pw" != change-me ]]; then continue; fi
  command -v openssl >/dev/null 2>&1 \
    || die "openssl is needed to create the local auth $name certificate (Auth__${name}Certificates__0__*). Install it, or set the values yourself (docs/operations/auth-certificates.md)."
  certdir="$(mktemp -d)"
  pw="$(rand_hex 24)"
  # RSA 2048, 2 years. keyUsage matches the role (OpenIddict checks it). AES PFX encryption loads on every .NET
  # platform (OpenSSL 1.1's default RC2/3DES PFX may not).
  openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes -subj "/CN=Tevrin local auth ${name,,}" \
    -addext "keyUsage=critical,$usage" -keyout "$certdir/key.pem" -out "$certdir/cert.pem" 2>/dev/null \
    || { rm -rf -- "$certdir"; die "openssl could not create the local auth $name certificate."; }
  openssl pkcs12 -export -inkey "$certdir/key.pem" -in "$certdir/cert.pem" -out "$certdir/cert.pfx" \
    -keypbe AES-256-CBC -certpbe AES-256-CBC -macalg sha256 -passout "pass:$pw" \
    || { rm -rf -- "$certdir"; die "openssl could not export the local auth $name certificate as PFX."; }
  set_secret "Auth__${name}Certificates__0__Pfx" "$(base64 < "$certdir/cert.pfx" | tr -d '\r\n')"
  set_secret "Auth__${name}Certificates__0__Password" "$pw"
  rm -rf -- "$certdir"
  info "Generated a local auth ${name,,} certificate (Auth__${name}Certificates__0__Pfx and __Password)."
done
unset kind name usage pfx pw certdir

# Non-string options with a blank value (KEY=) bind an empty string and fail config binding/validation at startup.
# Comment such lines out so the backend default applies (only blank lines are changed; set values are kept).
BLANK_UNSAFE_KEYS='Smtp__Port|Smtp__EnableSsl|Smtp__Timeout|Smtp__From|App__PublicBaseUrl'
if grep -qE "^(${BLANK_UNSAFE_KEYS})=[[:space:]]*$" "$SECRETS_FILE"; then
  tmp="$(mktemp "$SECRETS_FILE.XXXXXX")"
  sed -E "s/^((${BLANK_UNSAFE_KEYS})=[[:space:]]*)$/# \1  (blank: commented out by deploy-local.sh, default applies)/" "$SECRETS_FILE" > "$tmp"
  mv -f "$tmp" "$SECRETS_FILE"
  unset tmp
  warn "Commented out blank non-string keys in $SECRETS_FILE (backend defaults apply). Set a value to override."
fi
# Pre-phase-3 key names bind to nothing (the backend reads Llm:Providers:<Name>:ApiKey). Warn, never rewrite values.
if grep -qE '^Llm__(Anthropic|OpenAI)__ApiKey=' "$SECRETS_FILE"; then
  warn "$SECRETS_FILE uses old LLM key names (Llm__Anthropic__ApiKey / Llm__OpenAI__ApiKey), which the API ignores.
       Rename them to Llm__Providers__Anthropic__ApiKey / Llm__Providers__OpenAI__ApiKey (see secrets.env.example)."
fi
git check-ignore -q "$SECRETS_FILE" || die "$SECRETS_FILE is not git-ignored. Refusing to continue."

# ---------------------------------------------------------------------------
step "Building images"
SHA="$(git rev-parse --short HEAD 2>/dev/null || echo nogit)"
if [[ -n "$(git status --porcelain 2>/dev/null)" ]]; then TAG="${SHA}-dirty"; else TAG="$SHA"; fi
API_IMAGE="tevrin-api:$TAG"
WEB_IMAGE="tevrin-web:$TAG"
info "tag: $TAG"
docker build -f backend/Dockerfile -t "$API_IMAGE" backend
docker build -f frontend/Dockerfile -t "$WEB_IMAGE" frontend

# Docker Desktop's default (kubeadm) cluster uses Docker's image store (runtime docker://): nothing to do.
# The kind provisioner runs containerd nodes as containers: load the images into each node.
if [[ "$RUNTIME" != docker://* ]]; then
  step "Loading images into kind nodes (runtime $RUNTIME)"
  mapfile -t NODES < <(docker ps --format '{{.Names}}' | grep -E '^desktop-(control-plane|worker)' || true)
  [[ ${#NODES[@]} -gt 0 ]] || die "Cluster does not share Docker's image store and no kind node containers were found. See README (Local Kubernetes)."
  for node in "${NODES[@]}"; do
    for img in "$API_IMAGE" "$WEB_IMAGE"; do
      info "$img -> $node"
      docker save "$img" | docker exec -i "$node" ctr -n k8s.io images import --all-platforms - >/dev/null
    done
  done
fi

# ---------------------------------------------------------------------------
step "Writing image tags to $GENERATED_DIR (mode: $MODE)"
mkdir -p "$GENERATED_DIR"
cat > "$GENERATED_DIR/kustomization.yaml" <<EOF
# GENERATED by deploy/scripts/deploy-local.sh — do not edit, git-ignored. Mode: $MODE
apiVersion: kustomize.config.k8s.io/v1beta1
kind: Kustomization
resources:
  - $OVERLAY_REF
images:
  - name: tevrin-api
    newTag: "$TAG"
  - name: tevrin-web
    newTag: "$TAG"
EOF

# Images currently deployed, to decide whether a restart is needed (same tag = rebuilt image, no spec change).
PREV_API_IMAGE="$($K -n "$NS" get deploy api -o jsonpath='{.spec.template.spec.containers[0].image}' 2>/dev/null || true)"
PREV_AUTH_IMAGE="$($K -n "$NS" get deploy auth -o jsonpath='{.spec.template.spec.containers[0].image}' 2>/dev/null || true)"
PREV_CONSUMER_IMAGE="$($K -n "$NS" get deploy consumer-api -o jsonpath='{.spec.template.spec.containers[0].image}' 2>/dev/null || true)"
PREV_WEB_IMAGE="$($K -n "$NS" get deploy web -o jsonpath='{.spec.template.spec.containers[0].image}' 2>/dev/null || true)"

# ---------------------------------------------------------------------------
# Two passes, split by the label tevrin.deploy/stage=app (api, auth, consumer-api and web Deployments/Services):
#   1. everything else (namespace, config, secret, PVCs, db, db-migrate Job) -> wait for migrations
#   2. api, auth, consumer-api and web, only after the Job succeeded. A failed migration leaves the running ones untouched.
RENDERED="$GENERATED_DIR/rendered.yaml"
kubectl kustomize "$GENERATED_DIR" > "$RENDERED"
[[ -s "$RENDERED" ]] || die "Rendered manifests are empty."

step "Applying infrastructure + migration Job (pass 1)"
# Jobs are immutable; remove the previous migration Job so this deploy's runs.
$K -n "$NS" delete job db-migrate --ignore-not-found --wait=true >/dev/null 2>&1 || true
$K apply -f "$RENDERED" -l 'tevrin.deploy/stage!=app'

step "Waiting for the database"
$K -n "$NS" rollout status statefulset/db --timeout="${TIMEOUT}s"

# ---------------------------------------------------------------------------
step "Running migrations (job/db-migrate)"
deadline=$(( $(date +%s) + TIMEOUT ))
while :; do
  succeeded="$($K -n "$NS" get job db-migrate -o jsonpath='{.status.succeeded}' 2>/dev/null || true)"
  failed_cond="$($K -n "$NS" get job db-migrate -o jsonpath='{.status.conditions[?(@.type=="Failed")].status}' 2>/dev/null || true)"
  if [[ "${succeeded:-0}" -ge 1 ]]; then info "migrations applied"; break; fi
  if [[ "$failed_cond" == "True" || $(date +%s) -ge $deadline ]]; then
    echo "--- job/db-migrate logs ---" >&2
    $K -n "$NS" logs job/db-migrate --all-containers --tail=200 >&2 || true
    echo "--- describe job/db-migrate ---" >&2
    $K -n "$NS" describe job db-migrate >&2 || true
    die "Migration Job failed or timed out. api/web were NOT updated (still running the previous version)."
  fi
  sleep 3
done
$K -n "$NS" logs job/db-migrate -c migrate --tail=20 || true

# ---------------------------------------------------------------------------
step "Applying api, auth, consumer-api and web (pass 2) and rolling out"
$K apply -f "$RENDERED" -l 'tevrin.deploy/stage=app'
[[ "$PREV_API_IMAGE" == "$API_IMAGE" ]] && { info "api tag unchanged; restarting to pick up the rebuilt image"; $K -n "$NS" rollout restart deploy/api; }
# auth runs the api image (FR-478).
[[ "$PREV_AUTH_IMAGE" == "$API_IMAGE" ]] && { info "auth tag unchanged; restarting to pick up the rebuilt image"; $K -n "$NS" rollout restart deploy/auth; }
# consumer-api runs the api image too (FR-501).
[[ "$PREV_CONSUMER_IMAGE" == "$API_IMAGE" ]] && { info "consumer-api tag unchanged; restarting to pick up the rebuilt image"; $K -n "$NS" rollout restart deploy/consumer-api; }
[[ "$PREV_WEB_IMAGE" == "$WEB_IMAGE" ]] && { info "web tag unchanged; restarting to pick up the rebuilt image"; $K -n "$NS" rollout restart deploy/web; }
for d in api auth consumer-api web; do
  if ! $K -n "$NS" rollout status "deploy/$d" --timeout="${TIMEOUT}s"; then
    echo "--- deploy/$d logs ---" >&2
    $K -n "$NS" logs "deploy/$d" --tail=100 >&2 || true
    echo "--- pods ---" >&2
    $K -n "$NS" get pods -o wide >&2 || true
    echo "--- recent events ---" >&2
    $K -n "$NS" get events --sort-by=.lastTimestamp | tail -n 20 >&2 || true
    die "Rollout of $d failed."
  fi
done

$K -n "$NS" get pods,svc

# ---------------------------------------------------------------------------
step "Smoke test"
"$REPO_ROOT/deploy/scripts/smoke.sh"

if [[ $E2E -eq 1 ]]; then
  "$REPO_ROOT/deploy/scripts/seed-e2e-repo.sh"
  step "Checking E2E config on the api"
  # FR-539: the E2E api runs as Development (overlays/local-e2e/api-e2e.yaml) with the test-only sign-in seam on, which
  # the Playwright specs sign in through. An empty body is a 400 when the seam is mapped and a 404 when it isn't (the
  # normal overlay). Nothing is signed in or created.
  seam_status="$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 -X POST -H 'Content-Type: application/json' \
    --data '{}' "http://localhost:$APP_PORT/api/testing/sign-in" || true)"
  if [[ "$seam_status" == 404 || "$seam_status" == 000 ]]; then
    warn "POST /api/testing/sign-in answered ${seam_status}: the sign-in seam isn't mapped, so the Playwright specs can't sign in. Check api-e2e.yaml (ASPNETCORE_ENVIRONMENT=Development, Testing__SignInSeam=true)."
  else
    info "the test-only sign-in seam is mapped (POST /api/testing/sign-in -> $seam_status)"
  fi
  unset seam_status
fi

step "Deployed $TAG ($MODE mode) -> http://localhost:$APP_PORT (auth: http://localhost:$AUTH_PORT, consumer API: http://localhost:$CONSUMER_PORT)"
if [[ $E2E -eq 1 ]]; then
  info "E2E mode: Fake deployments + Fake trackers + Fake LLM default, Local import root /data/import (existing-app), api as Development with the sign-in seam. Run without --e2e to switch back."
fi
# DEP-2: the overlay sets Seed__Enabled=true. The api logs the generated admin password ONCE (Warning) when it
# first creates admin@aide.local; later restarts don't log it again (the account is never reset).
info "Seed admin: admin@aide.local (demo project: 'Demo: Todo API'). Its generated password is logged once, on first start:"
info "  kubectl --context $CTX -n $NS logs deploy/api | grep -i 'Seeded admin'"
info "  (only the pod that created the account has it; after a container restart add --previous; after a redeploy it is gone)"
