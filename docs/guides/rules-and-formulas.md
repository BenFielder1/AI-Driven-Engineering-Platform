---
title: Rules and formulas
parent: Guides
nav_order: 2
---

{% raw %}

# Rules and formulas

This guide is for pack authors. It shows how to write a rule: a small YAML file that checks an output, computes an artifact or reads a web API. You build one of each, step by step. The lists of check kinds and functions are in the generated [Rules and formulas reference](../reference/rules.md). This guide doesn't repeat them.

Rules are part of a [pack](pipelines-and-packs.md). A pack in an engine project holds them as components, edited on the **Rules** page. The official packs keep theirs as `*.rule.yaml` files.

## What a rule is

A rule has a `key`, a `type` and, optionally, a `title`. The type decides what it does.

| Type | Does | Named from a stage as |
| --- | --- | --- |
| `check` | Returns findings, as plain text. No findings means it passes | `{ rule: <key> }` under `validate`, `requires` or `veto`, and in `conversation.stop` and `aggregate.disagreement` |
| `compute` | Writes an artifact from its inputs. It makes no model call | `compute: <key>` on a stage |
| `fetch` | Makes up to 3 HTTPS `GET` requests and shapes the answers into an artifact | `fetch: <key>` on a stage |

A rule is deterministic. It has no clock, no randomness and no loops. Given the same inputs it gives the same result. Its expressions are written in the formula language, whose functions are in the [reference](../reference/rules.md).

A check on a `veto` or `requires` vetoes or blocks when it returns any finding. A check on a `validate` rejects the attempt, and the findings go back to the agent as feedback. No validator agent runs for a rejected attempt. A `disagreement` check stores its findings as a warning.

## Declared inputs

A rule lists what it reads under `inputs:`, as `name: source`. The engine resolves each one and hands the rule a value. A rule holds at most 20 inputs.

| Source | Value |
| --- | --- |
| `output` | The stage's output, parsed when it is JSON |
| `{ artifact: <key> }` | The run's current version. Add `version: pinned` for the pinned project-scope version, or `version: all` for every locked or superseded version in order. Add `optional: true` to allow `null` |
| `{ from_runs: { pipeline, artifact, window, status, with_outcomes } }` | The windowed list of other runs: items `{ label, content, outcomes? }` |
| `aggregate` | The branch outputs: items `{ label, content }` |
| `outcomes` | The run's current scores: items `{ metric, branch, value, score }` |
| `run` | `{ id, startedAt }` |
| `now` | The engine's clock, as an ISO string |
| `{ validator_warnings: <artifact key> }` | The warnings the validator agents recorded for that artifact's current version |

A missing optional input is `null`. A missing required input fails the stage with `SOURCE_ARTIFACT_MISSING`. A place that can't supply an input is `DEF_RULE_INPUT`: `aggregate` outside an aggregating stage, or `output` on a `requires`.

A compiled guard or handler can declare the same inputs where a definition names it. The Impulse coach guard does this from `impulse-coach` version 2:

```yaml
validate:
  - guard: coach.velocity-load-rules
    inputs:
      athlete_profile: { artifact: athlete_profile, version: pinned, optional: true }
      session_logs: { artifact: session_log, version: all }
```

A handler stage uses `handler: { name: <name>, inputs: { … } }`. A guard or handler with no `inputs:` gets what it got in 0.9.0.

## Walkthrough 1: a check

Goal: an agent writes a draft of claims. Each claim must cite a fact, and every cited fact must exist in the research notes.

**Step 1. Declare the inputs.** The draft is the stage's own `output`. The notes are an artifact of the run.

```yaml
key: claims-cited
type: check
title: Every claim cites a real fact
inputs:
  draft: output
  notes: { artifact: research_notes }
```

**Step 2. Add the checks.** A check has a `kind`, an optional `id`, an optional `when` and a `message`. `each` and `references` both go over the claims. In a message, `{path}` is the item's place in the document and `{id}` is the missing id.

```yaml
checks:
  - id: C1
    kind: each
    over: draft.claims
    as: c
    that: size(c.factIds) > 0
    message: "{path} cites no fact"
  - id: C2
    kind: references
    over: draft.claims
    as: c
    ids: c.factIds
    in: notes.facts.map(f, f.id)
    message: "{path} cites {id}, which isn't in the research notes"
```

Findings come out in check order, then document order. Each reads `<id>: <message>`.

**Step 3. Add examples.** An example is `{ name, inputs, findings }`. It is a test. A rule holds up to 20.

```yaml
examples:
  - name: all claims cite known facts
    inputs:
      draft: { claims: [ { text: Sales rose, factIds: [f1] } ] }
      notes: { facts: [ { id: f1, claim: Sales rose 4% } ] }
    findings: []
  - name: no fact, and an unknown fact
    inputs:
      draft:
        claims:
          - { text: Sales rose, factIds: [f1] }
          - { text: Costs fell, factIds: [] }
          - { text: Margins grew, factIds: [f9] }
      notes: { facts: [ { id: f1, claim: Sales rose 4% } ] }
    findings:
      - "C1: claims[1] cites no fact"
      - "C2: claims[2] cites f9, which isn't in the research notes"
```

**Step 4. Test it.** Open the **Rules** page and select the rule. In the **Test the rule** panel, choose **Run it on** a saved example, or paste your own sample inputs, then select **Run test**. The panel shows the findings, the expected findings and the value of each formula. A formula error shows with its position. A Contributor can test.

Saving also runs every example. If one no longer matches, you get `RULE_EXAMPLE_FAILED` naming the rule and the example, and the pack can't run or be published (409 `PACK_INVALID`).

**Step 5. Name it.** In YAML, add the rule to an agent stage:

```yaml
- id: draft
  agent: { key: drafter, prompt: drafter }
  inputs: [research_notes]
  output: claims_draft
  validate:
    - { rule: claims-cited }
```

In the canvas, select the agent node. In the inspector, tick the rule under **Validation rules**. **Veto rules** and **Requirement rules** work the same way. Entries the compiler can't use are `DEF_PARSE`.

## Walkthrough 2: a computation

Goal: write an `order_total` artifact from an `order`, so the arithmetic isn't left to a model.

**Step 1. Declare the inputs.**

```yaml
key: order-total
type: compute
title: Order total
inputs:
  order: { artifact: order }
```

**Step 2. Name intermediate values with `let`.** Names are worked out in order, once each. A later one may use the ones above it. A computation has at most 50.

```yaml
let:
  subtotal: sum(order.lines.map(l, l.qty * l.price))
  discount: 'subtotal >= 100 ? round(subtotal * 0.1, 2) : 0'
```

**Step 3. Describe the output.** `output.value` is a tree. Its leaves are formulas. Keys are written in the order given. `format` is `indented` (2 spaces) or `compact`.

```yaml
output:
  format: compact
  value:
    subtotal: subtotal
    discount: discount
    total: subtotal - discount
```

All the formulas of one rule share one budget of 100,000 steps.

Two optional fields refuse or pause the stage. `fail_when: { when, message }` fails the stage with the message when `when` is true. `wait_when` is for a follow-up stage: while it is true the check records `Waiting`. A follow-up can also list `outcomes: [{ metric, value, when }]`, recorded once when the check finishes.

**Step 4. Add an example.** A computation example has `inputs` and the expected `output`.

```yaml
examples:
  - name: ten per cent off at 100 or more
    inputs:
      order: { lines: [ { qty: 2, price: 30 }, { qty: 1, price: 45.50 } ] }
    output: { subtotal: 105.5, discount: 10.55, total: 94.95 }
```

The sum is 60 + 45.5 = 105.5. The discount is 10.55, and the total 94.95. A decimal keeps the scale it was written with, so the **Output** box shows `subtotal` as `105.50`, because `45.50` has two places. An example compares numbers by value, so `105.5` still matches. Use `fixed(x, places)` or `round(x, places)` to set the scale yourself.

**Step 5. Test it.** Use the same **Test the rule** panel. The **Output** box shows what the rule writes. An example whose output differs gives `RULE_EXAMPLE_FAILED`.

**Step 6. Name it.** In YAML, a stage uses `compute:` where a handler stage uses `handler:`:

```yaml
- id: total
  compute: order-total
  inputs: [order]
  output: order_total
```

In the canvas, use the **Palette** entry **Add Compute node**, then choose the rule in the inspector's **Compute rule** field. For a real one, see the `fit-score` rule in `backend/src/Tevrin.Packs/Packs/careers/rules/fit-score.rule.yaml`.

## Walkthrough 3: a data source

Goal: read an exchange rate from a web API into a `rate` artifact.

**Step 1. Declare the inputs and the base.** A user pack's `base` is fixed `https://` text, so its hosts can be confirmed. It has no placeholders and no query.

```yaml
key: exchange-rate
type: fetch
title: Exchange rate
inputs:
  request: { artifact: rate_request }
base: "https://api.rates.example"
```

**Step 2. Add the requests.** A data source makes 1 to 3 `GET` requests, in order. Each has a `name`, a `path` that starts with `/`, optional `params`, optional `headers` and optional `not_found` statuses.

```yaml
requests:
  - name: rate
    path: "/v1/latest/{currency}"
    params: { currency: upper(request.currency) }
    headers:
      X-Api-Key: 'secret("RATES_KEY")'
    not_found: [404]
```

- The URL is `base` plus `path`. `{name}` placeholders fill the path and query only, from `params`. Values are percent-encoded. A value of `.` or `..` is refused.
- A header value is fixed text or `secret("NAME")`. A credential header must use a secret. Header names are unique, ignoring case.
- A status in `not_found` (400 to 599) becomes `FETCH_NOT_FOUND`.
- Each response must be JSON. It is available to later requests and to `shape` under its `name`.

**Step 3. Shape the output.** `shape` is a tree of formulas, as `output.value` is. With no `shape`, the output is `{ <name>: <response> }` for each request.

```yaml
shape:
  currency: rate.currency
  perUsd: rate.value
```

**Step 4. Add an example.** A data source example runs offline. It gives the `inputs`, the recorded `responses` by request name, and the expected `output`. No request is sent.

```yaml
examples:
  - name: euro
    inputs: { request: { currency: eur } }
    responses: { rate: { currency: EUR, value: 0.92 } }
    output: { currency: EUR, perUsd: 0.92 }
```

**Step 5. Set the secret.** The pack needs a secret named `RATES_KEY`. See [Secrets for data sources](#secrets-for-data-sources).

**Step 6. Test it.** On the **Rules** page, an example runs offline with its `responses`. Pasted inputs send real requests, under the same safeguards as the tool tester. Both are in the next list.

- The same rate limit as the tool tester (`ToolTestPerMinute`), then 429 `RATE_LIMITED`.
- The same address checks. An address that isn't allowed is `TOOL_CALL_BLOCKED`, and no request is sent.
- An audit event, `PACK_RULE_TESTED`, naming the rule, host, outcome and error code.
- Secret values are redacted from the output and the trace.

**Step 7. Name it.** In YAML:

```yaml
- id: rate
  fetch: exchange-rate
  inputs: [rate_request]
  output: rate
```

In the canvas, use the **Palette** entry **Add Data source node**, then choose the rule in the inspector's **Data source rule** field. A pipeline has at most 10 fetch stages. A fetch needs no approval, because it only reads.

## Secrets for data sources

A secret a data source names is a use of that secret, like a tool's. Setting its value confirms the data source's host. A secret value is sent only to a host an Owner has confirmed. The secret shows in the pack's list of uses, and the readiness check flags it when unset. Values are redacted from the run log, the stored artifact and the tester.

In an app workspace, which value a run uses depends on the secret's `provided_by` and on what the consumer set. A secret that isn't usable refuses the run with 409 `SECRET_REQUIRED`.

Official packs differ in two ways:

- `base` may be `secret("NAME")`, so an operator can point a desk at another base URL.
- A value comes from instance configuration, `Packs:Official:<packId>:Secrets:<NAME>`. The older `MarketData:Alpaca:*` and `MarketData:Polymarket:BaseUrl` settings still work.

An official rule may also set `error_codes: { not_found, unavailable }` to map the `FETCH_*` codes to the pack's own, such as `MARKET_DATA_NOT_FOUND`. A user pack rule with `error_codes` is `DEF_USER_PACK_FIELD`.

## Limits

| What | Limit |
| --- | --- |
| Rules in a pack | 60 |
| Checks in a rule | 20 |
| Inputs in a rule | 20 |
| Examples in a rule | 20, and 256 KB in all |
| Rule definition | 64 KB as JSON |
| `let` names in a computation | 50 |
| Requests in a data source | 3 |
| Fetch stages in a pipeline | 10 |
| Formula source | 2,000 characters |
| Formula nesting depth | 32 |
| Expression tree height | 256 levels |
| Steps in one evaluation | 100,000 (shared by all formulas of a rule) |
| Work in one evaluation | 10,000,000 units (characters read or built, list items built) |
| A string | 100,000 characters |
| A formula's result | 256 KB as JSON |
| A value a formula builds | 1 MB as JSON |
| `range(n)` | 10,000 items |
| A check's message template | 500 characters (`FORMULA_LIMIT` when saved) |
| A finding's text once built | 1,000 characters, cut and ended with `…` |
| Findings from one rule | 500 |
| `matches` pattern | 500 characters, 100 ms, non-backtracking |
| A request | 10 s a try, 2 retries on a timeout or a 5xx, 2 MB response |

Going over a formula limit at run time is `FORMULA_LIMIT`. The count and size limits give different codes:

| Limit | Code |
| --- | --- |
| Checks in a rule, examples in a rule, examples' total size | 409 `LIMIT_EXCEEDED`, naming the limit, when you save the rule on the Rules page. In a pack file you import, more than 20 checks is `DEF_PARSE` |
| More than 20 inputs, more than 50 `let` names, more than 3 requests, a rule definition over 64 KB | `DEF_PARSE` |
| A message template over 500 characters, more than 500 findings | `FORMULA_LIMIT` |

## Error codes

| Code | When |
| --- | --- |
| `FORMULA_SYNTAX` | The formula doesn't parse, or a call has the wrong number of arguments. Found when the rule is saved, with a position |
| `FORMULA_UNKNOWN_NAME` | The formula uses a name or function that doesn't exist, such as `eval`. Found when the rule is saved |
| `FORMULA_EVAL` | At run time: arithmetic on a non-number, division by zero, or a macro on a non-list |
| `FORMULA_LIMIT` | At run time: a limit above was reached |
| `DEF_PARSE` | The rule's shape is wrong, such as an unknown key or kind, or a missing parameter |
| `DEF_RULE_INPUT` | A rule of the wrong type, or an input the place can't supply |
| `DEF_USER_PACK_FIELD` | A user pack used an official-only field, such as `error_codes` |
| `RULE_EXAMPLE_FAILED` | An example's expected findings or output differ from the rule's. The pack then can't run or be published (`PACK_INVALID`) |
| `SOURCE_ARTIFACT_MISSING` | A required input has no artifact |
| `FETCH_NOT_FOUND` | A request answered with a status listed in `not_found` |
| `FETCH_UNAVAILABLE` | A request timed out, failed after retries, was too large, or wasn't JSON |
| `TOOL_CALL_BLOCKED` | A request targeted an address that isn't allowed |
| `SECRET_REQUIRED` | A secret isn't set, or isn't confirmed for a host |

In a check, `FORMULA_EVAL` and `FORMULA_LIMIT` become a finding, `<rule key>: <error>`, and the attempt is rejected. In a computation or data source they fail the stage. The full table is in the [error codes reference](../reference/error-codes.md).

## Where to go next

- The [Rules and formulas reference](../reference/rules.md) lists every check kind and function, with examples. CI regenerates it from the code.
- The `rules/*.rule.yaml` files in each official pack are working examples. `fit-threshold` is a check, `fit-score` a computation. Each also holds its examples.
- [Pipelines and packs](pipelines-and-packs.md) covers definitions and pack building.

{% endraw %}
