import { useImperativeHandle, useRef, useState, type Ref } from 'react'

import { Button } from '../../components/ui/button'
import { TextAreaField } from '../../components/ui/textarea-field'
import type { InputEditorHandle } from './editor-handle'
import { FileUpload } from './file-upload'

export interface MarkdownEditorProps {
  /** Prefix of the controls' ids (unique per dialog and artifact). */
  idPrefix: string
  /** The artifact's title from the definition. */
  title: string
  /** Submit input and Add version need text; at Start run it may be left for later (the run waits for it). */
  required: boolean
  /** Text to start from (e.g. the newest version when adding the next one, FR-372); blank unless a string. */
  initialValue?: unknown
  /** The template's starting text: when present, Insert skeleton puts it into the editor. */
  skeleton?: string | null
  ref?: Ref<InputEditorHandle>
}

/** The file types a Markdown input takes from an upload. */
export const MARKDOWN_ACCEPT = '.md,.markdown,.txt,text/markdown,text/plain'

/**
 * FR-525 (FR-372): a Markdown artifact's editor: a plain text area, a Markdown file upload and, when the template has
 * one, an Insert skeleton button. The value is the text exactly as typed (sent as a JSON string); no JSON parsing or
 * schema applies. Blank means "supply it later" unless `required`.
 */
export function MarkdownEditor({ idPrefix, title, required, initialValue, skeleton, ref }: MarkdownEditorProps) {
  const [text, setText] = useState(typeof initialValue === 'string' ? initialValue : '')
  const [error, setError] = useState<string | null>(null)
  const textarea = useRef<HTMLTextAreaElement>(null)

  useImperativeHandle(ref, () => ({
    collect: () => {
      if (text.trim() === '') {
        if (!required) {
          setError(null)
          return Promise.resolve({ kind: 'empty' })
        }
        setError(`Enter the ${title.toLowerCase()} text, or upload a file.`)
        return Promise.resolve({ kind: 'invalid' })
      }
      setError(null)
      return Promise.resolve({ kind: 'value', value: text })
    },
  }))

  const insertSkeleton = (value: string) => {
    const el = textarea.current
    const start = el ? el.selectionStart : text.length
    const end = el ? el.selectionEnd : text.length
    setText(text.slice(0, start) + value + text.slice(end))
    setError(null)
    el?.focus()
  }

  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="mb-1 text-sm font-semibold">{required ? title : `${title} (optional now)`}</legend>
      <TextAreaField
        ref={textarea}
        id={`${idPrefix}-text`}
        label={`${title} (Markdown)`}
        hint={
          required
            ? 'Type or paste the Markdown, or upload a file.'
            : 'Type or paste the Markdown, or upload a file. Leave it empty to add it later: the run waits for it.'
        }
        rows={12}
        value={text}
        onChange={(e) => {
          setText(e.target.value)
        }}
        error={error ?? undefined}
      />
      <div className="flex flex-wrap items-end gap-3">
        <FileUpload
          id={`${idPrefix}-file`}
          label="Upload a Markdown file"
          accept={MARKDOWN_ACCEPT}
          onText={(uploaded) => {
            setText(uploaded)
            setError(null)
          }}
        />
        {skeleton && (
          <Button
            variant="secondary"
            onClick={() => {
              insertSkeleton(skeleton)
            }}
          >
            Insert skeleton
          </Button>
        )}
      </div>
    </fieldset>
  )
}
