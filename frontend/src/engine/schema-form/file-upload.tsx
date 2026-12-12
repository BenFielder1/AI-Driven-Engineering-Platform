import type { ChangeEvent } from 'react'

import { labelClass } from '../../components/ui/field-classes'

export interface FileUploadProps {
  id: string
  /** The picker's label, e.g. "Upload a JSON file". */
  label: string
  /** The `accept` attribute: the file types offered. */
  accept: string
  onText: (text: string) => void
  /** An unreadable file's message: announced and tied to the picker. */
  error?: string | null
}

/** A file picker that reads the chosen file as text (FR-362 JSON inputs, FR-525 Markdown inputs). */
export function FileUpload({ id, label, accept, onText, error }: FileUploadProps) {
  const errorId = `${id}-error`
  const onChange = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0]
    if (file) {
      void file.text().then(onText)
    }
    event.target.value = ''
  }
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className={labelClass}>
        {label}
      </label>
      <input
        id={id}
        type="file"
        accept={accept}
        onChange={onChange}
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? errorId : undefined}
        className="text-sm"
      />
      <p id={errorId} aria-live="polite" className="text-sm text-destructive empty:hidden">
        {error ?? ''}
      </p>
    </div>
  )
}
