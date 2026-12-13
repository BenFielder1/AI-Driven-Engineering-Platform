---
title: Home
nav_order: 1
permalink: /
---

# Tevrin documentation

Tevrin has two products on one platform. **Tevrin Engine** builds and runs AI workflows (packs): you design agents, artefacts, rules and gates on a canvas, run them, publish them, and call them from your own software. **Tevrin Build** takes an idea to released software through a governed lifecycle: Refinement, Specification, Planning, Execution, Review and Release, with versioned artifacts, approval gates, rollback and an audit trail. Both give you deterministic state and human oversight. The code is source available on GitHub under the [PolyForm Shield License 1.0.0](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/LICENSE.md).

Tevrin was called AIDE before version 0.6.0. 0.8.0 renamed the internal identifiers to Tevrin, and 0.9.0 removed the old names. See [Architecture](reference/architecture.md).

## Where to start

| If you want to | Go to |
| --- | --- |
| Run it on your machine | [Getting started](getting-started/index.md) |

### Tevrin Engine

| If you want to | Go to |
| --- | --- |
| Run a ready-made workflow | [Official packs](packs/index.md) |
| Build a workflow of your own on the canvas | [Build a pack](guides/build-a-pack.md), then [Rules and formulas](guides/rules-and-formulas.md) |
| Start runs from a schedule or a webhook | [Triggers and webhooks](guides/triggers-and-webhooks.md) |
| Publish a workflow, or call one from your own software | [Publish and share a pack](guides/publish-and-share.md), [Integrate a workflow](guides/integrate-a-workflow.md) |

### Tevrin Build

| If you want to | Go to |
| --- | --- |
| Connect GitHub, GitLab or Bitbucket | [Connections and sign-in](guides/connections.md) |
| Add an LLM provider | [LLM providers](guides/llm-providers.md) |
| Import issues from a tracker | [Issue trackers](guides/issue-trackers.md) |
| Choose a stack, deploy and provision databases | [Stacks and inference](guides/stacks-and-inference.md), [Deployments and databases](guides/deployments-and-databases.md) |

### Operate and look things up

| If you want to | Go to |
| --- | --- |
| Run it on Kubernetes or Railway | [Operations](operations/index.md) |
| Upgrade from 0.9.0 | [Upgrading to 1.0.0](operations/upgrading-to-1.0.0.md) |
| Look up a setting, API or error code | [Reference](reference/index.md) |
| See what changed in each version | [History](history/index.md) |
| Use the logo and colours | [Brand](brand.md) |

## The lifecycle

A build project follows this lifecycle:

```mermaid
flowchart LR
  R[Refinement] --> S[Specification] --> P[Planning] --> E[Execution] --> V[Review] --> L[Release]
```

Agents write artifacts. People approve them at gates. Every state change is logged and can be rolled back. A repository with code can start in an Analysis phase that infers its stack. An engine project runs the pipelines of a pack instead, and has its own stages and gates.

## Source of truth

The spec is the source of truth for behaviour. While 1.0.0 is being built, it is the [`SPEC.md`](https://github.com/BenFielder1/AI-Driven-Engineering-Platform/blob/main/SPEC.md) at the root of the repository, with its build log `PROGRESS.md`. The latest released spec and build log are [0.9.0 SPEC](0.9.0/SPEC.md) and [PROGRESS](0.9.0/PROGRESS.md). Every version is under [History](history/index.md).
