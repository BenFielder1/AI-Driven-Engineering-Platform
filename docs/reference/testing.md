---
title: Testing
parent: Reference
nav_order: 4
---

# Testing

| Suite | Command | Notes |
| --- | --- | --- |
| Backend unit + integration | `cd backend && dotnet test` | Integration tests use Testcontainers, so Docker must run |
| Frontend unit | `cd frontend && npm test` | Vitest, Testing Library, MSW |
| E2E | `cd frontend && npm run test:e2e` | Playwright. Needs `auth` running (see below). Default `BASE_URL` is `http://localhost:3000`; its `webServer` starts `npm run dev` unless `BASE_URL` is set |
| E2E on Kubernetes | `BASE_URL=http://localhost:8080 npm run test:e2e` | Needs a deployed app |
| One browser | `npx playwright test --project=chromium` | Projects: `chromium`, `firefox`, `webkit`, `msedge` (only if Edge is installed or `E2E_MSEDGE=1`), `a11y-setup`, `a11y` |
| Cross-browser | `BASE_URL=http://localhost:8080 npx playwright test --project=firefox --workers=1` | Also `webkit`, `msedge`. Runs the smoke, auth, lifecycle and permissions specs. Use `--workers=1`: registrations are limited to 5 per minute per IP |
| Accessibility | `npx playwright test --project=a11y` | axe, both themes. Admin pages need `E2E_ADMIN_EMAIL` and `E2E_ADMIN_PASSWORD`, otherwise that scan is skipped |
| Performance (0.1.0) | `node scripts/perf/nfr-perf.mjs` | Targets `http://localhost:8080`; set `BASE_URL` to change. Creates a perf user and 50 projects in that database |
| Performance (0.2.0) | `node scripts/perf/nfr-perf2.mjs` | Project list, execution runs and review cycles p95. Same target and the same side effect: it writes a perf user and projects |
| Build benchmark (1.1.0) | `node scripts/perf/build-benchmark/run.mjs` | **Costs money** on the provider you name. Measures a fixed 12-step plan on 1.0.0 and 1.1.0; read `scripts/perf/build-benchmark/README.md` first. Leaves one project per run |

First time: `cd frontend && npx playwright install`. For the dev loop, the API and database must already run. E2E uses the Fake provider and Local Git, so it needs no keys.

## Version-specific E2E settings

The `flows` specs (`versions`, `import`, `preset`) need E2E settings. On Kubernetes, deploy with `./deploy/scripts/deploy-local.sh --e2e` first. In the dev loop, start the API with `Deployments__Provider=Fake`, `Deployments__AllowFake=true`, `Llm__DefaultProvider=fake` and `Git__Local__ImportRoot` pointing at a seeded repo (`scripts/ci/seed-e2e-repo-local.sh <dir>` creates `existing-app`; set `TEVRIN_IMPORT_ROOT` to the same folder for the specs). Registrations are limited to 5 per minute per IP. The specs wait for it.

## Regenerate generated files

```bash
cd backend && dotnet build src/Tevrin.Api      # writes backend/openapi/api.json
cd frontend && npm run gen:api               # writes src/api/generated/
```

Commit both generated outputs. There is no generated route tree: Next.js discovers routes from `src/app/`.

## The full gate

CI runs the gate on every push to `main` and `build/**` and on pull requests. See [CI and the commit gate](../operations/ci.md) for the command and the rules around it.

## Sign-in in tests (1.0.0)

The web app signs in only through the auth host, so tests that need a signed-in user run `auth` too.

| Suite | How sign-in works |
| --- | --- |
| Integration tests | Run the `api` and `auth` factories on one database, and drive the browser flow with clients that keep cookies. They cover registration, sign-in and sign-out, a returning session, `prompt=create`, a wrong password and lockout, a tampered `state`, a reused code, a wrong `redirect_uri`, a missing PKCE verifier, a developer app trying the code flow, the first account becoming Admin, and every sign-in ticket case. Other integration tests sign in through the seam below (`ApiSession`) |
| E2E | CI's E2E job starts `auth` on port 5081 next to `api` and the web server. Specs sign in through the seam. One spec registers, signs in and signs out through the `auth` pages, and axe scans `/account/signin` and `/account/register` |
| Local E2E | `BASE_URL=http://localhost:8080` against `deploy-local.sh --e2e`, which runs `auth` on `localhost:8081` |

**The sign-in seam.** `POST /api/testing/sign-in` signs a test user in without the auth pages. It exists only in the `Testing` environment, or in Development when `Testing__SignInSeam=true` (the E2E mode). `api` exits at start-up if that flag is on in any other environment, so it can't reach a real deployment. The route isn't in `api.json`. Never set the flag outside tests.

For a dev-loop E2E run, start `api` with `Testing__SignInSeam=true` as well as the E2E settings above, and start `auth` (`dotnet run --project backend/src/Tevrin.Auth`).
