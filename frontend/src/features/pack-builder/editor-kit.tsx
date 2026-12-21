import { useState, type ReactNode } from 'react'
import { toast } from 'sonner'

import { ErrorSummary, type SummaryError } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { ConfirmDialog } from '../../components/ui/confirm-dialog'
import { componentInUseMessage, errorMessage, isApiError, isStaleWrite, limitExceededMessage } from '../../lib/errors'
import { Link, useNavigate } from '../../lib/navigation'
import type { Project } from '../projects/projects-api'
import { isOfficialPack, useEngineProject } from '../engine-projects/project/engine-project-access'
import { BuilderPage, canEditPack, ComponentLoadFailure, ConflictAlert, Loading, UnsavedCopy } from './builder-common'
import {
  useCreateComponent,
  useDeleteComponent,
  usePackComponent,
  useUpdateComponent,
  type ComponentDto,
  type ComponentKind,
  type CreateBody,
  type UpdateBody,
} from './pack-api'

/**
 * FR-624: after a write on a project that followed an official pack, say that it made the project's own copy (the
 * write's answer is the component; the project refetches to point at the copy). `null` for any other project.
 */
export function copyMadeMessage(project: Project): string | null {
  return isOfficialPack(project) ? `Tevrin made your own copy of ${project.pack?.title ?? 'the pack'} for this project. The original doesn't change.` : null
}

/** What an editor gets from its page: the loaded component (none when creating) and the FR-452 reload. */
export interface EditorProps<K extends ComponentKind> {
  item: ComponentDto<K> | undefined
  /** Whether the viewer may change it (Contributor and up). */
  editable: boolean
  /** After a stale write: load the latest, keeping `text` (what the user typed) to show. */
  onReload: (text: string) => Promise<unknown>
  reloading: boolean
}

/**
 * A builder editor route (`…/{kind}/{key}`): loads the component (loading, not found, error) and renders the editor,
 * which remounts with the latest version after a save or a reload. What the user had typed before a reload is kept
 * below the form (FR-452 acceptance: a conflict offers reload without losing the text).
 */
export function ComponentEditorPage<K extends ComponentKind>({
  kind,
  componentKey,
  noun,
  listTo,
  render,
}: {
  kind: K
  componentKey: string
  noun: string
  listTo: string
  render: (props: EditorProps<K>) => ReactNode
}) {
  const { project, access } = useEngineProject()
  const item = usePackComponent(project.id, kind, componentKey)
  const [unsaved, setUnsaved] = useState<string | null>(null)
  const title = item.data ? item.data.title : `${noun[0]?.toUpperCase() ?? ''}${noun.slice(1)}`

  let body: ReactNode
  if (item.isPending) {
    body = <Loading label={`Loading the ${noun}…`} />
  } else if (item.isError) {
    body = <ComponentLoadFailure error={item.error} onRetry={() => void item.refetch()} noun={noun} listTo={listTo} />
  } else {
    body = (
      <>
        <div key={item.data.version}>
          {render({
            item: item.data,
            editable: canEditPack(access),
            reloading: item.isFetching,
            onReload: (text) => {
              setUnsaved(text)
              return item.refetch()
            },
          })}
        </div>
        <UnsavedCopy text={unsaved} />
      </>
    )
  }
  return (
    <BuilderPage id={`pack-${kind}-editor-title`} title={title}>
      {body}
    </BuilderPage>
  )
}

/** Field name → element id, for the error summary's links. */
export type FieldIds = Record<string, string>

/**
 * Create or save one component with the shared error handling: field errors (client checks and the API's VALIDATION
 * `errors`) under their fields and in the summary, a taken key on the key field, LIMIT_EXCEEDED naming its limit, and a
 * stale write (409 CONFLICT) as the reload alert. A created component opens in its editor.
 */
export function useSaveComponent<K extends ComponentKind>({
  kind,
  item,
  itemTo,
  noun,
  fieldIds,
  fieldMessage,
  onApiError,
}: {
  kind: K
  item: ComponentDto<K> | undefined
  itemTo: string
  noun: string
  fieldIds: FieldIds
  /** How an API field error reads under its field (FR-513: a rule's `CODE (at n): message` lines); as sent by default. */
  fieldMessage?: (field: string, message: string) => string
  /** Every API error of a failed save, before it is shown (FR-513: the Rules editor lists a refused rule's problems). */
  onApiError?: (error: unknown) => void
}) {
  const { project } = useEngineProject()
  const navigate = useNavigate()
  const create = useCreateComponent(project.id, kind)
  const update = useUpdateComponent(project.id, kind, item?.key ?? '')
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [other, setOther] = useState<string[]>([])
  const [conflict, setConflict] = useState(false)

  const fail = (error: unknown) => {
    onApiError?.(error)
    if (item && isStaleWrite(error)) {
      setConflict(true)
      return
    }
    if (isApiError(error, 'LIMIT_EXCEEDED')) {
      setOther([limitExceededMessage(error)])
      return
    }
    // FR-624, D-1.1.0-39: a first save that would leave a copy that can't run; nothing was kept. Its problems follow.
    if (isApiError(error, 'PACK_INVALID')) {
      setErrors({})
      setOther([errorMessage(error, 'packComponentSave'), ...error.details])
      return
    }
    const fields: Record<string, string> = {}
    const rest: string[] = []
    if (isApiError(error)) {
      for (const [field, messages] of Object.entries(error.fieldErrors)) {
        const message = fieldMessage ? fieldMessage(field, messages[0] ?? '') : (messages[0] ?? '')
        // `config.participants[1].role` belongs to the `config` field (FR-458).
        const owner = Object.keys(fieldIds).find((f) => field === f || field.startsWith(`${f}.`) || field.startsWith(`${f}[`))
        if (owner) {
          fields[owner] = fields[owner] ? `${fields[owner]} ${message}` : message
        } else {
          rest.push(message)
        }
      }
      if (!item && error.errorCode === 'CONFLICT' && !fields.key) {
        fields.key = `That key is already used in this pack.`
      }
    }
    setErrors(fields)
    setOther(Object.keys(fields).length === 0 && rest.length === 0 ? [errorMessage(error, 'packComponentSave')] : rest)
  }

  const save = (clientErrors: Record<string, string>, body: { create: () => CreateBody<K>; update: () => UpdateBody<K> }) => {
    setConflict(false)
    setErrors(clientErrors)
    setOther([])
    if (Object.keys(clientErrors).length > 0) {
      return
    }
    const copied = copyMadeMessage(project)
    if (item) {
      update.mutate(body.update(), {
        onSuccess: (saved) => {
          toast.success(`${saved.title} saved.`, copied ? { description: copied } : undefined)
        },
        onError: fail,
      })
    } else {
      create.mutate(body.create(), {
        onSuccess: (created) => {
          toast.success(`${created.title} created.`, copied ? { description: copied } : undefined)
          void navigate({ to: itemTo, params: { id: project.id, key: created.key } })
        },
        onError: fail,
      })
    }
  }

  const summary: SummaryError[] = [
    ...Object.entries(errors).map(([field, message]) => ({ fieldId: fieldIds[field], message })),
    ...other.map((message) => ({ message })),
  ]
  return {
    errors,
    summary,
    conflict,
    pending: create.isPending || update.isPending,
    save,
    noun,
  }
}

/** The error summary and, after a stale write, the reload alert. */
export function SaveFeedback({
  save,
  onReload,
  reloading,
  unsavedText,
}: {
  save: Pick<ReturnType<typeof useSaveComponent>, 'noun' | 'summary' | 'conflict'>
  onReload?: (text: string) => Promise<unknown>
  reloading?: boolean
  unsavedText: () => string
}) {
  return (
    <>
      <ErrorSummary title={`We couldn't save the ${save.noun}`} errors={save.summary} />
      {save.conflict && onReload && (
        <ConflictAlert noun={save.noun} reloading={reloading ?? false} onReload={() => void onReload(unsavedText())} />
      )}
    </>
  )
}

/**
 * Save and back, and for a saved component Delete (with confirmation). A component a pipeline or flow uses can't be
 * deleted (§4.103): the API names the users and the message says so.
 */
export function EditorActions<K extends ComponentKind>({
  kind,
  item,
  noun,
  listTo,
  pending,
}: {
  kind: K
  item: ComponentDto<K> | undefined
  noun: string
  listTo: string
  pending: boolean
}) {
  const { project } = useEngineProject()
  const navigate = useNavigate()
  const remove = useDeleteComponent(project.id, kind, item?.key ?? '')
  const [confirming, setConfirming] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)
  return (
    <div className="flex flex-col gap-3">
      {failure && <ErrorSummary title={`We couldn't delete the ${noun}`} errors={[{ message: failure }]} />}
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={pending} pendingLabel="Saving…">
          {item ? 'Save' : `Create ${noun}`}
        </Button>
        <Link to={listTo} params={{ id: project.id }} className={buttonClasses('secondary')}>
          {item ? 'Back to the list' : 'Cancel'}
        </Link>
        {item && (
          <Button
            variant="danger"
            className="sm:ml-auto"
            onClick={() => {
              setFailure(null)
              setConfirming(true)
            }}
          >
            Delete
          </Button>
        )}
      </div>
      {item && (
        <ConfirmDialog
          open={confirming}
          title={`Delete ${item.title}?`}
          confirmLabel="Delete"
          pendingLabel="Deleting…"
          pending={remove.isPending}
          destructive
          onCancel={() => {
            setConfirming(false)
          }}
          onConfirm={() => {
            const copied = copyMadeMessage(project)
            remove.mutate(item.version, {
              onSuccess: () => {
                toast.success(`${item.title} deleted.`, copied ? { description: copied } : undefined)
                void navigate({ to: listTo, params: { id: project.id } })
              },
              onError: (error) => {
                setConfirming(false)
                setFailure(componentInUseMessage(error, item.key) ?? errorMessage(error, 'packComponentSave'))
              },
            })
          }}
        >
          Runs already started keep using it. This can't be undone.
        </ConfirmDialog>
      )}
    </div>
  )
}

/** The read-only view's back link (a Viewer has no Save or Delete). */
export function BackToList({ listTo }: { listTo: string }) {
  const { project } = useEngineProject()
  return (
    <div>
      <Link to={listTo} params={{ id: project.id }} className={buttonClasses('secondary')}>
        Back to the list
      </Link>
    </div>
  )
}
