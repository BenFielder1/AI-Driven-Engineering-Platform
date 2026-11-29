---
title: Upgrading to 0.9.0
parent: Operations
nav_order: 8
---

# Upgrading to 0.9.0

0.9.0 stops reading the old `aide` names that 0.8.0 still accepted (SPEC FR-368, FR-371). Read this before you deploy.

## What stops working

| What | What to do |
| --- | --- |
| `aide_pat_` API tokens | Create new tokens under Account, then API tokens. Revoke the old ones. |
| Sign-ins from before 0.8.0 (the `aide.auth` cookie) | Sign in again. |
| `ConnectionStrings__Aide`, `AIDE_DATA_DIR`, `AIDE_IMPORT_ROOT`, `AIDE_E2E` | Rename them to `ConnectionStrings__Tevrin`, `TEVRIN_DATA_DIR`, `TEVRIN_IMPORT_ROOT` and `TEVRIN_E2E` before you deploy. |
| Webhook receivers that verify `X-AIDE-*` headers | Verify `X-Tevrin-Signature` and `X-Tevrin-Delivery` instead. |
| Approval links emailed before 0.8.0 | They no longer open. They expired after 72 hours anyway. Ask for a new link. |
| `aide_merges` in API requests | Send `tevrin_merges`. The API returns 400 otherwise. |
| Browser preferences saved before 0.8.0 (theme, sidebar) | Set them once more. |

### Check config before you deploy

If one of the old config names is set and its new name is not, the API refuses to start. It logs one line naming both names. This stops a missed rename from quietly losing the database.

1. Check both Railway environments, `preview` and `production`, for the old names.
2. Check `deploy/k8s/overlays/local/secrets.env` on any local cluster.
3. Rename each one, as in [Rename to Tevrin](rename-to-tevrin.md).

## What keeps working

- Stored plans and stack profiles, including their `aide-plan` and `aide-stack-profile` blocks.
- Step trailers in commits made before 0.8.0.
- Audit records, including the old system actor.
- Vercel and Railway preview state from before 0.8.0.
