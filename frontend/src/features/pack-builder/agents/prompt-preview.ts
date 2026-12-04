/**
 * FR-453: the prompt preview, rendered in the browser with sample values. It follows the engine's template rules
 * (PromptTemplate): placeholders are `{{UPPER_SNAKE}}`, a trailing `?` makes one optional (empty when absent), and the
 * line `<!-- user -->` splits the system prompt from the first user message. Nothing is sent to a model.
 */

export interface Placeholder {
  name: string
  optional: boolean
}

const PLACEHOLDER = /\{\{([A-Z][A-Z0-9_]*)(\?)?\}\}/g
export const USER_MARKER = '<!-- user -->'

/** The prompt's placeholders, each name once (required wins over optional), in order of first use. */
export function placeholdersOf(prompt: string): Placeholder[] {
  const found = new Map<string, Placeholder>()
  for (const match of prompt.matchAll(PLACEHOLDER)) {
    const name = match[1] ?? ''
    const optional = match[2] === '?'
    const seen = found.get(name)
    if (!seen) {
      found.set(name, { name, optional })
    } else if (!optional) {
      seen.optional = false
    }
  }
  return [...found.values()]
}

export interface PromptPreview {
  system: string
  /** The first user message, or `null` when the prompt has no `<!-- user -->` line. */
  user: string | null
  /** Required placeholders with no sample value (left as written in the preview). */
  missing: string[]
}

/** Fills the placeholders with `values` (blank counts as absent): optional ones render empty, required ones stay. */
export function renderPreview(prompt: string, values: Readonly<Record<string, string>>): PromptPreview {
  const missing = new Set<string>()
  const filled = prompt.replace(PLACEHOLDER, (whole, name: string, optional: string | undefined) => {
    const value = values[name]
    if (value !== undefined && value.trim() !== '') {
      return value
    }
    if (optional === '?') {
      return ''
    }
    missing.add(name)
    return whole
  })
  const at = filled.indexOf(USER_MARKER)
  return {
    system: (at < 0 ? filled : filled.slice(0, at)).trim(),
    user: at < 0 ? null : filled.slice(at + USER_MARKER.length).trim(),
    missing: [...missing],
  }
}
