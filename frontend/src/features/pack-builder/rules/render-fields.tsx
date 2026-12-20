import type { RefObject } from 'react'

import { SelectField } from '../../../components/ui/select-field'
import { DefinitionEditor } from './definition-editor'
import { definitionKeysFor } from './definition-keys'
import { renderFormatLabels, renderFormats, templateCatalogue, templateCompletionContext, templateNames, TEMPLATE_MAX, type RenderParts } from './render-model'
import type { RuleCatalogue } from './rule-model'

export interface RenderFieldIds {
  format: string
  template: string
  rest: string
}

/**
 * FR-618 (§4.129): a template rule's fields: the format (Markdown or text), the template as written (with completion
 * and help inside `{{ }}`: its inputs, let names, each items, the functions and `md`), and its inputs and `let` as JSON.
 */
export function RenderFields({
  ids,
  parts,
  onChange,
  catalogue,
  onRetryCatalogue,
  readOnly,
  errors,
  templateRef,
  restRef,
}: {
  ids: RenderFieldIds
  parts: RenderParts
  onChange: (parts: RenderParts) => void
  catalogue: RuleCatalogue | undefined
  onRetryCatalogue?: (() => void) | undefined
  readOnly: boolean
  errors: { format?: string | undefined; template?: string | undefined; rest?: string | undefined }
  templateRef: RefObject<HTMLTextAreaElement | null>
  restRef: RefObject<HTMLTextAreaElement | null>
}) {
  const names = templateNames(parts)
  return (
    <div className="flex flex-col gap-4">
      <SelectField
        id={ids.format}
        label="Format"
        hint="Markdown escapes what it inserts (use md() to insert Markdown as it is); text inserts it as it is."
        value={parts.format}
        disabled={readOnly}
        error={errors.format}
        onChange={(e) => {
          onChange({ ...parts, format: e.target.value })
        }}
      >
        {renderFormats.map((f) => (
          <option key={f} value={f}>
            {renderFormatLabels[f]}
          </option>
        ))}
        {!(renderFormats as readonly string[]).includes(parts.format) && <option value={parts.format}>{parts.format}</option>}
      </SelectField>
      <DefinitionEditor
        id={ids.template}
        label="Template"
        hint={`{{ formula }} inserts a value; {{#if formula}} … {{else}} … {{/if}} and {{#each list as item}} … {{/each}} build sections (8 deep at most). Suggestions come as you type inside {{ }}; press Ctrl+Space to ask. At most ${TEMPLATE_MAX.toLocaleString('en-GB')} characters.`}
        rows={16}
        value={parts.template}
        onChange={(template) => {
          onChange({ ...parts, template })
        }}
        catalogue={catalogue ? templateCatalogue(catalogue) : undefined}
        onRetryCatalogue={onRetryCatalogue}
        inputNames={names}
        readOnly={readOnly}
        error={errors.template}
        textareaRef={templateRef}
        contextAt={templateCompletionContext}
      />
      <DefinitionEditor
        id={ids.rest}
        label="Inputs and let"
        hint="JSON: the template’s named inputs, and any let names worked out before it. Suggestions come as you type a key or a formula."
        rows={8}
        value={parts.rest}
        onChange={(rest) => {
          onChange({ ...parts, rest })
        }}
        catalogue={catalogue}
        onRetryCatalogue={onRetryCatalogue}
        inputNames={names}
        readOnly={readOnly}
        error={errors.rest}
        textareaRef={restRef}
        keys={definitionKeysFor('render')}
        browse={false}
      />
    </div>
  )
}
