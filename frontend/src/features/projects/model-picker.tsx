import { ChevronDown, Star } from 'lucide-react'
import { useEffect, useId, useRef, useState, type KeyboardEvent, type Ref } from 'react'

import { Badge } from '../../components/ui/badge'
import { Button } from '../../components/ui/button'
import { fieldClass } from '../../components/ui/field-classes'
import { errorMessage } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { useLlmConnectionModels, type LlmModel } from '../connections/connections-api'
import {
  filterModels,
  fromCatalog,
  fromConnection,
  modelDetails,
  modelOptionName,
  offeredModels,
  orderModels,
  retirementText,
  type PickerModel,
} from './model-options'
import { limits } from './schemas'

/** The catalog model of `id`, or `undefined` for an id that isn't in the catalog. */
export const catalogModel = (catalog: readonly LlmModel[], id: string) => catalog.find((m) => m.id === id)

/** FR-603: "Retires Jan 6, 2027" (warning) or "Retired" (danger) next to a model; nothing otherwise. */
export function ModelRetirementBadge({ model }: { model: Pick<PickerModel, 'retired' | 'retiringSoon' | 'retiresOn'> | undefined }) {
  const text = model ? retirementText(model) : null
  return text === null || !model ? null : <Badge tone={model.retired ? 'danger' : 'warning'}>{text}</Badge>
}

/** A catalog model in a list that may name several providers (the pack builder). */
export type GroupedCatalogModel = LlmModel & { group?: string }

interface ModelPickerProps {
  /** id of the input (the error-summary link target). */
  id: string
  label: string
  hint?: string | undefined
  /** The provider's catalog (`GET /api/llm/providers`): the list when there is no connection, or it can't be read. */
  catalog: readonly GroupedCatalogModel[]
  /** FR-603: the connection whose key lists the models (`GET /api/me/connections/llm/{id}/models`). */
  connectionId?: string | null | undefined
  /** The model id ('' = none / use the default). Any id can be typed. */
  value: string
  onChange: (value: string) => void
  onBlur?: () => void
  error?: string | undefined
  /** What '' means (per-agent overrides: "Use the default model"); offered as the list's first option. */
  emptyLabel?: string
  /**
   * Whether this picker shows the connection list's loading and error notes (default true). A form with several
   * pickers on one connection shows them once, on its first picker; the others fall back to the catalog quietly.
   */
  showListStatus?: boolean
  ref?: Ref<HTMLInputElement>
}

type Option = { kind: 'empty' } | { kind: 'model'; model: PickerModel }

/**
 * FR-159, FR-603: the shared model picker, an editable combobox (WAI-ARIA combobox with a listbox popup). The list is
 * the models the connection's key can use when there is a connection (catalog models first, ★ recommended, then the
 * others by id; kept an hour), else the provider's catalog. Typing searches id and name (OpenRouter lists hundreds),
 * and the typed text is the value, so any id the provider accepts can be entered. Each model shows its context, its
 * price ("Cost unknown" when there is none, never 0) and "Retires {date}" or "Retired". Older catalog models aren't
 * offered, but the chosen one stays shown with its flag.
 */
export function ModelPicker({
  id,
  label,
  hint,
  catalog,
  connectionId,
  value,
  onChange,
  onBlur,
  error,
  emptyLabel,
  showListStatus = true,
  ref,
}: ModelPickerProps) {
  const listed = useLlmConnectionModels(connectionId)
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [active, setActive] = useState(0)
  /** True once the user moved through the list with the arrows (or opened it with them); typing resets it. */
  const [moved, setMoved] = useState(false)
  const inputRef = useRef<HTMLInputElement | null>(null)
  const listId = useId()

  const source =
    connectionId && listed.data ? listed.data.models.map(fromConnection) : catalog.map((m) => fromCatalog(m, m.group))
  const models = orderModels(source)
  const selected = models.find((m) => m.id === value.trim())
  const visible = filterModels(offeredModels(models, value), query)
  const options: Option[] = [
    ...(emptyLabel !== undefined && query.trim() === '' ? [{ kind: 'empty' } as const] : []),
    ...visible.map((model) => ({ kind: 'model', model }) as const),
  ]
  const shown = open && options.length > 0
  /** -1: nothing highlighted (after typing, until an arrow key). */
  const activeIndex = Math.min(active, options.length - 1)
  const optionId = (i: number) => `${id}-option-${String(i)}`

  // Keep the highlighted option in view as the arrows move through a long list (OpenRouter's).
  useEffect(() => {
    if (shown && activeIndex >= 0) {
      document.getElementById(`${id}-option-${String(activeIndex)}`)?.scrollIntoView({ block: 'nearest' })
    }
  }, [id, shown, activeIndex])

  const hintId = hint ? `${id}-hint` : undefined
  const errorId = error ? `${id}-error` : undefined
  const flagged = selected !== undefined && retirementText(selected) !== null
  const summaryId = selected ? `${id}-model` : undefined
  const describedBy = [hintId, flagged ? summaryId : undefined, errorId].filter(Boolean).join(' ') || undefined

  const openList = () => {
    setQuery('')
    setMoved(false)
    setActive(Math.max(0, options.findIndex((o) => (o.kind === 'empty' ? value === '' : o.model.id === value))))
    setOpen(true)
  }
  const close = () => {
    setOpen(false)
    setQuery('')
  }
  const choose = (option: Option) => {
    onChange(option.kind === 'empty' ? '' : option.model.id)
    close()
  }

  const onKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
      e.preventDefault()
      if (!open) {
        openList()
        setMoved(true)
        return
      }
      if (options.length > 0) {
        const step = e.key === 'ArrowDown' ? 1 : -1
        setActive(activeIndex < 0 ? (step > 0 ? 0 : options.length - 1) : (activeIndex + step + options.length) % options.length)
        setMoved(true)
      }
    } else if (e.key === 'Enter' && open) {
      // Enter picks the highlighted option only after the arrows moved to it, or when the typed text is a listed id;
      // otherwise the typed id is kept as it is (it may be a prefix of a listed one).
      e.preventDefault()
      const typed = options.find((o) => o.kind === 'model' && o.model.id === value.trim())
      const option = moved ? options[activeIndex] : typed
      if (option) {
        choose(option)
      } else {
        close()
      }
    } else if (e.key === 'Escape' && open) {
      e.preventDefault()
      e.stopPropagation()
      close()
    }
  }

  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium">
        {label}
      </label>
      {hint && (
        <p id={hintId} className="text-sm text-muted-foreground">
          {hint}
        </p>
      )}
      <div className="relative">
        <input
          ref={(el) => {
            inputRef.current = el
            if (typeof ref === 'function') {
              ref(el)
            } else if (ref) {
              ref.current = el
            }
          }}
          id={id}
          type="text"
          role="combobox"
          aria-expanded={shown}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={shown && activeIndex >= 0 ? optionId(activeIndex) : undefined}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
          autoComplete="off"
          spellCheck={false}
          maxLength={limits.modelMax}
          placeholder={emptyLabel ?? 'Search or enter a model id'}
          className={fieldClass(Boolean(error), 'pr-10 font-mono')}
          value={value}
          onChange={(e) => {
            onChange(e.target.value)
            setQuery(e.target.value)
            setActive(-1)
            setMoved(false)
            setOpen(true)
          }}
          onKeyDown={onKeyDown}
          onBlur={() => {
            close()
            onBlur?.()
          }}
        />
        <button
          type="button"
          tabIndex={-1}
          aria-label={`Show the ${label} models`}
          aria-expanded={shown}
          aria-controls={listId}
          className="absolute top-1/2 right-1 flex size-8 -translate-y-1/2 items-center justify-center rounded-md text-muted-foreground hover:bg-muted"
          onMouseDown={(e) => {
            // Keep the focus in the input.
            e.preventDefault()
            if (open) {
              close()
            } else {
              openList()
            }
            inputRef.current?.focus()
          }}
        >
          <ChevronDown aria-hidden className="size-4" />
        </button>
        <ul
          id={listId}
          role="listbox"
          aria-label={`${label} models`}
          hidden={!shown}
          className="absolute z-30 mt-1 max-h-80 w-full overflow-y-auto rounded-xl border border-border bg-popover p-1 text-popover-foreground shadow-lg"
        >
          {shown &&
            options.map((option, i) => (
              <li
                key={option.kind === 'empty' ? '' : option.model.id}
                id={optionId(i)}
                role="option"
                aria-selected={option.kind === 'empty' ? value === '' : option.model.id === value}
                aria-label={option.kind === 'empty' ? emptyLabel : modelOptionName(option.model)}
                className={cn('flex cursor-pointer flex-col gap-0.5 rounded-md px-2 py-1.5 text-sm', i === activeIndex && 'bg-muted')}
                onMouseDown={(e) => {
                  e.preventDefault()
                  choose(option)
                }}
                onMouseMove={() => {
                  if (i !== activeIndex) setActive(i)
                }}
              >
                {option.kind === 'empty' ? <span>{emptyLabel}</span> : <ModelOption model={option.model} />}
              </li>
            ))}
        </ul>
        {open && options.length === 0 && (
          <p className="absolute z-30 mt-1 w-full rounded-xl border border-border bg-popover p-3 text-sm text-muted-foreground shadow-lg">
            No listed model matches. The id you typed is used as it is.
          </p>
        )}
      </div>
      <p className="sr-only" aria-live="polite">
        {shown
          ? `${String(visible.length)} model${visible.length === 1 ? '' : 's'}. Up and down to move, Enter to choose.`
          : open
            ? 'No listed model matches.'
            : ''}
      </p>
      {selected && (
        <p id={summaryId} className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground" data-testid={`${id}-summary`}>
          <span>
            {selected.name}
            {modelDetails(selected) && ` · ${modelDetails(selected)}`}
          </span>
          <ModelRetirementBadge model={selected} />
        </p>
      )}
      {showListStatus && connectionId && listed.isPending && <p className="text-sm text-muted-foreground">Loading the models your key can use…</p>}
      {showListStatus && connectionId && listed.isError && (
        <div role="alert" className="flex flex-wrap items-center gap-2 text-sm text-destructive">
          <span>{errorMessage(listed.error, 'llmModels')}</span>
          <Button variant="ghost" onClick={() => void listed.refetch()}>
            Try again
          </Button>
        </div>
      )}
      {error && (
        <p id={errorId} className="text-sm text-destructive">
          {error}
        </p>
      )}
    </div>
  )
}

function ModelOption({ model }: { model: PickerModel }) {
  const details = modelDetails(model)
  return (
    <>
      <span className="flex flex-wrap items-center gap-2">
        <span className="font-medium">{model.name}</span>
        {model.recommended && (
          <span className="inline-flex items-center gap-1 text-xs text-muted-foreground">
            <Star aria-hidden className="size-3 fill-current" />
            Recommended
          </span>
        )}
        <ModelRetirementBadge model={model} />
      </span>
      {model.name !== model.id && <code className="font-mono text-xs text-muted-foreground">{model.id}</code>}
      {details && <span className="text-xs text-muted-foreground">{details}</span>}
    </>
  )
}
