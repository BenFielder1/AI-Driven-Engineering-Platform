/** FR-610: the copy of a run start (or LLM settings change) refused for its agents' LLM. Import from `@/lib/errors`. */
import { llmProviderLabels } from "../llm-providers";
import { ApiError, type RefusedAgent } from "./api-error";

/** The two refusal codes that name agents (§6, FR-610). */
export type LlmRefusalCode = "PROVIDER_NOT_CONFIGURED" | "MODEL_UNAVAILABLE";

/**
 * An agent's name from its key: a Build agent's (`code_review` → "Code review") or a pack agent's
 * (`market-researcher` → "Market researcher"). The keys are lower-case snake or kebab case.
 */
export function agentKeyLabel(key: string): string {
  const words = key.replaceAll(/[-_]+/g, " ").trim();
  return words === "" ? key : `${words.charAt(0).toUpperCase()}${words.slice(1)}`;
}

/** A provider's name from its wire value ("openai" → "OpenAI"); an unknown value is shown as it is. */
export function providerLabel(provider: string): string {
  return Object.hasOwn(llmProviderLabels, provider) ? llmProviderLabels[provider as keyof typeof llmProviderLabels] : provider;
}

/** The refusal of `error` when it is PROVIDER_NOT_CONFIGURED or MODEL_UNAVAILABLE with the agents it names; else `null`. */
export function llmRefusal(error: unknown): { code: LlmRefusalCode; agents: readonly RefusedAgent[] } | null {
  if (!(error instanceof ApiError) || error.agents.length === 0) {
    return null;
  }
  return error.errorCode === "PROVIDER_NOT_CONFIGURED" || error.errorCode === "MODEL_UNAVAILABLE"
    ? { code: error.errorCode, agents: error.agents }
    : null;
}

/**
 * One line per agent: MODEL_UNAVAILABLE uses §6's copy, "{model} isn't available. Choose another model for {agent}.";
 * PROVIDER_NOT_CONFIGURED says "{agent} runs on {provider}, which has no usable connection in this project."
 */
export function llmRefusalLine(code: LlmRefusalCode, a: RefusedAgent): string {
  const agent = agentKeyLabel(a.agent);
  return code === "MODEL_UNAVAILABLE"
    ? `${a.model} isn't available. Choose another model for ${agent}.`
    : `${agent} runs on ${providerLabel(a.provider)}, which has no usable connection in this project.`;
}

/** The whole refusal as one message (the agents' lines joined), or `null` when `error` isn't one. */
export function llmRefusalMessage(error: unknown): string | null {
  const refusal = llmRefusal(error);
  return refusal ? refusal.agents.map((a) => llmRefusalLine(refusal.code, a)).join(" ") : null;
}
