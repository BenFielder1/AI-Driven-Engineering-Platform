---
title: Official packs
nav_order: 4
has_children: true
permalink: /packs/
---

# Official packs

An official pack is a ready-made workflow that ships with Tevrin. It holds agents, artefact templates, schemas, prompts and rules, and it runs on the pipeline engine like any pack you build. Tevrin publishes the five below, and they are listed in the marketplace under "Tevrin". See [Pipelines and packs](../guides/pipelines-and-packs.md) for how packs work.

| Pack | What it does | Guide |
| --- | --- | --- |
| Impulse coaching (`coach`) | Turns an athlete's session log into a reviewed training plan and a coach's message | [Impulse coaching](impulse-coaching.md) |
| Job applications (`careers`) | Turns job postings into reviewed, fact-checked applications that you send yourself | [Job applications](job-applications.md) |
| Content studio (`studio`) | Turns pasted sources into a grounded YouTube script and title concepts that you publish yourself | [Content studio](content-studio.md) |
| Forecasting desk (`forecasting`) | Forecasts binary Polymarket markets with three isolated forecasters and tracks calibration. It never bets | [Forecasting desk](forecasting-desk.md) |
| Market research desk (`markets`) | Researches a US stock or ETF with a bull and bear debate and risk limits. Nothing is traded | [Market research desk](market-research-desk.md) |

## Two ways to use an official pack

| Way | Use it when | Steps |
| --- | --- | --- |
| Create an engine project from it | You want to run it yourself in Tevrin | Open **Engine projects**, then **New engine project**, and choose **From an official pack**. Start runs, review them and decide gates there. The project's **Pack** page shows the pack read-only. See [Build a pack](../guides/build-a-pack.md#engine-projects) |
| Call it from an app | You want your own software to start runs and read the results | Open the pack in the **Marketplace**, choose **Use in an app**, and request access. Then get a token and call the consumer API. See [Integrate a workflow](../guides/integrate-a-workflow.md) |

An official pack's definition is fixed. To change its behaviour, build your own pack on a blank engine project instead: see [Build a pack](../guides/build-a-pack.md).

Each guide in this section lists the pack's pipelines, its inputs, its rules and a worked example. Run control, schedules and webhooks are in [Triggers and webhooks](../guides/triggers-and-webhooks.md).
