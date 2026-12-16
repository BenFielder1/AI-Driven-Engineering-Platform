---
name: spec-amend
description: "Use when Tevrin's SPEC.md must change during a version: adding or changing requirements (FR IDs), amending an earlier version's requirement, recording a decision (D-<x.y.z>-n) or an assumption, adding or answering an open question (Q<n>), adding an error code or domain-rule section, syncing decisions from PROGRESS.md into SPEC §10, or when code and spec disagree. Covers Tevrin's numbering and table conventions; stack-core:write-spec covers writing a new spec."
---

# Amend the Tevrin spec

`SPEC.md` is the source of truth. Use this skill for any change to it during a version. To write a whole new spec, use `stack-core:write-spec` and keep its output to the conventions below.

## Which spec

- **The version being built** has `SPEC.md` and `PROGRESS.md` at the repo root. Only this spec is amended.
- **Released specs** (`docs/0.1.0/` to the latest `docs/<x.y.z>/`) are **frozen**. Never edit them except to fix a link. To change an earlier requirement, amend it in the current spec (§3.0 below).
- **Between versions** there is no root spec. A change in behaviour then waits for the next version: say so and stop, or start the version with the `tevrin-release` skill (stage A) if Ben asks.

## Code and spec disagree

**Flag it. Don't silently pick one.** Say which requirement and which code (`file:line`), and what each says. Then:
- Ben decides in the session (use AskUserQuestion when it blocks work), and you record the answer as a decision, or
- the work can't wait: record the assumption you're applying as a decision with status `assumed` (By: `Claude`), and list it in the PR's notes so Ben sees it. Ben may change an assumed decision in review.

If the code is wrong, fix the code with tests. If the spec was wrong or incomplete, amend it here **in the same PR** as the code (CLAUDE.md Definition of done: "SPEC.md is updated if behaviour differs from it").

## IDs

IDs are never reused, renumbered or deleted. Find the next free one with grep over the root spec **and** the released ones:

```bash
grep -ohE "FR-[0-9]+" SPEC.md docs/*/SPEC.md | sort -t- -k2 -n | tail -1          # requirements continue across versions
grep -ohE "D-<x.y.z>-[0-9]+" SPEC.md PROGRESS.md | sort -t- -k3 -n | tail -1      # decisions, per version
grep -oE "\| Q[0-9]+ " SPEC.md | sort -k2.3 -n | tail -1                           # open questions, per version
grep -oE "^### 4\.[0-9]+" SPEC.md docs/*/SPEC.md | sort -t. -k2 -n | tail -1      # domain-rule sections continue across versions
grep -oE "\bM[0-9]{2,3}\b" SPEC.md docs/*/SPEC.md | sort -k1.2 -n | tail -1      # milestones continue across versions
```

At the end of 1.0.0: FR-575, D-1.0.0-117, Q17, §4.127, M117. Decisions from before 0.6.1 keep their old form (`D-V2-11`, `D-V6-n`); from 0.6.1 they are `D-<x.y.z>-n`.

## Where each change goes

| Change | Where | Form |
| --- | --- | --- |
| New requirement | the matching `### 3.n` section (one per PR or area, named with its PR and milestones) | a row `\| FR-<n> \| **Short title.** What it does, testable. Refer to rules as §4.n and decisions as D-… \| backend + frontend \|` (Layer: `backend`, `frontend`, `data`, `docs`, `CI`, `deploy`, joined with ` + `). Use `<br>` and `•` for lists inside a cell |
| Acceptance | under the section's table | `**FR-a–FR-b acceptance**` then bullets: `- Given <state>, then <observable result> (FR-n).` Every new FR has at least one |
| Changed requirement of this version | its row, edited in place | add the decision that changed it at the end of the cell (`(D-<x.y.z>-n)`) |
| Changed requirement of an **earlier** version | `### 3.0 Amended earlier requirements` | row `\| <version> FR-<n> (<short name>) \| What changes \| FR-<new>, §4.n \|`. Never edit the frozen spec |
| Domain rule (pure, unit-tested logic) | `## 4. Domain rules`, a new `### 4.<n> <Name>` | rules, tables of cases and **worked examples**; tests are named after them |
| Data | `## 5. Data` | tables, columns, migrations by milestone |
| API | `## 6. API` | endpoints; new error codes in the `### Error codes` table `\| \`CODE\` \| <status> \| Meaning \| "User-facing copy." \|`. Existing codes keep their meaning. The frontend maps the copy in `src/lib/errors/` |
| UI | `## 7. Pages and UI` | |
| Decision | `## 10. Decisions and assumptions` | row `\| D-<x.y.z>-<n> \| The decision, and why if not obvious \| By \| Status \|` |
| Question for Ben | `## 11. Open questions` | row `\| Q<n> \| The question. "Unanswered. Recommendation for now, which the spec applies: …" \| Ben \| what it blocks, or "nothing" \|` |
| PR or milestone plan | `## 12. Milestones and pull requests` | the PR table and a dated note of what changed in the plan |

**By** is who decided: `Ben`, `Ben (interview)`, `Ben (answers)`, `Claude`, `Claude; confirmed by Ben`. **Status** is `agreed` (Ben decided or confirmed), `assumed` (Claude decided; Ben may change it) or `superseded by D-<x.y.z>-<n> (<date>)`. A superseded decision keeps its row.

**Answering a question:** remove its row from §11, add the answer as a decision (`By: Ben (answers)`, `agreed`), and extend §11's opening sentence: "Q<n> was answered on <date> and is now D-<x.y.z>-<n>."

## Keep PROGRESS.md in step

- A new FR gets a row in PROGRESS's Requirements table (`| FR-<n> | Summary | Spec § | Layer(s) | Phase | todo | |`).
- Decisions made while building go first in PROGRESS's Decisions list as a dated line (`- <YYYY-MM-DD> — <decision> (D-<x.y.z>-<n>)`), and into SPEC §10 in the same commit or at the latest in the release PR. Gaps left for the next version are recorded there too ("API gaps for 1.1.0 …").

## Ask first

Get Ben's answer in the session before:
- dropping or narrowing a requirement Ben agreed, or changing a decision marked `agreed`
- adding scope to the version (new FRs outside the current PR's area, or a new PR in §12)
- a breaking API change (API changes are additive unless SPEC records a breaking-change decision)

Clarifying wording, an assumption that the spec leaves open, or a requirement that the current work clearly needs can go in as `assumed`.

## Commit

A spec-only change is `docs: <what> (<IDs>)`. With code, it rides in the phase or fix commit, which names the IDs. Spec-only commits get no CI run (see `ci-gate-loop`).
