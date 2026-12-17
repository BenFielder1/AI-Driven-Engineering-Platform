import { Bell, Bot, Braces, ChartLine, FlaskConical, KeyRound, Mail, MessageSquare, Sparkles, Users, Webhook, type LucideIcon } from 'lucide-react'

import { cn } from '../../lib/utils'
import { brandIcons, type BrandIconSlug } from './brand-icon-paths'

/**
 * FR-594: neutral icons for brands without a usable official mark (Simple Icons doesn't carry OpenAI, xAI, Slack or
 * Microsoft Teams), and for things that aren't brands. Never a lookalike logo.
 */
export type NeutralIcon = 'openai' | 'xai' | 'slack' | 'teams' | 'email' | 'webhook' | 'in-app' | 'market' | 'api' | 'oauth' | 'fake'

const neutralIcons: Record<NeutralIcon, LucideIcon> = {
  openai: Sparkles,
  xai: Bot,
  slack: MessageSquare,
  teams: Users,
  email: Mail,
  webhook: Webhook,
  'in-app': Bell,
  market: ChartLine,
  api: Braces,
  oauth: KeyRound,
  fake: FlaskConical,
}

export type ProviderIconSpec = { brand: BrandIconSlug } | { generic: NeutralIcon }

/**
 * FR-222, FR-594: a provider's mark, used by both the app and the marketing site. Brand marks are Simple Icons path data
 * in `currentColor` (so they work in both themes); brands without one get a neutral icon. Always decorative: the
 * provider's name is the text next to it.
 */
export function ProviderIcon({ icon, className }: { icon: ProviderIconSpec; className?: string }) {
  const classes = cn('size-4 shrink-0', className)
  if ('generic' in icon) {
    const Icon = neutralIcons[icon.generic]
    return <Icon aria-hidden="true" focusable="false" className={classes} />
  }
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false" className={classes} fill="currentColor">
      <path d={brandIcons[icon.brand]} />
    </svg>
  )
}

/** The mark for an LLM provider the app offers (`LlmProvider`, FR-598); OpenAI and xAI have no usable official mark. */
export const llmProviderIcons = {
  anthropic: { brand: 'anthropic' },
  openai: { generic: 'openai' },
  gemini: { brand: 'gemini' },
  xai: { generic: 'xai' },
  mistral: { brand: 'mistral' },
  openrouter: { brand: 'openrouter' },
  ollama: { brand: 'ollama' },
  fake: { generic: 'fake' },
} as const satisfies Record<string, ProviderIconSpec>

/** The mark for a notification channel type; Slack and Teams have no usable official mark. */
export const channelIcons = {
  email: { generic: 'email' },
  slack: { generic: 'slack' },
  teams: { generic: 'teams' },
  webhook: { generic: 'webhook' },
  'in-app': { generic: 'in-app' },
} as const satisfies Record<string, ProviderIconSpec>
