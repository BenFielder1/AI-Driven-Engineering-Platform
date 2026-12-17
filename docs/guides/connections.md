---
title: Connections and sign-in
parent: Guides
nav_order: 7
---

# Connections and sign-in

Each user keeps their own connections under **Settings, Connections**: Git hosts (GitHub, GitLab, Bitbucket), LLM provider keys, issue trackers and deployment platforms. Tevrin checks a token when you add it, stores it encrypted and never shows it again.

Since 1.1.0 the account pages live under **Settings** (`/settings`), with their own navigation: **Profile** (name, picture, email and its verification, commit credit), **Security** (change or set your password on the sign-in service, link GitHub), **Appearance** (theme, run timeline detail and time zone, saved to your account so they follow you between browsers), **Connections** and **API tokens**. The old addresses `/account`, `/connections` and `/account/connections` redirect to `/settings/profile` and `/settings/connections` and keep their query and hash. The Connections page shows five cards: LLM providers, Source control (GitHub, GitLab and Bitbucket as rows), Deployment platforms, Databases and Issue trackers.

Since 1.0.0 you sign in on the Tevrin auth host, not on the web app. **Sign in** and **Get started** in the app take you to its pages, where you use an email and password, or a "Continue with ..." button for each Git host that is set up. You can add GitHub sign-in with an OAuth App (below), or with the GitHub App, which is recommended: see [GitHub App](github-app.md). The first account created becomes Admin. See [Auth host](../operations/auth-host.md) for how the pages work.

| Connection | Guide |
| --- | --- |
| GitHub | [GitHub App](github-app.md) |
| GitLab | [GitLab](gitlab.md) |
| Bitbucket Cloud | [Bitbucket](bitbucket.md) |
| LLM providers | [LLM providers](llm-providers.md) |
| Jira, Linear, GitHub Issues, GitLab Issues | [Issue trackers](issue-trackers.md) |
| Vercel, Netlify, Cloudflare, Render, Railway, Supabase | [Deployments and databases](deployments-and-databases.md) |

## GitHub sign-in with an OAuth App

1. GitHub, Settings, Developer settings, OAuth Apps, New OAuth App.
2. Homepage URL: `http://localhost:8080` (Kubernetes) or `http://localhost:3000` (dev loop).
3. Authorization callback URL: `<homepage>/api/auth/github/callback`. The code builds the callback from the host the browser used, so it must match exactly:
   - Kubernetes: `http://localhost:8080/api/auth/github/callback`
   - Dev loop: `http://localhost:3000/api/auth/github/callback` (open the app through the Next.js URL, not 5080)
   If your OAuth App takes only one callback URL, create one app per host.
4. Generate a client secret. Scopes requested: `read:user`, `user:email`.
5. Set `GitHub:OAuth:ClientId` and `GitHub:OAuth:ClientSecret` (dev: user-secrets; k8s: `GitHub__OAuth__ClientId` and `GitHub__OAuth__ClientSecret` in `secrets.env`, then re-run `deploy-local.sh`).

If either value is unset, the "Continue with GitHub" button is hidden and `/api/auth/github*` returns 404. Email and password sign-in still works. A Git-host sign-in that fails redirects to `/login?error=SIGN_IN_FAILED`, which shows a message and a **Try again** button. Linking GitHub while you are signed in, from Settings → Security or Connections, keeps its own error codes (`GITHUB_AUTH_FAILED` with a `reason`). A GitHub email that matches an existing unlinked account is not linked silently: the auth host asks for that account's password first, then links GitHub.
