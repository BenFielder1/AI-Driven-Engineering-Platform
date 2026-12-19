---
title: Operations
nav_order: 5
has_children: true
permalink: /operations/
---

# Operations

How to run Tevrin yourself and keep it healthy.

| Page | Covers |
| --- | --- |
| [Local Kubernetes](local-kubernetes.md) | Run the full app on Docker Desktop, logs, teardown and troubleshooting |
| [Railway](railway.md) | The `preview` and `production` deploys and the one-time setup |
| [PostgreSQL 17 to 18 upgrade](postgres-18-upgrade.md) | Move local data to the new major version |
| [CI and the commit gate](ci.md) | What CI checks, and how changes reach `main` |
| [Releases](releases.md) | Version numbers, tags, GitHub releases and the production deploy they start |
| [Upgrading to 0.9.0](upgrading-to-0.9.0.md) | What stops working when the old product names are removed, and what to do |
| [Upgrading to 1.0.0](upgrading-to-1.0.0.md) | Before you upgrade: everyone signs in once more, `auth` goes live first, build projects move to `/build`, the new variables and the breaking changes |
| [Upgrading to 1.1.0](upgrading-to-1.1.0.md) | What each 1.1.0 pull request changes, and how to roll back PR 4's move of Build project state onto pipeline runs |
| [Pipeline definitions](pipeline-definitions.md) | Definition pinning, the readiness check and the run backfill |
| [Market data](market-data.md) | Alpaca keys for the market research desk, and the Polymarket base URL |
| [Auth certificates](auth-certificates.md) | The auth host's signing and encryption certificates: create, set on Railway, rotate |
| [Auth host](auth-host.md) | The auth host: web sign-in, the `tevrin-web` client and its secret, tokens for apps, keys, health and limits |
| [Consumer host](consumer-host.md) | The `/v1` API host for apps: settings, turning it on, the smoke test and troubleshooting |
