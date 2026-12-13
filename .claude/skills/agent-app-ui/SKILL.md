---
name: agent-app-ui
description: "Design and build in-app UI for AI agent and workflow products: runs, approval gates, timelines, autonomy controls, role cards, budgets and artefact review."
---

# Agent app UI

Use this when building screens in an app where AI agents do multi-step work: workflow or pipeline builders, run monitors, approval inboxes, artefact review, agent configuration, marketplace and template pages. The principle: **chat is for asking; agents that act need a control surface** - plans, approvals, logs, receipts and undo.

## Core objects and their screens

Model the UI around these objects, each with a list view and a detail view:

| Object | Detail view must show |
| --- | --- |
| Workflow / pack | Graph of stages, agent role cards, tools with scopes, rules, gates, versions, publish state |
| Run | Graph with live stage status, activity timeline, current step pinned, cost/tokens/time vs budget, run controls, artefacts produced |
| Gate (approval) | What is being decided, the proposed output or plan, why (inputs, rules passed, findings), what happens on each choice, who decided and when |
| Artefact | Rendered content, version picker, diff between versions, which agent produced it from which inputs, rollback |
| Agent | Role card: name, purpose, model, tools and their scopes, artefacts it reads and writes, handoffs |

## Patterns to implement

1. **Plan before action.** Before any significant or irreversible step, show the plan in plain language with three actions: Approve, Edit, Take over.
2. **Autonomy dial.** Let users choose per workflow (and optionally per stage) between levels such as Suggest, Ask first, Act and report. Show the current level in the run header, never hidden in settings.
3. **Gates as first-class UI.** A gate inbox that works across all projects, sorted by waiting time; one-click approve from notifications with a link back to full context; every gate card shows consequences of approve and reject.
4. **Why panel.** On every gate and artefact: inputs used, sources, rules and checks passed or failed, assumptions flagged as assumptions. Never show raw chain-of-thought.
5. **Activity timeline.** Chronological, filterable log of stage starts, tool calls, decisions, retries and errors, with a verbosity toggle and links to artefacts. Pair it with the graph: selecting a node filters the timeline.
6. **Receipts and undo.** Every change records what, where, which agent, when, and how to reverse it. Show diffs; offer rollback where the model supports it, with a time limit if one applies.
7. **Run controls.** Start, pause, resume, cancel - with explicit messages about in-flight tool calls and partial state.
8. **Budgets.** Live cost, tokens and elapsed time against a cap; approaching the cap becomes a gate ("Continue past budget?").
9. **Role cards.** Agents rendered as cards with tool scope chips; show which agent is active in a multi-agent run.
10. **Safe failure.** Failure states say what happened, what the system did, and what the user can do (retry, edit input, take over). Never a bare error code.

## Visual and interaction rules

- Status always pairs colour with an icon or dot and a label; never colour alone.
- Use one consistent status vocabulary across graph, timeline, lists and notifications (for example: queued, running, waiting for you, done, failed, rolled back). "Waiting for you" gets the strongest treatment - it's the only state that needs the user.
- Dense, low-chrome layouts for data-heavy views: 16 px card padding, tables over cards when comparing many items, dark theme supported first-class.
- Graph canvases load on demand, never on first paint of lightweight pages.
- Live updates stream in place without layout shift; announce important changes to screen readers with polite live regions.
- Keyboard: command palette, `j/k` through lists, approve/reject shortcuts with confirmation for irreversible actions.
- Empty states start from something real: "Start from a template", "Import a pack", "Run the sample".

## Marketplace and template pages

- Each listing: what job it does, the agents and gates in it (mini graph), inputs and outputs with a sample artefact, version and changelog, publisher, permissions/scopes it needs.
- Install or "use" flows show the scopes requested before confirming.

## Review checklist

- [ ] From any run, can the user tell in 5 seconds what is happening and whether they're needed?
- [ ] Is every irreversible action gated or confirmable, with consequences stated?
- [ ] Can every artefact be traced to the agent, inputs and version that made it?
- [ ] Can the user stop a run and undo its effects where possible?
- [ ] Do status colours have text labels, and does it work in both themes and with keyboard only?
