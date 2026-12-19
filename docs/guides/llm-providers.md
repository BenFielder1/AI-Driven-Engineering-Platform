---
title: LLM providers
parent: Guides
nav_order: 14
---

# LLM providers

Tevrin works with six hosted providers: Anthropic, OpenAI, Google Gemini, xAI Grok, Mistral and OpenRouter (FR-598). Each needs a user connection (Settings → Connections → LLM providers) or an allowed system key. A new project gets the configured `Llm:DefaultProvider` when it is enabled and usable by its creator, else the first usable provider in the order Anthropic, OpenAI, Gemini, xAI, Mistral, OpenRouter, Ollama, Fake (SPEC §4.24). Providers can be turned off per deployment with `Llm__Providers__<Name>__Enabled=false`; Railway turns off Ollama and Fake (FR-157).

| Provider | Where to get a key | Notes |
| --- | --- | --- |
| Anthropic | [Claude Console](https://console.anthropic.com/settings/keys) | Key starts with `sk-ant-` |
| OpenAI | [OpenAI dashboard](https://platform.openai.com/api-keys) | Key starts with `sk-`; runs on the Responses API |
| Google Gemini | [Google AI Studio](https://aistudio.google.com/apikey) | A Gemini API key, sent in a header, never in the address |
| xAI Grok | [xAI Console](https://console.x.ai) | Key starts with `xai-` |
| Mistral | [Mistral console](https://console.mistral.ai/api-keys) | |
| OpenRouter | [OpenRouter](https://openrouter.ai/settings/keys) | Key starts with `sk-or-`; hundreds of models, no default, so pick one |

**Choosing a model.** The model pickers in project Settings → LLM and the new-project wizard list the models your key can use: Tevrin's catalog first (★ recommended), then the provider's other models by id. Type to search, for example `glm` in an OpenRouter list, or enter any id the provider accepts. Each model shows its context window and price per million tokens, or "Cost unknown" when no price is known. A model retiring within 30 days shows "Retires {date}", and one past its date shows "Retired", in the pickers and next to the project's current model. Tevrin never switches a model for you. The list is kept for an hour. The pack builder's agent editor lists Tevrin's catalog for every provider, with the same flags, rather than the models a key can use.

Ollama is a local development option: it runs open models on an Ollama server next to your dev loop or cluster, with no key. The hosted service doesn't offer it, and the marketing site doesn't list it (FR-596).

| Setting | How |
| --- | --- |
| Anthropic | `Llm__Providers__Anthropic__ApiKey` |
| OpenAI | `Llm__Providers__OpenAI__ApiKey` |
| Ollama | `Llm__Providers__Ollama__BaseUrl` (no key). From the cluster it defaults to `http://host.docker.internal:11434` |
| Default provider | `Llm__DefaultProvider` (`anthropic`, `openai`, `ollama`, `fake`) |
| Per project | Settings, LLM tab: provider, model per agent and an optional per-project API key (encrypted, used only for that provider). Base URLs are system-only |

Default model IDs (from `appsettings.json`):

| Provider | Default model |
| --- | --- |
| Anthropic | `claude-opus-5-5` |
| OpenAI | `gpt-6.2-sol` |
| Ollama | `qwen2.5-coder` |
| Fake | `fake-1` |

A project starts with its provider's default model (`Llm__Providers__<Name>__DefaultModel`). Every agent, including refinement, tracker import and the stack agents, uses the project's default model unless a user picks another model for that agent in the project's settings (LLM tab). The per-agent deployment settings `Llm__Providers__<Name>__Models__<Agent>` were removed in 1.1.0 (FR-606); a leftover value is ignored, so you can delete it. A run's cost uses the catalog's price for its model on the run's date, then `Llm:Pricing:<model-id>` (add an entry for a model the catalog doesn't price, for example `Llm__Pricing__gpt-6-astra__InputPerMTok`); with neither, the run shows "Cost unknown". OpenRouter runs use the cost OpenRouter reports with each answer. Ollama and Fake runs cost $0. A project token budget caps total tokens.

**Usage and cost on run pages (FR-605).** Each agent run splits its input tokens into uncached input, input read from the provider's prompt cache and input written to it, next to its output tokens, the cached share ("76.9% of input from cache") and its cost. Cost follows SPEC §4.134: uncached × input price + cached × cached price + written × write price + output × output price. A run on a model with no price shows "Cost unknown", never $0.00. A run's header shows its totals; when some of its agent runs have an unknown cost, the cost reads "≥ $x" (or "Cost unknown" when nothing was priced) with "Includes N runs with unknown cost". Token budgets still count every token, cached or not.
