# Build progress (1.1.0)

Spec: [`SPEC.md`](SPEC.md) (1.1.0; 0.1.0–1.0.0 in `docs/`) · Stack: `STACK.md` · Branch: `build/tevrin-1.1.0-foundations` (PR 1: M118–M120, from `main` 865ae875, merged in #106), then `build/tevrin-1.1.0-settings-ui` (PR 2: M121–M123, from `main` 6f773e56, merged in #107), then `build/tevrin-1.1.0-models` (PR 3: M124–M126, from `main` f6764df1, merged in #109), then `build/tevrin-1.1.0-state-store` (PR 4: M127–M128, from `main` ae0c7367, merged in #110), then `build/tevrin-1.1.0-packs` (PR 5: M129–M131, from `main` 60f8702c) · Started: 2026-12-16 · Base: 865ae875

1.1.0 ships as ten build PRs and a release PR (SPEC §12). Each PR has its own branch from `main` after the previous one merges.

**Gate:** GitHub Actions CI on the pushed head commit, after a static `stack-reviewer` pass (CLAUDE.md "Commit gate").
Agents never run the full gate, Docker, Testcontainers or E2E locally.

**Invariant for PR 1:** no behaviour change (FR-582). `openapi/api.json` and `openapi/consumer-api.json` are unchanged; definition hashes, characterisation snapshots and golden files are unedited; and the baseline migration gives the same schema as the 1.0.0 migrations (FR-578).

## Environment
- Windows 11, Git Bash and PowerShell; .NET SDK 10.0.402; Node 24.14.1; `gh` signed in as BenFielder1.
- No local Docker, Testcontainers or Playwright (CLAUDE.md "Commit gate"). CI is the gate.
- Agents are denied edits to the snapshots, golden prompts and generated contract and client files (`.claude/settings.json`).

## Requirements
| ID | Summary | Spec § | Layer(s) | Phase | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- |
| FR-576 | Start 1.1.0 | 3.1 | docs + backend + frontend | M118 | done | aa8d014c + 9d414cc8, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49877854074) |
| FR-577 | One baseline migration | 3.1 | data | M119 | done | ee11697c + a9bc22ea, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49877854074) |
| FR-578 | Proof of the baseline | 3.1 | data + CI | M119 | done | ee11697c + a9bc22ea, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49877854074) |
| FR-579 | One packs project | 3.1 | backend | M120 | done | 0fc87253, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49882441047) |
| FR-580 | One packs test project | 3.1 | backend + CI | M120 | done | 0fc87253, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49882441047) |
| FR-581 | The SDLC pack joins the SDLC code | 3.1 | backend | M120 | done | 0fc87253, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49882441047) |
| FR-582 | Proof of no behaviour change | 3.1 | backend + CI | M120 | done | 0fc87253, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49882441047) |
| FR-583 | Softer shapes | 3.2 | frontend + backend | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-584 | Collapsible app navigation | 3.2 | frontend | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-585 | Marketing navigation | 3.2 | frontend | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-586 | Settings area | 3.2 | frontend | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-587 | Profile | 3.2 | backend + frontend | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-588 | Password | 3.2 | backend + frontend | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-589 | Profile picture | 3.2 | backend + frontend + data | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-590 | Appearance and preferences | 3.2 | backend + frontend + data | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-591 | Notification rules | 3.2 | backend + frontend + data | M123 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-592 | Personal channels | 3.2 | backend + frontend + data | M123 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-593 | Connections page | 3.2 | frontend | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-594 | One icon set | 3.2 | frontend | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-595 | System role hidden | 3.2 | frontend | M122 | done | d1b72e4e, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889) |
| FR-596 | No Ollama on the marketing site | 3.2 | frontend + docs | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-597 | UI skill | 3.2 | docs | M121 | done | c87cf1b2, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850) |
| FR-598 | Provider layer | 3.3 | backend | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-599 | OpenAI on the Responses API | 3.3 | backend | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-600 | Gemini | 3.3 | backend | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-601 | Grok, Mistral and OpenRouter | 3.3 | backend | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-602 | Model catalog | 3.3 | backend | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-603 | Keeping models current | 3.3 | backend + frontend + CI | M124 | done | 94462941, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808) |
| FR-604 | Prompt caching | 3.3 | backend | M125 | done | 96192f85, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50383552901) |
| FR-605 | Usage and cost | 3.3 | backend + frontend + data | M125 | done | 96192f85, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50383552901) |
| FR-606 | One default | 3.3 | backend + data | M126 | done | ff1a1bcb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423) |
| FR-607 | A model per Build agent, from any provider | 3.3 | backend + frontend + data | M126 | done | ff1a1bcb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423) |
| FR-608 | Engine project LLM settings | 3.3 | frontend + backend | M126 | done | ff1a1bcb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423) |
| FR-609 | A model per pack agent | 3.3 | backend + frontend + data | M126 | done | ff1a1bcb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423) |
| FR-610 | Checked before a run starts | 3.3 | backend + frontend | M126 | done | ff1a1bcb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423) |
| FR-611 | One set of gate routes | 3.4 | backend + frontend | M127 | done | c2c2d2eb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50524249004) |
| FR-612 | One set of run routes | 3.4 | backend + frontend | M127 | done | c2c2d2eb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50524249004) |
| FR-613 | Gate reminders for every gate | 3.4 | backend | M127 | done | c2c2d2eb, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50524249004) |
| FR-614 | The pipeline run is the only state | 3.4 | backend + data | M128 | done | c0c0104c, efb6e38d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50538890544) |
| FR-615 | Removing the columns safely | 3.4 | data | M128 | done | c0c0104c, efb6e38d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50538890544) |
| FR-616 | What is left is named | 3.4 | backend | M128 | done | c0c0104c, efb6e38d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50538890544) |
| FR-617 | Proof | 3.4 | backend + CI | M128 | done | c0c0104c, efb6e38d, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50538890544) |
| FR-618 | Template rules | 3.5 | backend + frontend | M129 | done | 695cf1f1, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50628117213) |
| FR-619 | Rule additions | 3.5 | backend + frontend | M129 | done | 695cf1f1, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50628117213) |
| FR-620 | Fetch and compute in one stage | 3.5 | backend | M129 | done | 695cf1f1, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50628117213) |
| FR-621 | Convert the official packs | 3.5 | backend | M130 | done | 46bb83c9, de0a2b4f, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50778040506) |
| FR-622 | Built-ins | 3.5 | backend + frontend | M130, M131 | in progress | backend de0a2b4f, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50778040506); the builder's locked part comes in M131 |
| FR-623 | Official packs in the pack format | 3.5 | backend | M130 | done | 9ec6231a, 1457e5f9, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50778040506) |
| FR-624 | Edit an official pack in your project | 3.5 | backend + frontend + data | M131 | todo | |
| FR-625 | Copies can't be published | 3.5 | backend + frontend | M131 | todo | |
| FR-626 | Pack page for every pack | 3.5 | backend + frontend | M131 | todo | |
| FR-627 | Old runs still finish | 3.5 | backend | M130 | done | 46bb83c9, de0a2b4f, [CI](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50778040506) |
| FR-628 | Step packs | 3.6 | backend | M132 | todo | |
| FR-629 | Read more on demand | 3.6 | backend | M132 | todo | |
| FR-630 | Edits are tool calls | 3.6 | backend | M132 | todo | |
| FR-631 | Higher, visible limits | 3.6 | backend + frontend | M132 | todo | |
| FR-632 | Carry on instead of starting again | 3.6 | backend + data | M132 | todo | |
| FR-633 | Retries keep the work | 3.6 | backend | M132 | todo | |
| FR-634 | Trim old tool results | 3.6 | backend | M132 | todo | |
| FR-635 | Plans made for small steps | 3.6 | backend + frontend | M133 | todo | |
| FR-636 | Parallel steps (off by default) | 3.6 | backend + frontend + data | M133 | todo | |
| FR-637 | Joining parallel work | 3.6 | backend | M133 | todo | |
| FR-638 | Seeing it | 3.6 | backend + frontend | M133 | todo | |
| FR-639 | Measure it | 3.6 | docs + backend | M132 | todo | |
| FR-640 | Re-recording, kept apart | 3.6 | backend + CI | M132 | todo | |
| FR-641 | Recommend a stack | 3.6 | frontend + backend | M134 | todo | |
| FR-642 | The Stack Advisor | 3.6 | backend | M134 | todo | |
| FR-643 | It knows your connections | 3.6 | backend | M134 | todo | |
| FR-644 | Agree before continuing | 3.6 | backend + frontend | M134 | todo | |
| FR-645 | Same path as inference | 3.6 | backend | M134 | todo | |
| FR-646 | Facts on runs and gates | 3.7 | backend + frontend | M135 | todo | |
| FR-647 | A true Why panel | 3.7 | backend + frontend + data | M135 | todo | |
| FR-648 | Role data | 3.7 | backend + frontend | M135 | todo | |
| FR-649 | Retry a failed run | 3.7 | backend + frontend | M135 | todo | |
| FR-650 | Run again with the same inputs | 3.7 | backend + frontend | M135 | todo | |
| FR-651 | Everything waiting on you | 3.7 | backend + frontend | M135 | todo | |
| FR-652 | Approval dial | 3.7 | backend + frontend + data | M136 | todo | |
| FR-653 | Run budgets | 3.7 | backend + frontend + data | M136 | todo | |
| FR-654 | Pause and resume | 3.7 | backend + frontend + data | M136 | todo | |
| FR-655 | Take over | 3.7 | backend + frontend | M136 | todo | |
| FR-656 | Build gates know their stage | 3.7 | backend + frontend | M136 | todo | |
| FR-657 | MCP servers in a pack | 3.8 | backend + frontend + data | M137 | todo | |
| FR-658 | Choosing and pinning tools | 3.8 | backend + frontend + data | M137 | todo | |
| FR-659 | Calling MCP tools | 3.8 | backend | M137 | todo | |
| FR-660 | No outside code | 3.8 | backend | M137 | todo | |
| FR-661 | In the builder | 3.8 | frontend + backend | M137 | todo | |
| FR-662 | Reuse policy | 3.8 | backend + frontend + data | M138 | todo | |
| FR-663 | Use a marketplace pack in an engine project | 3.8 | backend + frontend + data | M138 | todo | |
| FR-664 | Editing it | 3.8 | backend + frontend | M138 | todo | |
| FR-665 | Publishing changes | 3.8 | backend + frontend + data | M138 | todo | |
| FR-666 | Publisher profile | 3.8 | backend + frontend + data | M139 | todo | |
| FR-667 | Publisher page | 3.8 | backend + frontend | M139 | todo | |
| FR-668 | Reports and admin actions | 3.8 | backend + frontend + data | M139 | todo | |
| FR-669 | Sign in with Tevrin | 3.9 | backend + frontend + data | M140 | todo | |
| FR-670 | Consent | 3.9 | backend | M140 | todo | |
| FR-671 | Refresh tokens | 3.9 | backend + data | M140 | todo | |
| FR-672 | Connected apps | 3.9 | backend + frontend | M140 | todo | |
| FR-673 | Manage a registration (RFC 7592) | 3.9 | backend + data | M141 | todo | |
| FR-674 | Key-pair authentication (`private_key_jwt`) | 3.9 | backend + frontend + data | M141 | todo | |
| FR-675 | Discovery and hardening | 3.9 | backend | M140 | todo | |
| FR-676 | The integration skill | 3.10 | docs | M142 | todo | |
| FR-677 | Where to get it | 3.10 | docs + frontend + CI | M142 | todo | |
| FR-678 | Tevrin MCP server: docs | 3.10 | backend + deploy | M142 | todo | |
| FR-679 | Tevrin MCP server: account | 3.10 | backend | M142 | todo | |
| FR-680 | Signing in a coding agent | 3.10 | backend + deploy | M142 | todo | |
| FR-681 | Copy setup prompt | 3.10 | frontend | M142 | todo | |
| FR-682 | Link a Build project to an app | 3.10 | backend + frontend + data | M143 | todo | |
| FR-683 | Workflow contract | 3.10 | backend | M143 | todo | |
| FR-684 | Build uses it | 3.10 | backend | M143 | todo | |
| FR-685 | Credentials on the host | 3.10 | backend + frontend | M143 | todo | |
| FR-686 | When the workflow changes | 3.10 | backend + frontend | M143 | todo | |
| FR-687 | Docs with each PR | 3.11 | docs | M144 | todo | |
| FR-688 | Marketing site | 3.11 | frontend | M144 | todo | |
| FR-689 | Upgrading to 1.1.0 | 3.11 | docs | M144 | todo | |
| FR-690 | Release 1.1.0 | 3.11 | docs + deploy | M145 | todo | |

## Phases
**PR 1: Foundations** (`build/tevrin-1.1.0-foundations`)
- [x] M118 Start 1.1.0 — FR-576 — aa8d014c. Reviewed: 0 Critical, 0 Major, 2 Minor (test names without FR576; the changelog links to a history page that comes with the release PR) — the first fixed, the second under Manual checks. CI failed on aa8d014c: the leftover-name check scanned the agent skills merged in #105 for the first time, and the FR498_D64 webhook test held a session advisory lock on a pooled connection. Fixed in 9d414cc8. CI green on a9bc22ea, together with M119: [run 49877854074](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49877854074)
- [x] M119 Baseline migration — FR-577, FR-578 — ee11697c. 104 migration files became `20261212115240_Baseline` (id `20261212115240_M109SignInTickets`), and the CI job `migration-baseline` compares it with the 1.0.0 tag. Reviewed: 1 Critical (`job` context in a job-level env), 1 Major (the check would apply later migrations), 2 Minor (a stale comment; NOT NULL names ignored too widely) — all fixed before the commit. CI on ee11697c failed: dotnet ef needed a build first, and the test migration lacked its `[Migration]` id. Fixed in a9bc22ea. CI green on a9bc22ea: [run 49877854074](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49877854074). Not run locally: PostgreSQL, so the schema comparison ran first on CI
- [x] M120 One packs project — FR-579–FR-582 — 0fc87253. Seven projects became `Tevrin.Packs` (folders `Packs/<id>/`) plus `Tevrin.Domain/Sdlc/`, and five test projects became `Tevrin.Packs.Tests` (363 tests: the 336 existing ones unchanged, plus 27 new). Resources moved byte for byte, and both contracts are unchanged. Reviewed: 0 Critical, 0 Major, 2 Minor (a binding with no folder was skipped silently; a stale comment) — fixed. CI green on 0fc87253: [run 49882441047](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/49882441047)

**PR 2: Settings and look** (`build/tevrin-1.1.0-settings-ui`)
- [x] M121 Shape, navigation and icons — FR-583–FR-585, FR-594, FR-596, FR-597 — c87cf1b2. Radius scale 6/8/10/14/18 in the app, `auth.css` and the marketing site; collapsible sidebar groups (`tevrin.nav` cookie, D-1.1.0-24); marketing header panels; one provider icon set in `src/components/brand-icons` (neutral icons for OpenAI, Slack and Teams); Ollama off the marketing pages; `.claude/skills/tevrin-app-ui`. Reviewed: 0 Critical, 1 Major (two `aria-current="page"` links in engine projects), 3 Minor (in-page links marked current, leftover pills, shadows on page surfaces) — all fixed. A follow-up pass also fixed the E2E header test, the stepper (now `aria-current="step"`) and three separately drawn logos. CI green on c87cf1b2: [run 50016563850](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50016563850)
- [x] M122 Settings area — FR-586–FR-590, FR-593, FR-595 — e577f529 (it also carries M123's backend, since the two share the migrations, snapshot and contract). Backend review: 3 Critical (two tests still expected Git-host avatars, a Cache-Control assertion, the client not regenerated), 1 Major (a 4096 px PNG decodes to about 128 MB with no limit), 4 Minor — fixed. Frontend review: 1 Major (the time zone didn't re-render dates), 6 Minor — fixed (the missing Notifications entry belongs to M123). CI on e577f529 failed 5 integration tests: two PR 1 baseline tests assumed no later migration, a non-multipart avatar upload got the framework's 415, two order or reference comparisons. Fixed in 3a10c8ff and f5024037. CI green on d1b72e4e: [run 50054453889](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889)
- [x] M123 Notifications — FR-591, FR-592 — backend in e577f529. Backend review: 3 Major (API tokens could edit rules, personal channels scoped to recipients, no membership check at send time), 6 Minor — fixed (D-1.1.0-27). Frontend d1b72e4e: /settings/notifications, personal channels, the mute list off Profile. Frontend review: 0 Critical, 2 Major (in-app couldn't be turned off on digest rows when email isn't set up; two sidebar links named "Notifications", now "Notification settings"), 6 Minor (focus, live error, server limit in copy, a stale list after a test, `Object.hasOwn`, more than 100 projects) — fixed. CI green on d1b72e4e: [run 50054453889](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50054453889)
**PR 3: Models** (`build/tevrin-1.1.0-models`)
- [x] M124 Providers and catalog — FR-598–FR-603 — 94462941. §4.133 re-checked at each provider's pages on 2026-12-17 (6fa70307, D-1.1.0-28): every price matched; added cache writes, max output, OpenAI's 922K input and long-prompt rates, retirement dates, corrected older entries. Adapters for six hosted providers (OpenAI on the Responses API), one contract suite on recorded responses, the catalog, `GET /api/me/connections/llm/{id}/models`, migration M124LlmProviders, a searchable model picker with retirement badges, the weekly `model-catalog.yml` drift check. Backend review: 0 Critical, 2 Major (an OpenRouter-only user got a project with no model; a bad Grok key wasn't recognised), 6 Minor (out-of-picker defaults, non-chat models listed, output limits not read from providers, two catalog tier gaps, key fragments in drift issues) — fixed. Frontend review: 0 Critical, 1 Major (the active option wasn't scrolled into view), 5 Minor — fixed. CI on 94462941 failed two integration tests that still expected three providers; fixed in 17f254f1. CI green on 17f254f1: [run 50131975808](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50131975808)
- [x] M125 Caching and cost — FR-604, FR-605 — 96192f85. Requests laid out under §4.134 (byte-stable prefix, Anthropic markers, OpenAI developer message, OpenAI/Grok cache key; golden prompts unchanged); runs store uncached, cached, cache-write and output tokens and the cost from the catalog price on the run's date; OpenRouter uses each answer's cost, Ollama and Fake cost 0, unknown prices show "Cost unknown"; migration M125RunUsage; the split and cache share on run pages, the run header, the admin run log and the prompt comparison. Backend review: 0 Critical, 1 Major (every OpenRouter run was "cost unknown"), 5 Minor (Ollama unknown, $0 for unknown on admin and the hub event, an always-null field on the consumer API, migration Down default, no end-to-end test) — fixed. Frontend review: 0 Critical, 0 Major, 4 Minor (wording and rounding) — fixed. CI green on 96192f85: [run 50383552901](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50383552901)
- [x] M126 A model per agent — FR-606–FR-610 — ff1a1bcb. One project default; per-agent provider and model in Build settings and the wizard; engine project settings with a connection per other provider; the pack agent LLM field (1.0.0 hashes unchanged); 409 PROVIDER_NOT_CONFIGURED / MODEL_UNAVAILABLE on every start, gate decision, advance, retry and input, with one shared refusal message; migration M126AgentModels; retired per-agent model variables removed from deploy config (still ignored by Railway's drift check). Backend review: 0 Critical, 1 Major (a system Admin who isn't an Owner could bind their own key to a project), 9 Minor (StackAnalyst values from operator config, lossy Down, rule 3 catalog-only, gate-approval starts unchecked, pack editor validation, bindings not following their agent, endpoint docs; two deviations recorded as D-1.1.0-29 and -30) — fixed. Final review: 0 Critical, 1 Major (submitting an input skipped the check), 4 Minor (a rejection that ends the run was refused, refusal links, warning copy, field errors) — fixed. CI on ff1a1bcb failed 9 migration tests that ran its SQL through string formatting; fixed in f5ec95f5. CI green on f5ec95f5: [run 50487601423](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50487601423)
**PR 4: One state store** (`build/tevrin-1.1.0-state-store`)
- [x] M127 Shared routes and reminders — FR-611–FR-613 — c2c2d2eb. Build gates on `/api/pipeline-runs/{runId}/gates…` and the shared inbox through one decider; `/api/projects/{id}/gates…` and `/api/projects/{id}/runs` removed (D-1.1.0-1); approval links serve every project kind (D-1.1.0-31); agent runs per pipeline run, plus `/api/projects/{id}/pipeline-gates` and `/api/agent-runs/{id}`; reminders and overdue notices behind an engine hook for every gate. Backend review: 0 Critical, 0 Major, 5 Minor (runless gates lost their run id and details, a link fallback, log wording, an inbox N+1; a one-off reminder batch on first deploy, noted in §8) — fixed. Frontend review: 0 Critical, 2 Major (1+N gate requests per load; a sequential search for an agent run), 3 Minor (duplicate run-list fetches, a weak same-origin check on approval links, stale inbox after a link) — fixed with two new reads. CI on c2c2d2eb failed two new tests with wrong expectations; fixed in d8b6df86. CI green on d8b6df86: [run 50524249004](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50524249004)
- [x] M128 The run is the state — FR-614–FR-617 — c0c0104c. A Build project's phase, status, checkpoint, approval mode and review counts live only on its pipeline run; `PipelineRunSyncInterceptor` and the lazy backfill removed; runs start explicitly; M128ProjectStateNullable keeps the old `projects` columns (nullable, no drop) and copies state onto the current run; rollback and roll-forward scripts with `docs/operations/upgrading-to-1.1.0.md`; a start-up check reports Build projects with no run. Lines removed per folder (§9.2): `Infrastructure/Persistence` −372, `Api/Features` −369, `Api/Pipelines` −110, `Api/Agents` −48, `Domain/Entities` −16 (953 removed, 1,163 added outside migrations); every type left in `Tevrin.Api/Agents` has a caller. Snapshots and golden prompts unchanged. Review: 0 Critical, 1 Major (FR-616 not recorded in §9.2 — done), 6 Minor (project ids on the public readiness check, rollback-doc gaps, two "current version" rules, a 500 for a project with no run, a missing negative test, stale comments) — fixed. CI on c0c0104c failed four tests: a real gap (agent drafts didn't check the run's `xmin`, FR-29), the superseded FR-320 lazy run creation (D-1.1.0-33) and two test queries; fixed in efb6e38d. CI green on efb6e38d: [run 50538890544](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50538890544)
**PR 5: Packs** (`build/tevrin-1.1.0-packs`)
- [x] M129 Templates and rule additions — FR-618–FR-620 — 695cf1f1. `render` rules (§4.129) with a Render stage and canvas node, and a live preview on the Rules page; the §4.130 rule additions open to user packs (`from_runs` statuses and anchor, `parse_error`, `numbers_grounded` `as_written`, `group_by`, `week_start`, `equals_ignore_case`, per-request `base`, `fallback`, `fail_when`, a shared 1,000,000-step check budget); a computation fetches from up to three data sources first; migration M129RenderRules; D-1.1.0-34. Backend review: 0 Critical, 1 Major (`md()` kept some `javascript:` links), 6 Minor (a text render into Markdown, a fallback's base, the `run_start` window, Down, undocumented keys, cancellation) — fixed. Frontend review: 0 Critical, 1 Major (a preview request per keystroke of a new rule's key), 5 Minor (chatty live region, no "Updating…", run-time error position, lost excerpt, preview links) — fixed. CI green on 695cf1f1: [run 50628117213](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50628117213)
- [x] M130 Convert the packs — FR-621–FR-623, FR-627 — 46bb83c9, de0a2b4f, 9ec6231a, 1457e5f9. Outcome of each §4.130 item (16 rules, 5 built-ins; D-1.1.0-35 to D-1.1.0-38): **careers**: duplicate posting check, fit evidence check, CV traceability check, letter traceability check, render application render rule, digest stats computation (job-application v3, job-digest v2). **coach**: velocity load rules: built-in (Try item; no case fails, but with no `let` in checks and 2,000-character formulas each check would rebuild the week model). **studio**: repeat topic, research grounding, package rules and script traceability checks, render render rule (content-studio v3). **forecasting**: news grounding check; market snapshot and market price as the `polymarket-market`/`polymarket-price` data sources feeding computations; calibration stats computation (forecast v3, forecast-calibration v2); resolve: built-in (fails rule 1 on `FR415_a_vetoed_run_with_no_consensus…`: a computation always writes its output). **markets**: risk limits check (market-research v3); case grounding: built-in (rule 2, FR423 rebuttal cases: a rule's `run` input has only id and start); price snapshot: built-in (`FR419_…feed_is_configurable`: a request param can't read the `MarketData:Alpaca:Feed` setting); grade: built-in (rule 1, `FR426_example…`: a waiting computation records no outcome). Also: `GET /api/packs/built-ins`; a data source `fail_when` list (1–5, first match wins) so Polymarket keeps 0.9.0's codes; `from_runs` `current_only`; every pack folder in the import format, read by `PackImportReader` (SDLC keeps its layout); 0.9.0 and 1.0.0 definitions keep their hashes and resolve through aliases, with pinned-run tests. Parity differences are in the commits and D-1.1.0-37. Reviews: careers and studio 0 Critical, 2 Major (duplicate posting quadratic; CV traceability near its budget), 7 Minor — fixed. Forecasting and markets 0 Critical, 1 Major (market snapshot and price kept as built-ins with no failing case), 6 Minor — fixed; then 0 Critical, 1 Major (Polymarket error codes differed from 0.9.0, fixed with the `fail_when` list), 6 Minor (4 fixed, the request-count differences recorded in D-1.1.0-37); then 0/0/2 — fixed. Pack format 1 Critical (a frontend test read the old folders), 0 Major, 3 Minor — fixed. CI: green on 46bb83c9 ([run 50662594668](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50662594668)); de0a2b4f green after one rerun of a shard whose runner couldn't pull `postgres:18` ([run 50687157319](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50687157319)); 9ec6231a failed everywhere because git on Windows missed the case-only `Rules/`→`rules/` rename, fixed in 1457e5f9, CI green: [run 50778040506](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/actions/runs/50778040506). Not done here: FR-622's builder part (a built-in shown as a locked part) moves to M131.
- [ ] M131 Edit and Pack page — FR-624–FR-626 (after M130)
**PR 6: Tevrin Build** — M132–M134
**PR 7: Run controls** — M135–M136
**PR 8: Marketplace and MCP tools** — M137–M139
**PR 9: Sign-in for apps** — M140–M141
**PR 10: Developers** — M142–M144
**Release** — M145

## Decisions
- 2026-12-21 — D-1.1.0-35 to D-1.1.0-38 added to SPEC §10 during M130: duplicate posting reads the newest 1,000 runs, `from_runs` `current_only`; the five built-ins and their failing cases; the forecasting parity differences and the `fail_when` list; velocity, the SDLC layout, the reserved data-source fields and validator job types. `GET /api/packs/built-ins` added to SPEC §6 — Claude — SPEC updated: yes
- 2026-12-19 — D-1.1.0-28 to D-1.1.0-30 added to SPEC §10 during PR 3: §4.133 checked at the providers' pages on 2026-12-17; the default provider keeps its connection on the project's settings; a start is also refused when the default provider has no usable connection, and every stage start runs the check; rule 3 "offered" means the catalog or the bound key's model list — Claude — SPEC updated: yes
- 2026-12-19 — D-1.1.0-31 to D-1.1.0-33 added to SPEC §10 during PR 4: the approval-link view and confirm routes serve every project kind (breaking, web app only) and an unknown `agent` filter gives an empty page; `projects.approval_mode` stays as engine and app projects' default until `pipeline_defaults`; FR-614 amends FR-294/FR-320 (no lazy run creation; agent drafts check the run's `xmin`). §6 gains `/api/pipeline-runs/{runId}/agent-runs`, `/api/projects/{id}/pipeline-gates` and `/api/agent-runs/{id}`; §8 notes the one-off reminder batch on the first sweep — Claude — SPEC updated: yes
- 2026-12-19 — M125: costs are priced per provider request (the long-prompt tier applies to that request); `costEstimate` stays a number in DTOs (0 when unknown) while `usage.cost` and `costUnknown` say when it's unknown; the consumer API doesn't expose usage — Claude — SPEC updated: yes (§5 row)
- 2026-12-17 — D-1.1.0-24 to D-1.1.0-27 added to SPEC §10 during PR 2: the nav cookie is read on first render; a password change doesn't end API tokens; `avatarUrl` is only an uploaded picture, uploads are rate-limited; personal channels get chosen events from every project, approve and reject events only to those who can act — Claude — SPEC updated: yes
- 2026-12-17 — M122: preferences return `updatedAt` (null until first saved), so a browser's pre-1.1.0 theme, timeline detail and time zone are saved to the account once, instead of being replaced by the defaults — Claude — SPEC updated: no (detail below the spec)
- 2026-12-16 — M120: `OfficialPacks.RegistrationSequence` keeps the 1.0.0 order of the five packs, because the pipeline list returns registry order. Discovery is still by folder, and an unlisted folder follows them, by id. The `notification` job type is `EngineJobTypes.Notification` but stays out of `EngineJobTypes.All`, which tests pin to the engine's four types; `SdlcJobTypes.All` still includes it — Claude — SPEC updated: no (detail below the spec)
- 2026-12-16 — M119: the baseline check compares rows as JSON, timestamps only as null or not null, and ignores the names of PostgreSQL 18's NOT NULL constraints (`*_not_null`), since renamed columns keep their old names — Claude — SPEC updated: no (detail below the spec)
- 2026-12-16 — D-1.1.0-1 to D-1.1.0-23 are in SPEC §10 (Ben's brief, two interview rounds, and Claude's assumptions) — Ben and Claude — SPEC updated: yes

## Manual checks (Ben)
- Before PR 1 deploys to preview: back up the preview database. After it deploys, confirm the migration step ran no migration (the baseline reuses the last 1.0.0 id, SPEC §4.128).
- Docker Desktop redeploy and smoke test after PR 1. The local database is on 1.0.0, so the baseline runs nothing; a `--wipe-data` deploy builds the schema from the baseline.
- From PR 1's merge until the release PR: the 1.1.0 changelog entry links to `history/1.1.0/` on docs.tevrin.dev, which 404s until the release PR adds it (1.0.0 did the same).
- PR 2, on preview: look at the app in both themes on desktop and phone; change your name, picture and password (the password page is on the auth host); check the provider icons on Connections and Integrations; set notification rules and add a personal channel, then send a test.
- PR 2: two migrations (M122AccountSettings, M123NotificationRules) — Docker Desktop redeploy and smoke test.
- PR 3, on preview: add a key for each new provider (Gemini, Grok, Mistral, OpenRouter) and run one Build agent on each; check the model picker (search an OpenRouter list for "glm"), the cached-token split and cost on run pages, and a per-agent model on another provider. Answer Q2 (whether each provider's terms allow storing a user's key) before production.
- PR 3: three migrations (M124LlmProviders, M125RunUsage, M126AgentModels) — Docker Desktop redeploy and smoke test.
- PR 3, optional: delete `Llm__Providers__Anthropic__Models__StackAnalyst` and `Llm__Providers__OpenAI__Models__StackAnalyst` from Railway's `api` service in each environment; they're ignored since 1.1.0.
- PR 3, optional: add the `CATALOG_*_API_KEY` repository secrets so the weekly model-catalog check can compare each provider's list; then run it once by hand from Actions.
- PR 4, on preview: walk one Build project through every gate (approve one from the gate inbox, one from its run page and one from an email link) and one rollback; check the Agent runs page, a `?run=` link and the admin runs drawer.
- PR 4: one migration (M128ProjectStateNullable) — Docker Desktop redeploy and smoke test; check `/health/ready` reports no Build project without a run.
- PR 4, at deploy: the web app's gate and run pages may error for the minute between the `api` and `web` deploys (removed routes). The first reminder sweep sends one batch of reminders and overdue notices for engine and app gates already waiting over 24 or 72 hours.
- PR 4, only if rolled back: follow "Rolling back PR 4" in `docs/operations/upgrading-to-1.1.0.md` (one replica or a write freeze; the rollback script; the roll-forward script when deploying PR 4 again).
