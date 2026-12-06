import { Check, Copy } from 'lucide-react'
import { useEffect, useId, useRef, useState, type ReactNode, type RefObject } from 'react'

import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { cn } from '../../lib/utils'

type CopyState = 'idle' | 'copied' | 'failed'

const valueClass =
  'min-h-10 w-full min-w-0 rounded-md border border-field-border bg-background px-3 py-2 font-mono text-sm text-foreground'

/**
 * A read-only value with a copy button (FR-476). The result is announced in a polite live region; when the clipboard
 * is unavailable the value is selected so it can be copied by hand. `multiline` shows a request snippet in a scrollable,
 * keyboard-focusable block.
 */
export function CopyField({
  label,
  value,
  copyLabel,
  multiline = false,
  hint,
  className,
}: {
  label: string
  value: string
  /** The button's accessible name, e.g. "Copy client id". */
  copyLabel: string
  multiline?: boolean
  hint?: ReactNode
  className?: string
}) {
  const id = useId()
  const [state, setState] = useState<CopyState>('idle')
  const inputRef = useRef<HTMLInputElement>(null)
  const preRef = useRef<HTMLPreElement>(null)

  useEffect(() => {
    if (state !== 'copied') {
      return undefined
    }
    const timer = window.setTimeout(() => {
      setState('idle')
    }, 4000)
    return () => {
      window.clearTimeout(timer)
    }
  }, [state])

  function selectValue() {
    if (inputRef.current) {
      inputRef.current.select()
      return
    }
    const pre = preRef.current
    const selection = window.getSelection()
    if (pre && selection) {
      const range = document.createRange()
      range.selectNodeContents(pre)
      selection.removeAllRanges()
      selection.addRange(range)
    }
  }

  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setState('copied')
    } catch {
      selectValue()
      setState('failed')
    }
  }

  return (
    <div className={cn('flex min-w-0 flex-col gap-1', className)}>
      <span id={`${id}-label`} className="text-sm font-medium">
        {multiline ? label : <label htmlFor={`${id}-value`}>{label}</label>}
      </span>
      {hint && <div className="text-sm text-muted-foreground">{hint}</div>}
      <div className={cn('flex min-w-0 gap-2', multiline ? 'flex-col items-start' : 'flex-col sm:flex-row sm:items-center')}>
        {multiline ? (
          <pre
            ref={preRef}
            tabIndex={0}
            aria-labelledby={`${id}-label`}
            className={cn(valueClass, 'max-w-full overflow-x-auto whitespace-pre')}
          >
            <code>{value}</code>
          </pre>
        ) : (
          <input
            ref={inputRef}
            id={`${id}-value`}
            readOnly
            value={value}
            autoComplete="off"
            spellCheck={false}
            onFocus={(e) => {
              e.currentTarget.select()
            }}
            className={valueClass}
          />
        )}
        <Button variant="secondary" aria-label={copyLabel} onClick={() => void copy()} className="shrink-0">
          {state === 'copied' ? <Check className="size-4" aria-hidden /> : <Copy className="size-4" aria-hidden />}
          Copy
        </Button>
      </div>
      <p role="status" aria-live="polite" className="min-h-5 text-sm text-muted-foreground">
        {state === 'copied' && 'Copied to the clipboard.'}
        {state === 'failed' && "Couldn't copy automatically. The text is selected: copy it by hand."}
      </p>
    </div>
  )
}

/**
 * A secret shown once (FR-473, FR-475, FR-476, SPEC §7): a warning that it won't be shown again, its fields with copy
 * buttons, and an explicit "I've saved it" step. Focus moves to its heading when it appears, and back to
 * `returnFocusRef` when it is dismissed. The values live only in the
 * caller's component state: leaving the page drops them.
 */
export function ShownOnce({
  title,
  warning,
  doneLabel = "I've saved it",
  onDone,
  returnFocusRef,
  children,
}: {
  title: string
  warning: string
  doneLabel?: string
  onDone: () => void
  /** Where focus goes after "I've saved it" (the control that opened this view), so it never falls to <body>. */
  returnFocusRef?: RefObject<HTMLElement | null>
  children: ReactNode
}) {
  const titleId = useId()
  const headingRef = useRef<HTMLHeadingElement>(null)
  useEffect(() => {
    headingRef.current?.focus()
  }, [])
  return (
    <Alert tone="warning" className="flex flex-col gap-3">
      <section aria-labelledby={titleId} className="flex flex-col gap-3">
        <h2 id={titleId} ref={headingRef} tabIndex={-1} className="text-lg font-semibold outline-none focus-visible:ring-2">
          {title}
        </h2>
        <p className="font-medium">{warning}</p>
        {children}
        <div>
          <Button
            onClick={() => {
              onDone()
              // After the re-render: the target may only appear once this view is gone.
              window.requestAnimationFrame(() => {
                returnFocusRef?.current?.focus()
              })
            }}
          >
            {doneLabel}
          </Button>
        </div>
      </section>
    </Alert>
  )
}
