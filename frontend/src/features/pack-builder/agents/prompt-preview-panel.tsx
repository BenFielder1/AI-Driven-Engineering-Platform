import { useState } from 'react'

import { TextAreaField } from '../../../components/ui/textarea-field'
import { Section } from '../../../engine/pages/run-states'
import { placeholdersOf, renderPreview } from './prompt-preview'

function PreviewBlock({ label, text }: { label: string; text: string }) {
  return (
    <figure className="flex flex-col gap-1">
      <figcaption className="text-sm font-medium">{label}</figcaption>
      <pre className="max-h-96 overflow-auto rounded-lg border border-border bg-muted/40 p-3 font-mono text-xs break-words whitespace-pre-wrap">
        {text === '' ? '(empty)' : text}
      </pre>
    </figure>
  )
}

/**
 * FR-453: the prompt as the agent would get it, with a sample value per placeholder. Required placeholders left blank
 * stay as written and are listed; optional ones render empty.
 */
export function PromptPreviewPanel({ prompt }: { prompt: string }) {
  const [values, setValues] = useState<Record<string, string>>({})
  const placeholders = placeholdersOf(prompt)
  const preview = renderPreview(prompt, values)
  return (
    <Section id="agent-prompt-preview" title="Preview with sample inputs">
      <div className="flex flex-col gap-4">
        {placeholders.length === 0 ? (
          <p className="text-sm text-muted-foreground">This prompt has no placeholders.</p>
        ) : (
          <div className="grid gap-3 md:grid-cols-2">
            {placeholders.map((p) => (
              <TextAreaField
                key={p.name}
                label={`Sample {{${p.name}}}${p.optional ? ' (optional)' : ''}`}
                rows={2}
                value={values[p.name] ?? ''}
                onChange={(e) => {
                  setValues((v) => ({ ...v, [p.name]: e.target.value }))
                }}
              />
            ))}
          </div>
        )}
        {preview.missing.length > 0 && (
          <p role="status" className="text-sm text-muted-foreground">
            No sample yet for {preview.missing.map((name) => `{{${name}}}`).join(', ')}.
          </p>
        )}
        <PreviewBlock label={preview.user === null ? 'Prompt' : 'System prompt'} text={preview.system} />
        {preview.user !== null && <PreviewBlock label="First user message" text={preview.user} />}
      </div>
    </Section>
  )
}
