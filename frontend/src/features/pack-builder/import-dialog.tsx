import { useId, useState, type RefObject } from 'react'
import { toast } from 'sonner'

import { Alert, ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { fieldClass } from '../../components/ui/field-classes'
import { ModalDialog } from '../../components/ui/modal-dialog'
import { errorMessage, importInvalidHeading, isApiError, limitExceededMessage } from '../../lib/errors'
import { useImportPack, type PackComponentRef, type PackImportProblem } from './pack-api'

/** A component reference as people read it: "Agent writer". */
const kindLabels: Record<string, string> = {
  agent: 'Agent',
  artifact: 'Artefact template',
  tool: 'Tool',
  rule: 'Rule',
  flow: 'Flow',
  pipeline: 'Pipeline',
}
export const componentLabel = (ref: PackComponentRef) => `${kindLabels[ref.kind] ?? ref.kind} ${ref.key}`

/** FR-462: the files the pack builder takes (a `.zip`, or single pack files). */
export const packFileTypes = {
  any: '.zip,.md,.json,.yaml,.yml',
  zip: '.zip',
  agent: '.md',
  template: '.json',
  tool: '.json',
  // PackArchive.Layout reads only `rules/<key>.rule.yaml` and `flows/<key>.flow.yaml` (never `.yml`).
  rule: '.yaml',
  flow: '.yaml',
  pipeline: '.yaml,.yml,.json',
} as const

/** FR-462: every problem of a refused upload, at the file it is about. */
export function ImportProblems({ problems }: { problems: readonly PackImportProblem[] }) {
  return (
    <Alert tone="error" role="alert" title={importInvalidHeading}>
      <ul aria-label="Import problems" className="mt-1 list-disc pl-5">
        {problems.map((p, i) => (
          <li key={`${p.path}:${String(i)}`}>
            {p.path ? (
              <>
                <code className="font-mono text-xs">{p.path}</code>: {p.message}
              </>
            ) : (
              p.message
            )}
          </li>
        ))}
      </ul>
    </Alert>
  )
}

/** The copy of an import failure that isn't a problem list (LIMIT_EXCEEDED names its limit). */
export const importErrorMessage = (error: unknown) => (isApiError(error, 'LIMIT_EXCEEDED') ? limitExceededMessage(error) : errorMessage(error))

export interface ImportDialogProps {
  projectId: string
  title: string
  description: string
  /** The file input's `accept` (packFileTypes). */
  accept: string
  multiple?: boolean
  fallbackFocusRef?: RefObject<HTMLElement | null>
  onClose: () => void
}

/**
 * FR-462 import: pick a pack `.zip` or single files and upload them. A refused upload lists every problem and changes
 * nothing; one that would replace components lists them and asks before sending it again with `confirm=true`.
 */
export function ImportDialog({ projectId, title, description, accept, multiple = true, fallbackFocusRef, onClose }: ImportDialogProps) {
  const inputId = useId()
  const [files, setFiles] = useState<File[]>([])
  const [problems, setProblems] = useState<PackImportProblem[]>([])
  const [replaces, setReplaces] = useState<PackComponentRef[] | null>(null)
  const [failure, setFailure] = useState<string | null>(null)
  const [missing, setMissing] = useState(false)
  const upload = useImportPack(projectId)

  const send = (confirm: boolean) => {
    setProblems([])
    setFailure(null)
    if (files.length === 0) {
      setMissing(true)
      return
    }
    upload.mutate(
      { files, confirm },
      {
        onSuccess: (outcome) => {
          if (outcome.kind === 'problems') {
            setReplaces(null)
            setProblems(outcome.problems)
          } else if (outcome.kind === 'confirm') {
            setReplaces(outcome.replaces)
          } else {
            const { added, replaced } = outcome.result
            toast.success(`Imported: ${String(added.length)} added, ${String(replaced.length)} replaced.`)
            onClose()
          }
        },
        onError: (error) => {
          setReplaces(null)
          setFailure(importErrorMessage(error))
        },
      },
    )
  }

  return (
    <ModalDialog open title={title} description={description} busy={upload.isPending} fallbackFocusRef={fallbackFocusRef} onClose={onClose}>
      {replaces ? (
        <div className="flex flex-col gap-4">
          <Alert tone="warning" role="alert" title="This import replaces components">
            <p>These components have the same key as the upload, and will be replaced:</p>
            <ul aria-label="Components to replace" className="mt-1 list-disc pl-5">
              {replaces.map((r) => (
                <li key={`${r.kind}:${r.key}`}>{componentLabel(r)}</li>
              ))}
            </ul>
          </Alert>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={onClose} disabled={upload.isPending}>
              Cancel
            </Button>
            <Button
              onClick={() => {
                send(true)
              }}
              pending={upload.isPending}
              pendingLabel="Replacing…"
            >
              Replace them
            </Button>
          </div>
        </div>
      ) : (
        <form
          noValidate
          className="flex flex-col gap-4"
          onSubmit={(e) => {
            e.preventDefault()
            send(false)
          }}
        >
          {failure && <ErrorSummary title="We couldn't import the file" errors={[{ message: failure }]} />}
          {problems.length > 0 && <ImportProblems problems={problems} />}
          <div className="flex flex-col gap-1">
            <label htmlFor={inputId} className="text-sm font-medium">
              {multiple ? 'Files' : 'File'}
            </label>
            <input
              id={inputId}
              type="file"
              accept={accept}
              multiple={multiple}
              aria-invalid={missing || undefined}
              aria-describedby={missing ? `${inputId}-error` : undefined}
              className={fieldClass(missing)}
              onChange={(e) => {
                setFiles(Array.from(e.target.files ?? []))
                setMissing(false)
                setProblems([])
              }}
            />
            {missing && (
              <p id={`${inputId}-error`} className="text-sm text-destructive">
                Choose a file to import.
              </p>
            )}
          </div>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="secondary" onClick={onClose} disabled={upload.isPending}>
              Cancel
            </Button>
            <Button type="submit" pending={upload.isPending} pendingLabel="Importing…">
              Import
            </Button>
          </div>
        </form>
      )}
    </ModalDialog>
  )
}
