import { useImperativeHandle, useRef, useState, type ChangeEvent, type Ref, type RefObject } from 'react'

import { ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { labelClass } from '../../components/ui/field-classes'
import { ModalDialog } from '../../components/ui/modal-dialog'
import { TextAreaField } from '../../components/ui/textarea-field'
import { useAddProjectArtifactVersion, type ProjectArtifactRef } from '../api/project-artifact-hooks'
import type { ProjectArtifactVersion } from '../api/types'
import { runControlErrors } from '../run-control/server-errors'
import { InputEditor, type InputEditorHandle } from '../schema-form/input-editor'
import { asSchema } from '../schema-form/json-schema'
import type { ProjectArtifactEntry } from './model'

/** What the Markdown editor holds on submit: the text, or its inline error. */
interface MarkdownHandle {
  collect: () => string | null
}

/** FR-372: a Markdown artifact's text, typed or from an uploaded text file, required. */
function MarkdownEditor({
  idPrefix,
  title,
  initialText,
  ref,
}: {
  idPrefix: string
  title: string
  initialText: string
  ref?: Ref<MarkdownHandle>
}) {
  const [text, setText] = useState(initialText)
  const [error, setError] = useState<string | null>(null)
  const fileId = `${idPrefix}-file`
  useImperativeHandle(ref, () => ({
    collect: () => {
      if (text.trim() === '') {
        setError(`Enter the ${title.toLowerCase()} text, or upload a file.`)
        return null
      }
      setError(null)
      return text
    },
  }))
  const onFile = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0]
    if (file) {
      void file.text().then((uploaded) => {
        setText(uploaded)
        setError(null)
      })
    }
    event.target.value = ''
  }
  return (
    <fieldset className="flex flex-col gap-3">
      <legend className="mb-1 text-sm font-semibold">{title}</legend>
      <TextAreaField
        id={`${idPrefix}-text`}
        label={`${title} (Markdown)`}
        hint="Type or paste the Markdown, or upload a text file."
        rows={12}
        value={text}
        onChange={(e) => {
          setText(e.target.value)
        }}
        error={error ?? undefined}
      />
      <div className="flex flex-col gap-1">
        <label htmlFor={fileId} className={labelClass}>
          Upload a text file
        </label>
        <input id={fileId} type="file" accept=".md,.markdown,.txt,text/markdown,text/plain" onChange={onFile} className="text-sm" />
      </div>
    </fieldset>
  )
}

export interface AddVersionDialogProps {
  projectId: string
  artifact: ProjectArtifactEntry
  /** The newest version's content, to start from (undefined: start blank). */
  initialValue: unknown
  onClose: () => void
  onAdded: (version: ProjectArtifactVersion) => void
  fallbackFocusRef?: RefObject<HTMLElement | null>
}

/**
 * FR-372 Add version: the FR-362 editor for a JSON artifact (a form for a flat object schema, else the JSON editor with
 * inline schema errors, both with a JSON file upload), or a text editor with a text file upload for a Markdown one. It
 * starts from the newest version. Server errors use the shared copy (`addProjectArtifactVersion`), with INPUT_INVALID's
 * failing paths.
 */
export function AddVersionDialog({ projectId, artifact, initialValue, onClose, onAdded, fallbackFocusRef }: AddVersionDialogProps) {
  const ref: ProjectArtifactRef = { projectId, pipelineId: artifact.pipelineId, key: artifact.key }
  const add = useAddProjectArtifactVersion(ref)
  const [summary, setSummary] = useState<SummaryError[]>([])
  const jsonEditor = useRef<InputEditorHandle>(null)
  const markdownEditor = useRef<MarkdownHandle>(null)
  const idPrefix = `add-version-${artifact.key}`

  const collect = async (): Promise<{ ok: true; content: unknown } | { ok: false }> => {
    if (artifact.format === 'markdown') {
      const text = markdownEditor.current?.collect() ?? null
      return text === null ? { ok: false } : { ok: true, content: text }
    }
    const result = await jsonEditor.current?.collect()
    return result?.kind === 'value' ? { ok: true, content: result.value } : { ok: false }
  }

  const onSubmit = async () => {
    setSummary([])
    const collected = await collect()
    if (!collected.ok) {
      setSummary([{ message: 'The new version needs attention. Its problems are shown below.' }])
      return
    }
    add.mutate(collected.content, {
      onSuccess: onAdded,
      onError: (error) => {
        setSummary(runControlErrors(error, 'addProjectArtifactVersion'))
      },
    })
  }

  return (
    <ModalDialog
      open
      title={`Add a version of ${artifact.title}`}
      description="The new version starts from the newest one. It's a draft until an Owner locks it; runs use the newest locked version."
      busy={add.isPending}
      fallbackFocusRef={fallbackFocusRef}
      onClose={onClose}
      className="sm:max-w-2xl"
    >
      <form
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          void onSubmit()
        }}
        className="flex flex-col gap-4"
      >
        <ErrorSummary title="We couldn't add the version" errors={summary} />
        {artifact.format === 'markdown' ? (
          <MarkdownEditor
            idPrefix={idPrefix}
            title={artifact.title}
            initialText={typeof initialValue === 'string' ? initialValue : ''}
            ref={markdownEditor}
          />
        ) : (
          <InputEditor
            ref={jsonEditor}
            idPrefix={idPrefix}
            title={artifact.title}
            schema={asSchema(artifact.schema)}
            required
            initialValue={initialValue}
          />
        )}
        <div className="flex flex-wrap justify-end gap-2">
          <Button variant="secondary" onClick={onClose} disabled={add.isPending}>
            Cancel
          </Button>
          <Button type="submit" pending={add.isPending} pendingLabel="Adding…">
            Add version
          </Button>
        </div>
      </form>
    </ModalDialog>
  )
}
