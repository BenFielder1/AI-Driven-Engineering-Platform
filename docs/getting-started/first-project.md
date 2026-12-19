---
title: Your first project
parent: Getting started
nav_order: 3
---

# Your first project

Tevrin has two kinds of project. An **engine project** runs a pack, a workflow of agents, artefacts and gates. A **build project** takes an idea through the software lifecycle. This page takes you through a first engine project, from an official pack and then blank on the canvas, and then a first build project.

## 1. Sign in

Open the app at <http://localhost:3000> (dev loop) or <http://localhost:8080> (Kubernetes) and select **Sign in**. The app sends you to the auth host, `http://localhost:5081/account/signin` in the dev loop, which must be running (see [Dev loop](dev-loop.md)). Sign in with the seed Admin `admin@aide.local` and the password logged once by the API, or select **Create an account**. The first account created becomes Admin. After you sign in, you come back to the app.

On a fresh install, Home shows a checklist: connect a Git host, add an AI provider, create a project, and optionally connect a deployment platform.

## 2. Pick an LLM

An engine project uses the LLM set in its **Settings, LLM** tab. The deterministic **Fake** provider needs no key, and it is on by default in the dev loop (`Llm:Providers:Fake:Enabled`). Its answers are canned. It gives Markdown answers, and Fake doesn't know the official packs. So use Fake with your own pack (step 3), and use a real provider for an official pack (step 4). Add a key under **Settings, Connections**: see [LLM providers](../guides/llm-providers.md).

**A model per agent (1.1.0, FR-606–FR-608).** The default provider and model are what every agent uses unless it names its own. In a Build project, an Owner can set each agent to **Use project default** or to a provider and model of its own under **Settings, LLM → Model per agent** (also in the new-project wizard's advanced section); build fix uses code review's choice. Only providers you have a valid key for are offered, and the project binds one connection per provider its agents use. In an engine project, each pack agent's LLM is set in the pack's agent editor, and **Settings, LLM** binds the default and a connection for each other provider those agents use. If an agent's provider has no usable connection or its model isn't available, the start (or gate decision) is refused, and nothing runs. The message names each agent and links to the fix.

## 3. A first engine project, blank on the canvas (works on Fake)

This path reaches a completed run with no key, because every artefact is Markdown.

1. Open **Engine projects** and select **New engine project**. Choose **Blank** and name it.
2. Open **Settings, LLM** and choose **Fake**.
3. Add an **artefact template** `notes` with format `markdown` and **Input** turned on. Add a second one, `summary`, with format `markdown`.
4. Add an **agent** with a short prompt that reads `notes` and writes a summary.
5. Open **Pipelines**, create a pipeline and open its canvas. Add an **Agent** node, then a **Gate** node, and connect them with a `success` edge. Set the agent's input to `notes` and its output to `summary`. Fix any diagnostics the canvas shows.
6. Open **Runs**, choose the pipeline and select **Start run**. Paste some Markdown into `notes` ("Notes (Markdown)").
7. The agent runs on Fake and the run stops at the gate. Approve it on **Runs** or in the **Gates** inbox. The run is complete when its last stage finishes.

[Build a pack](../guides/build-a-pack.md) covers every builder page, and [Rules and formulas](../guides/rules-and-formulas.md) adds checks and computations.

## 4. A first engine project from an official pack (needs a real provider)

An official pack's artefacts are JSON with schemas, and each stage's answer is checked against its schema. Fake's Markdown answers fail that check, so on Fake the first stage fails schema validation and the run doesn't complete. Use a provider with a key (Anthropic or OpenAI), or Ollama in local development.

1. Select **New engine project**, choose **From an official pack**, pick a pack (for example **Impulse coaching**) and name it.
2. Open **Settings, LLM** and choose the real provider.
3. Open **Runs**, choose the pipeline and select **Start run**. Fill in the inputs, or leave one blank to add it later. Each pack's guide has sample inputs: see [Official packs](../packs/index.md).
4. Follow the run on the graph and decide its gates.

## 5. Follow a run: Runs, Replay and Gates

- **Runs page.** The current run shows a graph of its stages, with the status, checkpoint, cost and tokens so far, the stage timings, a timeline, and the artefacts with their versions and diffs. A picker switches to earlier runs. A "Prompt versions" table compares prompt versions by runs, tokens, cost, latency and failure rate.
- **Replay.** From the Runs page, Replay steps through a run one event at a time. Each agent run shows its input and output side by side, and each artefact version shows its diff to the previous one. Replay only reads; it never re-runs anything. Agent inputs are stored with secrets redacted.
- **Gate inbox.** **Gates** in the navigation lists every approval waiting for you across the projects you can see. Approve or reject from the list. The reject comment is optional.

## 6. A first build project

A build project moves through Refinement, Specification, Planning, Execution, Review and Release. A project that infers its stack starts in Analysis first.

1. Under **Settings, Connections**, add a Git host and an LLM key. For a quick try with no keys, create the project with the **Fake** LLM and **Local Git** in the wizard (the dev loop allows both), or open a seeded demo build project. See [Connections and sign-in](../guides/connections.md).
2. Open **Build projects** and select **New build project**. Describe the idea, pick a stack (or infer it from an existing repo), choose the Git host and LLM, and decide how gates work. To import an existing repo, pick it and its released tag. The project's address is under `/build/`.
3. Start the lifecycle. On Fake the agents write canned versioned artifacts, and the project stops at its first **gate** for your approval. Approve it to move on.

```mermaid
flowchart LR
  A["Analysis (optional)"] --> R[Refinement]
  R --> S[Specification]
  S --> P[Planning]
  P --> E[Execution]
  E --> V[Review]
  V --> L[Release]
```

- People approve artifacts at gates. The approval mode is strict, advisory or autonomous.
- Locked artifacts never change. New content is a new version with a content hash.
- Every state change is logged, and you can roll back to an earlier checkpoint of the version in development.

The build project's lifecycle is shown on its Overview. After a merged release you can start the next version.

## Where next

| To | Read |
| --- | --- |
| Run a ready-made workflow | [Official packs](../packs/index.md) |
| Choose a stack | [Stacks and inference](../guides/stacks-and-inference.md) |
| Deploy what you build | [Deployments and databases](../guides/deployments-and-databases.md) |
| Get notified at gates | [Notifications](../guides/notifications.md) |
| Script it | [API tokens](../reference/api-and-contract.md#create-an-api-token) |
