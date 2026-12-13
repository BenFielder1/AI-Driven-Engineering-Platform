import { Check, Copy } from 'lucide-react'
import { useEffect, useState } from 'react'

import { buttonClasses } from '../../../components/ui/button-classes'
import { cn } from '../../../lib/utils'
import { setupPrompt, setupPromptCopy } from '../content/setup-prompt'

type CopyState = 'idle' | 'copied' | 'failed'

/**
 * FR-563: **Copy setup prompt** copies the plain-text prompt for a coding agent (content/setup-prompt.ts) with
 * `navigator.clipboard`. The result is announced in a polite live region next to the button ("Copied"), and resets
 * after 2 seconds. Used in the home page's developers section and on /product/developers.
 */
export function SetupPromptButton({ className }: { className?: string }) {
  const [state, setState] = useState<CopyState>('idle')

  useEffect(() => {
    if (state === 'idle') {
      return undefined
    }
    const timer = window.setTimeout(() => {
      setState('idle')
    }, 2000)
    return () => {
      window.clearTimeout(timer)
    }
  }, [state])

  async function copy() {
    try {
      await navigator.clipboard.writeText(setupPrompt)
      setState('copied')
    } catch {
      setState('failed')
    }
  }

  return (
    <span className={cn('inline-flex flex-wrap items-center gap-3', className)}>
      <button
        type="button"
        onClick={() => {
          void copy()
        }}
        className={buttonClasses('secondary')}
        data-testid="copy-setup-prompt"
      >
        {state === 'copied' ? <Check aria-hidden="true" className="size-4" /> : <Copy aria-hidden="true" className="size-4" />}
        {setupPromptCopy.button}
      </button>
      <span role="status" aria-live="polite" className="text-sm text-muted-foreground">
        {state === 'copied' ? setupPromptCopy.copied : state === 'failed' ? setupPromptCopy.failed : ''}
      </span>
    </span>
  )
}
