import { useId, useLayoutEffect, useRef, useState, type KeyboardEvent, type RefObject } from 'react'

import { Button } from '../../../components/ui/button'
import { fieldClass } from '../../../components/ui/field-classes'
import { CatalogueBrowser, EntryHelp } from './catalogue-help'
import { completionContext, helpEntry, suggestionsFor, wordAt, type CheckKind, type CompletionContext, type RuleCatalogue, type Suggestion } from './rule-model'

export interface DefinitionEditorProps {
  id: string
  value: string
  onChange: (value: string) => void
  catalogue: RuleCatalogue | undefined
  /** FR-520: the catalogue didn't load; the editor works without completion and help, and offers Retry. */
  onRetryCatalogue?: (() => void) | undefined
  inputNames: readonly string[]
  readOnly: boolean
  error?: string | undefined
  /** The text area (the editor puts the caret at a problem through it). */
  textareaRef?: RefObject<HTMLTextAreaElement | null>
  /** FR-520: "Add a … check" from a check kind's help. */
  onAddCheck?: (kind: CheckKind) => void
  /** FR-618: the field's label and hint (a template rule's template is edited here too). */
  label?: string
  hint?: string
  rows?: number
  /** FR-618: what the caret is in (a template's `{{ }}` tags); the JSON definition's by default. */
  contextAt?: (text: string, caret: number) => CompletionContext | null
  /** FR-619: the rule type's own definition keys, suggested in a key with their help. */
  keys?: readonly (readonly [string, string])[]
  /** Whether the whole catalogue is offered to browse beside the help (one per page is enough). */
  browse?: boolean
}

/**
 * FR-513, FR-520: the rule definition as JSON text, with completion and inline help from the catalogue. Typing in a
 * formula suggests the rule's inputs and the functions (after `.`, the list macros); in a check's `"kind"` the check
 * kinds; in a key the check keys and parameters. Ctrl+Space asks for suggestions; Up and Down move, Enter or Tab
 * chooses, Escape closes. The help beside it follows the highlighted suggestion, else the word at the caret.
 */
export function DefinitionEditor({
  id,
  value,
  onChange,
  catalogue,
  onRetryCatalogue,
  inputNames,
  readOnly,
  error,
  textareaRef,
  onAddCheck,
  label = 'Definition',
  hint = 'JSON: the rule’s inputs and its checks, in order. Suggestions come as you type in a formula; press Ctrl+Space to ask.',
  rows = 18,
  contextAt = completionContext,
  keys = [],
  browse = true,
}: DefinitionEditorProps) {
  const fallbackRef = useRef<HTMLTextAreaElement | null>(null)
  const own = textareaRef ?? fallbackRef
  const listId = useId()
  const hintId = `${id}-hint`
  const errorId = `${id}-error`
  const [caret, setCaret] = useState(0)
  const [open, setOpen] = useState(false)
  const [asked, setAsked] = useState(false)
  const [active, setActive] = useState(0)
  const [pinned, setPinned] = useState<Suggestion | null>(null)
  const pendingCaret = useRef<number | null>(null)

  useLayoutEffect(() => {
    if (pendingCaret.current !== null && own.current) {
      own.current.setSelectionRange(pendingCaret.current, pendingCaret.current)
      pendingCaret.current = null
    }
  }, [value, own])

  const ctx = contextAt(value, caret)
  const suggestions = open && !readOnly && ctx && catalogue ? suggestionsFor(ctx, catalogue, inputNames, asked, keys) : []
  const shown = suggestions.length > 0
  const current = shown ? suggestions[Math.min(active, suggestions.length - 1)] : undefined
  const word = wordAt(value, caret)
  const keyHelp = keys.find(([name]) => name === word)
  const help =
    current ??
    pinned ??
    (catalogue ? helpEntry(catalogue, word, ctx) : null) ??
    (keyHelp ? { name: keyHelp[0], kind: 'key' as const, insert: keyHelp[0], detail: keyHelp[1] } : null)

  const syncCaret = (el: HTMLTextAreaElement) => {
    setCaret(el.selectionStart)
    setPinned(null)
  }
  const close = () => {
    setOpen(false)
    setAsked(false)
    setActive(0)
  }
  const accept = (s: Suggestion) => {
    if (!ctx) return
    const next = value.slice(0, ctx.start) + s.insert + value.slice(caret)
    const at = ctx.start + s.insert.length
    pendingCaret.current = at
    setCaret(at)
    close()
    onChange(next)
  }
  const onKeyDown = (e: KeyboardEvent<HTMLTextAreaElement>) => {
    if (e.key === ' ' && e.ctrlKey) {
      e.preventDefault()
      setOpen(true)
      setAsked(true)
      setActive(0)
      return
    }
    if (!shown || !current) return
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      const step = e.key === 'ArrowDown' ? 1 : -1
      setActive((a) => (a + step + suggestions.length) % suggestions.length)
    } else if (e.key === 'Enter' || e.key === 'Tab') {
      e.preventDefault()
      accept(current)
    } else if (e.key === 'Escape') {
      e.preventDefault()
      e.stopPropagation()
      close()
    }
  }
  const optionId = (i: number) => `${listId}-option-${String(i)}`

  return (
    <div className="grid gap-3 lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
      <div className="flex min-w-0 flex-col gap-1">
        <label htmlFor={id} className="text-sm font-medium">
          {label}
        </label>
        <p id={hintId} className="text-sm text-muted-foreground">
          {hint}
        </p>
        <textarea
          ref={own}
          id={id}
          rows={rows}
          spellCheck={false}
          autoComplete="off"
          readOnly={readOnly}
          value={value}
          aria-invalid={error ? true : undefined}
          aria-describedby={[hintId, error ? errorId : null].filter(Boolean).join(' ')}
          aria-autocomplete={readOnly ? undefined : 'list'}
          aria-controls={shown ? listId : undefined}
          aria-activedescendant={shown ? optionId(Math.min(active, suggestions.length - 1)) : undefined}
          className={`${fieldClass(Boolean(error))} font-mono text-xs`}
          onChange={(e) => {
            onChange(e.target.value)
            syncCaret(e.target)
            setOpen(true)
            setActive(0)
          }}
          onKeyDown={onKeyDown}
          onKeyUp={(e) => {
            if (['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(e.key)) {
              close()
            }
            if (!['ArrowDown', 'ArrowUp'].includes(e.key) || !shown) syncCaret(e.currentTarget)
          }}
          onClick={(e) => {
            close()
            syncCaret(e.currentTarget)
          }}
          onBlur={close}
        />
        {error && (
          <p id={errorId} className="text-sm text-destructive">
            {error}
          </p>
        )}
        {shown && (
          <ul id={listId} role="listbox" aria-label="Suggestions" className="flex flex-col rounded-md border border-border bg-card py-1 text-sm shadow-sm">
            {suggestions.map((s, i) => (
              <li
                key={`${s.kind}-${s.name}`}
                id={optionId(i)}
                role="option"
                aria-selected={i === active}
                className={`flex cursor-pointer justify-between gap-2 px-2 py-1 ${i === active ? 'bg-muted' : ''}`}
                onMouseDown={(e) => {
                  // Keep the focus (and the caret) in the text.
                  e.preventDefault()
                  accept(s)
                }}
              >
                <code className="font-mono text-xs">{s.name}</code>
                <span className="text-xs text-muted-foreground">{s.kind}</span>
              </li>
            ))}
          </ul>
        )}
        <p className="sr-only" aria-live="polite">
          {shown ? `${String(suggestions.length)} suggestion${suggestions.length === 1 ? '' : 's'}. Up and down to move, Enter to choose.` : ''}
        </p>
      </div>
      <div className="flex min-w-0 flex-col gap-3">
        <section aria-labelledby={`${id}-help`} className="rounded-md border border-border p-3">
          <h3 id={`${id}-help`} className="label mb-1 text-muted-foreground">
            {label === 'Definition' ? 'Help' : `${label}: help`}
          </h3>
          {!catalogue && onRetryCatalogue ? (
            <div role="alert" className="flex flex-col gap-2 text-sm">
              <p>{"Completion and help aren't available: the catalogue didn't load."}</p>
              <div>
                <Button variant="secondary" onClick={onRetryCatalogue}>
                  Retry
                </Button>
              </div>
            </div>
          ) : !catalogue ? (
            <p className="text-sm text-muted-foreground">The catalogue is loading.</p>
          ) : help ? (
            <EntryHelp entry={help} onAddCheck={readOnly ? undefined : onAddCheck} />
          ) : (
            <p className="text-sm text-muted-foreground">Put the caret on a function or check kind, or choose one in the catalogue, to see what it does.</p>
          )}
        </section>
        {catalogue && browse && <CatalogueBrowser catalogue={catalogue} onChoose={setPinned} />}
      </div>
    </div>
  )
}
