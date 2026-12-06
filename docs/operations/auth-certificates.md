---
title: Auth certificates
parent: Operations
nav_order: 11
---

# Auth certificates

The auth host (`auth`, 1.0.0) signs access tokens with an RSA certificate and holds a second one for encryption. Both
come from configuration as a base64 PFX and its password (FR-469):

| Variable | What |
| --- | --- |
| `Auth__SigningCertificates__0__Pfx`, `Auth__SigningCertificates__0__Password` | Signs access tokens (JWT, `at+jwt`). Its public key is in `/.well-known/jwks` |
| `Auth__EncryptionCertificates__0__Pfx`, `Auth__EncryptionCertificates__0__Password` | OpenIddict's encryption credential. Access tokens themselves are signed, not encrypted |
| `…Certificates__1__…` | A second certificate, listed during a rotation |

Where they come from:

- **Railway (`preview`, `production`):** Ben makes two certificates per environment and sets them on the `auth` service
  only, as secrets. Each environment gets its own pair. In Production, `auth` refuses to start without them, with one log
  line naming the missing setting (for example `Auth:SigningCertificates`).
- **Docker Desktop Kubernetes:** the cluster runs in Production too. `deploy-local.sh` generates a local pair into
  `deploy/k8s/overlays/local/auth-secrets.env` (git-ignored; Secret `auth-secrets`, read by the auth pod only, never by
  `api`) when the four values are blank. To make new ones, blank the four lines and run it again. The cluster serves
  auth over plain HTTP on localhost, so its overlay also sets `Auth__AllowLoopbackHttp=true` (local only).
- **Dev loop and E2E:** ephemeral keys, no certificates. Tokens stop validating when the process restarts.

Never commit a PFX, a password or the base64 text, and never reuse the local pair on Railway.

## Create a pair

Bash with OpenSSL 1.1.1 or newer (Git Bash on Windows works). This makes both certificates in a private temporary
folder: RSA 2048, valid for two years, with the key usage each role needs (OpenIddict checks it).

```bash
export MSYS_NO_PATHCONV=1          # Git Bash only: keeps -subj "/CN=…" from being read as a path
umask 077
dir="$(mktemp -d)"
for kind in signing:digitalSignature encryption:keyEncipherment; do
  name="${kind%%:*}"; usage="${kind#*:}"
  openssl rand -hex 24 > "$dir/$name.password"
  openssl req -x509 -newkey rsa:2048 -sha256 -days 730 -nodes \
    -subj "/CN=Tevrin auth $name ($(date +%Y-%m))" -addext "keyUsage=critical,$usage" \
    -keyout "$dir/$name.key" -out "$dir/$name.crt"
  openssl pkcs12 -export -inkey "$dir/$name.key" -in "$dir/$name.crt" -out "$dir/$name.pfx" \
    -keypbe AES-256-CBC -certpbe AES-256-CBC -macalg sha256 -passout "file:$dir/$name.password"
  openssl x509 -in "$dir/$name.crt" -noout -subject -enddate
done
echo "$dir"
```

Keep the PFX files and passwords in your password manager if you want a copy; the variables in Railway are the only
place the app reads them from. Note each certificate's end date (the `notAfter` line) in your calendar, a month earlier,
for the next rotation.

## Set them on Railway

The `auth` service must exist first: it is created by `TEVRIN_AUTH_ENABLED=true railway config apply`
([`deploy/railway/README.md`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/deploy/railway/README.md),
step 8, "Turn on the auth service": create the service, set these variables, add the domain, then set `AUTH_ENABLED`).
With `$dir` from above and the environment (`preview` or `production`) in `$env`. `--stdin` keeps every value out of
argv and shell history; `--skip-deploys` waits for the next deploy.

```bash
env=preview
for name in Signing Encryption; do
  lower="$(echo "$name" | tr '[:upper:]' '[:lower:]')"
  base64 < "$dir/$lower.pfx" | tr -d '\r\n' \
    | railway variable set "Auth__${name}Certificates__0__Pfx" --stdin --service auth --environment "$env" --skip-deploys
  tr -d '\r\n' < "$dir/$lower.password" \
    | railway variable set "Auth__${name}Certificates__0__Password" --stdin --service auth --environment "$env" --skip-deploys
done
rm -rf -- "$dir"
```

The names are already in `variables.ignore` in [`.railway/railway.ts`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/.railway/railway.ts),
so `railway config plan` leaves them alone. `Auth__Issuer` and `Auth__ConsumerAudience` are required too (auth exits
at start-up without them). Then add the domain, set `AUTH_ENABLED=true` and deploy (README step 8). The deploy's smoke test checks the discovery document and that the JWKS has a key.

## Rotate a certificate

Several certificates may be listed (FR-469). Every listed signing certificate is published in the JWKS, so tokens
signed with any of them validate. OpenIddict signs with the currently valid certificate that expires last, so a new
certificate signs from the deploy that adds it. Access tokens live 30 minutes, and the consumer API refetches the JWKS
when it sees an unknown key id (FR-489).

Planned rotation, per environment:

1. Create a new pair (above).
2. Set it as index `1`, keeping index `0`: `Auth__SigningCertificates__1__Pfx` and `__Password` (and the encryption
   pair as `Auth__EncryptionCertificates__1__…`, if it is rotating too). Use the loop above with `__1__` in the names.
3. Deploy `auth` (Actions → Deploy → Run workflow), and check `GET https://<auth domain>/.well-known/jwks` lists two
   keys.
4. Wait at least an hour (tokens from the old certificate expire after 30 minutes).
5. Copy the new values into index `0`, delete the index `1` variables
   (`railway variable delete Auth__SigningCertificates__1__Pfx --service auth --environment <env>`, and the others),
   and deploy again. The JWKS lists one key.

Index `2` and up aren't in `variables.ignore`: add the names to `operatorSetAuthVariables` in `railway.ts` before using
them, or the next plan deletes them.

**A leaked key:** replace index `0` with a new pair at once and remove the old one (no overlap). Every token it signed
stops validating at the next JWKS refresh; apps simply request new tokens with their client credentials.

**An expired certificate:** OpenIddict won't sign with it, so rotate before the end date. If both listed certificates
have expired, `auth` can't issue tokens.

## Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `auth` crashes at start-up, the log names `Auth:SigningCertificates` or `Auth:EncryptionCertificates` | The variable is missing, not base64, or the password is wrong. Set both values again with `--stdin` |
| The log mentions key usage | The certificate lacks `digitalSignature` (signing) or `keyEncipherment` (encryption). Make it with the commands above |
| A PFX made elsewhere won't load | Export it again with AES encryption (`-keypbe AES-256-CBC -certpbe AES-256-CBC -macalg sha256`); older RC2/3DES PFX files may not load on Linux |
| The consumer API rejects new tokens after a rotation | It hasn't refetched the JWKS: check it can reach the auth host, then restart it |
