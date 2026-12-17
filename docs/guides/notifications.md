---
title: Notifications
parent: Guides
nav_order: 15
---

# Notifications

## Your notification rules

**Settings → Notifications** (`/settings/notifications`) lists every event, grouped as Waiting for you, Runs, Releases
and deployments, Connections and account, and Security. For each event you choose:

- **In app:** on or off. Security notices (password changed, new app connected, app registration changed) are always
  on, in the app and by email.
- **Email:** Off, Immediately or Daily digest. By default, events waiting for you and connection problems are sent
  immediately; for runs and releases, failures are sent immediately and the rest go in the digest. The digest goes out
  once a day at 08:00 in your time zone (Settings → Appearance), and only when you have unread notices. Because it lists
  unread in-app notices, an event in the digest must also be on in the app.

Email needs SMTP on the instance and a verified address. Without them, the page says what's missing and keeps your
email choices for later, and turning an in-app notice off also turns off its digest email. Events that ask for a
decision (approve, reject, answer, merge) are marked **Owners only** (or **Contributors and Owners only**, where
Contributors can act too): they reach only the members who can act on them. You're never told about your own actions. Choices you muted in 1.0.0 are
kept as "off". **Reset to defaults** works per group or for the whole table; nothing changes until you save.

## Personal channels

Below the rules, add personal channels (email, Slack, Microsoft Teams or webhook), up to the instance's limit (5 by
default; the page shows how many you have and the limit). Each gets the events you pick,
from every project you belong to. Addresses follow the same checks as project channels: Slack and Teams incoming-webhook
URLs are stored encrypted and shown only by their host, and a webhook needs a signing secret. **Send a test** sends one
message straight away (at most 5 tests a minute). One event never reaches the same address twice: if a project channel posts
to the same address, you get one message.

## Project channels and instance settings

- **Email:** set `Smtp__Host` plus `Smtp__Username`, `Smtp__Password`, and optionally `Smtp__Port`, `Smtp__From`, `Smtp__EnableSsl`, `Smtp__Timeout` (at most 60 seconds). Without a host, email deliveries are marked skipped and a warning is logged.
- **Approval links:** `Approvals__SigningKey` must be at least 32 characters. `deploy-local.sh` generates it, and replaces a missing, `change-me` or short value. Changing it invalidates links already sent. Without it, notifications link to the project page only.
- **Links in messages:** `App__PublicBaseUrl` is set to `http://localhost:8080` for Kubernetes.
- **Slack, Teams, webhook:** configured per project by its Owners (the project's Settings, Notifications tab; Settings → Notifications links to each project you own), or as personal channels. Webhook URLs are stored encrypted. Targets must be public https hosts. For a receiver on your own machine, set `Notifications__AllowPrivateTargets=true`. Use it for local testing only.
- **Webhook receivers:** a webhook channel needs a signing secret. Each POST has these headers: `X-Tevrin-Signature: sha256=<lowercase hex>` (HMAC-SHA256 of the raw body keyed with the secret), `X-Tevrin-Timestamp`, `X-Tevrin-Delivery`, `X-Tevrin-Event` and `Idempotency-Key`. Since 0.9.0 only `X-Tevrin-*` headers are sent; the pre-0.9.0 copies under the old product prefix are gone, so receivers must verify `X-Tevrin-*`. Recompute the HMAC over the raw bytes, compare in constant time, and reject old timestamps.
- **0.2.0 types:** release awaiting merge and deployment failed (Owners), preview ready (members), connection invalid (the connection's owner only, in-app and account email), LLM binding cleared (Owners). Channels opt in to the new events.
- **0.4.0 types (Owners):** Git binding cleared, database provisioning failed, database expiring (7 days before a Render free database expires, or when Supabase pauses a project), migration failed, deployment target needs attention. A channel subscribed to `deployment_failed` also receives `migration_failed`.
- **Retries:** 5 attempts per channel with 1 min, 5 min, 30 min, 2 h backoff. A channel that succeeded is not re-sent.
