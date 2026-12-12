import { useRef, useState, type RefObject } from 'react'

import { ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { ModalDialog } from '../../components/ui/modal-dialog'
import { useAddProjectArtifactVersion, type ProjectArtifactRef } from '../api/project-artifact-hooks'
import type { ProjectArtifactVersion } from '../api/types'
import { runControlErrors } from '../run-control/server-errors'
import { InputEditor, type InputEditorHandle } from '../schema-form/input-editor'
import { asSchema } from '../schema-form/json-schema'
import type { ProjectArtifactEntry } from './model'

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
 * FR-372 Add version: the shared input editor (FR-362, FR-525): for a JSON artifact a form for a flat object schema, else
 * the JSON editor with inline schema errors, both with a JSON file upload; for a Markdown one the Markdown editor. It
 * starts from the newest version. Server errors use the shared copy (`addProjectArtifactVersion`), with INPUT_INVALID's
 * failing paths.
 */
export function AddVersionDialog({ projectId, artifact, initialValue, onClose, onAdded, fallbackFocusRef }: AddVersionDialogProps) {
  const ref: ProjectArtifactRef = { projectId, pipelineId: artifact.pipelineId, key: artifact.key }
  const add = useAddProjectArtifactVersion(ref)
  const [summary, setSummary] = useState<SummaryError[]>([])
  const editor = useRef<InputEditorHandle>(null)

  const collect = async (): Promise<{ ok: true; content: unknown } | { ok: false }> => {
    const result = await editor.current?.collect()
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
        <InputEditor
          ref={editor}
          idPrefix={`add-version-${artifact.key}`}
          title={artifact.title}
          schema={asSchema(artifact.schema)}
          format={artifact.format}
          required
          initialValue={initialValue}
        />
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
