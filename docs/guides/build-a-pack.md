---
title: Build a pack
parent: Guides
nav_order: 1
---

# Build a pack

Since 1.0.0 you can run an official pack, or build your own, in an **engine project**. An engine project is a project that runs pipelines other than the software lifecycle. It holds one pack, and the pack holds everything a workflow is made of. This guide covers creating an engine project, building the pack, running it and reviewing the runs. To share it, see [Publish and share a pack](publish-and-share.md).

## Engine projects

Open **Engine projects**, then **New engine project**. Choose how it starts:

| Start | You get |
| --- | --- |
| **Blank** | An empty pack that you build and own |
| **From an official pack** | A project bound to `coach`, `careers`, `studio`, `forecasting` or `markets`. It offers that pack's pipelines and has no builder pages. Its **Pack** page shows the read-only graph, schemas and gate descriptions |
| **From a pack file** | A blank project, then you upload an exported pack (a `.zip`, or single files) |

Engine projects reuse project roles: Owner, Contributor and Viewer. The creator is the Owner. Contributors edit the pack and start runs. Viewers read. An engine project needs no repository and no idea, and it creates no software lifecycle run.

The project's pages are **Overview**, **Runs**, **Project artifacts**, **Triggers**, **Pack** (official packs) and **Settings** (General, Members, LLM, Notifications and Danger). A pack you own adds a **Pack builder** section: Agents, Artefact templates, Tools, Rules, Flows, Pipelines and Publish.

The **Overview** shows a readiness checklist: per pipeline its errors, components no pipeline uses, and secrets that tools use but that have no value. It says whether the pack can run, and whether it can be published.

## Build the pack

Build in this order: artefact templates, agents, tools, then flows and rules, then pipelines. Keys are lowercase: letters, digits and `-` (artefact template keys use `_`), 2 to 40 characters, starting with a letter. A key that a pipeline uses can't be deleted.

### Artefact templates

An artefact is a named document that stages read and write. A template sets its `key`, `title`, `format` (`json`, `markdown` or `text`), `approval`, `cascade`, whether it is an `input` a run starts with, and its `scope` (per run or per project). A `json` template has a JSON Schema (draft 2020-12). A `markdown` one may have a skeleton the producing agent receives. The page has a field-list schema builder with a raw JSON toggle, and checks a pasted sample against the schema. Upload a `.schema.json` file.

### Agents

An agent has a key, a title, a description, a prompt in Markdown, an **LLM** and the list of the pack's tools it may call. Saving a changed prompt raises its prompt version by one, so the prompt comparison on the Runs page keeps working. The page shows which pipelines use the agent and previews the prompt with sample inputs. Prompts use the engine's [placeholders](pipelines-and-packs.md#prompt-placeholders). Upload a `.md` file with front matter.

**LLM (1.1.0, FR-609).** An agent either uses the project default (the provider and model in the project's **Settings → LLM**) or names its own provider and model, picked from Tevrin's model catalog for that provider. Validator, veto and branch agents show their own choice like any other agent. A pack can mix providers: the writer on Gemini and the reviewer on Anthropic, for example. An agent saved before 1.1.0 with only a `model` id keeps it, matched to a provider where the id is unambiguous; when it can't be matched, the editor warns and offers **Keep {model}** until you pick a provider. Choosing **Use project default** again clears the agent's own choice.

### Tools

A tool is one declared HTTPS request: no user code and no MCP servers. It has a method, a URL template, static headers, an input JSON Schema and a `tier`. The security rules are fixed:

| Rule | Detail |
| --- | --- |
| HTTPS, port 443 | The host is fixed in the URL. `{name}` placeholders are allowed in the path and query only, never the host |
| Public addresses only | The host is resolved once, and every address must be public. Loopback, private, link-local, CGNAT and unique-local addresses are blocked, and the connection goes to the checked address. Literal non-public addresses are refused when you save |
| No redirects | A 3xx is returned to the model as the result |
| Limits | 10 seconds, 64 KB request, 256 KB response. Only `GET` is retried (twice) |
| Tiers | `GET` is `read`, `POST`, `PUT` and `PATCH` are `write`, `DELETE` is `destructive`. You can raise a tier, not lower it. A `destructive` call raises a `tool_approval` gate first |
| Secrets | A header may use `{{secret.NAME}}`. Values are encrypted, shown never, replaced only by an Owner, and redacted from logs and recorded calls |
| Confirmed hosts | A secret is sent only to hosts an Owner confirmed. Moving a tool to another host needs an Owner to confirm it before the secret is sent there |

Use **Test call** on a tool to run one request with sample arguments under the same rules. Tests are limited to 10 a minute and are audited. Upload a `.tool.json` file (it holds no secret values).

**Pack secrets** are named values the whole pack shares. For each, choose who provides the value for people who use the pack through an app: `publisher` (you), `either` or `consumer` (the app's owner). With `consumer`, your value is never used for someone else's run. See [Publish and share a pack](publish-and-share.md#secrets-and-who-pays).

### Rules

Rules check an agent's output, compute a score or fetch data without code. They have their own guide: [Rules and formulas](rules-and-formulas.md).

### Flows

A flow is a named arrangement of agents that compiles to an engine construct.

| Flow | Does | Compiles to |
| --- | --- | --- |
| `conversation` | Participants take turns, up to `max_turns`, until a stop phrase | A `conversation` stage |
| `debate` | Two or more sides write in parallel, then join | A `parallel` stage |
| `ensemble` | Several agents answer in isolation, then one agent aggregates | `fan_out`, then `aggregate` |
| `map` | One agent per item of an array, then an optional reducing agent | A `map` stage |
| `variants` | `n` drafts, picked by a gate or by an agent | A `variants` stage |

Upload a `.flow.yaml` file.

### Pipelines and the canvas

A pack has 1 to 5 pipelines. Each opens in the **canvas** editor, or in **YAML** mode when the canvas can't express it (for example a pipeline you import that uses routes or follow-ups).

On the canvas, add nodes from the palette: Agent, Gate, Flow, Compute, Data source and End. Connect them with edges. A `success` edge goes forward. A `reject` edge goes from a gate back to an earlier node, and a `veto` edge from an agent to an earlier node or an end. Select a node to set its inputs, output artefact, validators and retry policy, veto, gate type and approval modes in the inspector.

The editor has undo and redo (100 steps), auto-layout, zoom, a minimap and autosave. Live diagnostics sit on nodes and edges. Everything the mouse does has a keyboard path, and the outline panel lists nodes and edges as text. Below 768 px wide it shows the outline and a read-only graph.

A saved pipeline may have errors, but a run or a publish needs none. Typical diagnostics: `CANVAS_START` (no start node, or more than one), `CANVAS_UNREACHABLE`, `CANVAS_CYCLE` (loops go through `reject` or `veto` edges), `CANVAS_DEAD_END` and `CANVAS_INPUT`. A pipeline can't name a guard or handler (`DEF_USER_PACK_CODE`), another pack's components (`DEF_USER_PACK_REFERENCE`), or the host-only fields (`DEF_USER_PACK_FIELD`), and it stays within the limits (`DEF_USER_PACK_LIMIT`).

| Limit per pack | Value |
| --- | --- |
| Agents | 30 |
| Artefact templates | 50 |
| Tools | 20 |
| Rules | 60 |
| Secrets | 20 |
| Flows | 20 |
| Pipelines, and nodes per pipeline | 5, and 60 |
| Prompt, schema, canvas document | 60,000 characters, 100 KB, 500 KB |

Going over a limit gives 409 `LIMIT_EXCEEDED` and names it.

### Export and import

**Export** writes a `.zip`: a `tevrin-pack.yaml` manifest, `agents/`, `artifacts/`, `tools/`, `rules/`, `flows/` and `pipelines/`. It has no secret values. **Import** takes that zip or single files. If a component has the same key as an existing one, you confirm the replacement first. Every problem is reported at once (400 `IMPORT_INVALID`) and nothing changes. A zip is at most 5 MB and 200 entries.

## Run and review

Pick a pipeline on **Runs** and select **Start run**. A Contributor can run any valid pipeline of the draft pack. An input whose artefact template is `markdown` opens as a Markdown editor, labelled "<Title> (Markdown)": type or paste text, or choose **Upload a Markdown file** (`.md`, `.markdown` or `.txt`). A `json` input keeps its form or JSON editor. Each run is pinned to a snapshot of the pack, so editing a prompt later never changes a run that has started, and the next run uses the new one.

On the **Runs** page:

- The **graph** shows each stage's status, iterations and pending gate, and updates live. The stage table beside it shows the same data and is the keyboard and screen-reader path.
- The **timeline** lists agent runs, gates and findings. **Replay** steps through a run one event at a time. Agent inputs and outputs are shown side by side.
- **Artefacts** show each version with its diff to the last one.
- **Prompt versions** compares prompts by runs, tokens, cost, latency and failure rate.
- A gate waits for an Owner or Contributor to approve or reject it. Pending gates from every project are in the **Gates** inbox.

Triggers (schedules and signed webhooks) work as for official packs. See [Triggers and webhooks](triggers-and-webhooks.md). The LLM comes from the project's **Settings → LLM**: the default provider, model and connection, plus a connection for each other provider the pack's agents use (FR-608).

**When a run can't start (FR-610).** Starting a run, approving or rejecting a gate, retrying a stage or submitting an input is refused, and nothing starts, when an agent it would run uses a provider the project has no usable connection for (Ollama and Fake need no key), or a model that isn't available. The message lists each agent with its provider and model and links to the fix: **Open LLM settings**, **Add a key in Connections**, or **Edit {agent}** for a pack agent's model.

## Next

- Give people your workflow: [Publish and share a pack](publish-and-share.md).
- Call it from your own software: [Integrate a workflow](integrate-a-workflow.md).
