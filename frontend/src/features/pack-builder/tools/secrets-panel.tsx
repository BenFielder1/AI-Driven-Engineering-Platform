import { useState, type ReactNode } from 'react'
import { toast } from 'sonner'

import { Alert, ErrorSummary } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { ErrorState } from '../../../components/ui/states'
import { TextField } from '../../../components/ui/text-field'
import type { PipelineAccess } from '../../../engine/run-control/access'
import { Section } from '../../../engine/pages/run-states'
import { errorMessage, isApiError, limitExceededMessage } from '../../../lib/errors'
import { Loading } from '../builder-common'
import { SecretProviderEditor } from './secret-provider-editor'
import { secretNameProblem } from './tool-model'
import { useConfirmSecretHosts, useDeletePackSecret, usePackSecrets, useSetPackSecret, type PackSecret } from './tools-api'

/** SPEC §2, FR-455: only an Owner (or an Admin, who acts as one) sets, replaces or removes a pack secret. */
export const canManageSecrets = (access: PipelineAccess) => access.role === 'owner'

/** A name a tool's headers use that has no value: those calls fail until an Owner sets it. */
export const isMissing = (s: PackSecret) => !s.hasValue && s.usedBy.length > 0

/** A secret stored in the pack (not only a name a tool uses), so it can be removed. */
const isStored = (s: PackSecret) => s.updatedAt !== null

/**
 * FR-455: set or replace a secret's value. The value field is write-only: it starts empty, is sent once and cleared, and
 * nothing echoes it (the answer has only the last 4 characters).
 */
function SecretValueForm({ projectId, secret, onDone }: { projectId: string; secret: PackSecret | null; onDone: () => void }) {
  const set = useSetPackSecret(projectId)
  const idBase = `secret-${secret?.name ?? 'new'}`
  const [name, setName] = useState('')
  const [description, setDescription] = useState(secret?.description ?? '')
  const [value, setValue] = useState('')
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [other, setOther] = useState<string | null>(null)
  const label = secret ? secret.name : 'the secret'

  const submit = () => {
    const found: Record<string, string> = {}
    const nameError = secret ? null : secretNameProblem(name)
    if (nameError) {
      found.name = nameError
    }
    if (value.trim() === '') {
      found.value = 'Enter the value.'
    }
    setErrors(found)
    setOther(null)
    if (Object.keys(found).length > 0) {
      return
    }
    const secretName = secret?.name ?? name
    set.mutate(
      { name: secretName, value, description: description.trim() },
      {
        onSuccess: (saved) => {
          setValue('')
          toast.success(`${saved.name} saved.`)
          onDone()
        },
        onError: (error) => {
          if (isApiError(error) && Object.keys(error.fieldErrors).length > 0) {
            setErrors(Object.fromEntries(Object.entries(error.fieldErrors).map(([f, m]) => [f, m[0] ?? ''])))
            return
          }
          setOther(isApiError(error, 'LIMIT_EXCEEDED') ? limitExceededMessage(error) : errorMessage(error))
        },
      },
    )
  }

  return (
    <form
      noValidate
      aria-label={secret ? `${secret.hasValue ? 'Replace' : 'Set'} the value of ${secret.name}` : 'Add a secret'}
      className="flex flex-col gap-3 rounded-lg border border-border p-3"
      onSubmit={(e) => {
        e.preventDefault()
        submit()
      }}
    >
      {other && <ErrorSummary title={`We couldn't save ${label}`} errors={[{ message: other }]} />}
      {!secret && (
        <TextField
          id={`${idBase}-name`}
          label="Name"
          hint="Headers use it as {{secret.NAME}}: letters, digits and underscores."
          autoComplete="off"
          maxLength={64}
          value={name}
          error={errors.name}
          onChange={(e) => {
            setName(e.target.value)
          }}
        />
      )}
      <TextField
        id={`${idBase}-description`}
        label="Description (optional)"
        maxLength={1000}
        value={description}
        error={errors.description}
        onChange={(e) => {
          setDescription(e.target.value)
        }}
      />
      <TextField
        id={`${idBase}-value`}
        label={secret ? `New value for ${secret.name}` : 'Value'}
        hint="Stored encrypted and never shown again. Owners see only its last 4 characters."
        type="password"
        autoComplete="new-password"
        spellCheck={false}
        maxLength={4000}
        value={value}
        error={errors.value}
        onChange={(e) => {
          setValue(e.target.value)
        }}
      />
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={set.isPending} pendingLabel="Saving…">
          {secret ? 'Save value' : 'Add secret'}
        </Button>
        <Button variant="secondary" onClick={onDone}>
          Cancel
        </Button>
      </div>
    </form>
  )
}

/**
 * FR-455, §4.122: where a secret's value may go. A value is sent only to hosts an Owner confirmed; a host a tool calls
 * that isn't confirmed gets a warning (everyone) and Confirm (Owners). Owners can also stop sending it to a host.
 */
function SecretHosts({ projectId, secret, owner }: { projectId: string; secret: PackSecret; owner: boolean }) {
  const confirm = useConfirmSecretHosts(projectId)
  const change = (confirmedHosts: string[], done: string) => {
    confirm.mutate(
      { name: secret.name, confirmedHosts },
      {
        onSuccess: () => toast.success(done),
        onError: (error) => toast.error(errorMessage(error)),
      },
    )
  }
  if (secret.confirmedHosts.length === 0 && secret.unconfirmedHosts.length === 0) {
    return null
  }
  return (
    <div className="flex flex-col gap-2 text-sm">
      {secret.confirmedHosts.length > 0 && (
        <div className="flex flex-col gap-1">
          <p className="text-muted-foreground">Sent only to:</p>
          <ul aria-label={`Confirmed hosts of ${secret.name}`} className="flex flex-wrap gap-2">
            {secret.confirmedHosts.map((host) => (
              <li key={host} className="flex items-center gap-2 rounded-md border border-border px-2 py-1">
                <code className="font-mono text-xs">{host}</code>
                {owner && (
                  <Button
                    variant="ghost"
                    aria-label={`Stop sending ${secret.name} to ${host}`}
                    disabled={confirm.isPending}
                    onClick={() => {
                      change(secret.confirmedHosts.filter((h) => h !== host), `${secret.name} is no longer sent to ${host}.`)
                    }}
                  >
                    Remove host
                  </Button>
                )}
              </li>
            ))}
          </ul>
        </div>
      )}
      {secret.unconfirmedHosts.map((host) => (
        <Alert key={host} tone="warning">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>
              Not sent to <code className="font-mono text-xs">{host}</code> until an Owner confirms it, so calls there fail.
            </span>
            {owner && (
              <Button
                variant="secondary"
                aria-label={`Confirm ${host} for ${secret.name}`}
                pending={confirm.isPending}
                pendingLabel="Confirming…"
                onClick={() => {
                  change([...secret.confirmedHosts, host], `${secret.name} may now be sent to ${host}.`)
                }}
              >
                Confirm
              </Button>
            )}
          </div>
        </Alert>
      ))}
    </div>
  )
}

/** One secret: whether it has a value (and, for an Owner, its last 4 characters), who uses it, and the Owner's controls. */
function SecretRow({ projectId, secret, owner }: { projectId: string; secret: PackSecret; owner: boolean }) {
  const remove = useDeletePackSecret(projectId)
  const [editing, setEditing] = useState(false)
  const [confirming, setConfirming] = useState(false)
  return (
    <li className="flex flex-col gap-2 p-3">
      <div className="flex flex-wrap items-center gap-2">
        <code className="font-mono text-sm">{secret.name}</code>
        {secret.hasValue ? (
          <Badge tone="success">Value set</Badge>
        ) : (
          <Badge tone={isMissing(secret) ? 'warning' : 'neutral'}>No value</Badge>
        )}
        {owner && secret.last4 && <span className="text-sm text-muted-foreground">Ends in …{secret.last4}</span>}
      </div>
      {secret.description && <p className="text-sm">{secret.description}</p>}
      <p className="text-sm text-muted-foreground">
        {secret.usedBy.length > 0 ? `Used by ${secret.usedBy.join(', ')}.` : 'No tool uses it yet.'}
        {isMissing(secret) && ' Their calls fail until an Owner sets a value.'}
      </p>
      <SecretHosts projectId={projectId} secret={secret} owner={owner} />
      <SecretProviderEditor projectId={projectId} secret={secret} owner={owner} />
      {owner && !editing && (
        <div className="flex flex-wrap gap-2">
          <Button
            variant="secondary"
            aria-label={`${secret.hasValue ? 'Replace the value of' : 'Set a value for'} ${secret.name}`}
            onClick={() => {
              setEditing(true)
            }}
          >
            {secret.hasValue ? 'Replace value' : 'Set value'}
          </Button>
          {isStored(secret) && (
            <Button
              variant="danger"
              aria-label={`Remove ${secret.name}`}
              onClick={() => {
                setConfirming(true)
              }}
            >
              Remove
            </Button>
          )}
        </div>
      )}
      {editing && (
        <SecretValueForm
          projectId={projectId}
          secret={secret}
          onDone={() => {
            setEditing(false)
          }}
        />
      )}
      <ConfirmDialog
        open={confirming}
        title={`Remove ${secret.name}?`}
        confirmLabel="Remove"
        pendingLabel="Removing…"
        pending={remove.isPending}
        destructive
        onCancel={() => {
          setConfirming(false)
        }}
        onConfirm={() => {
          remove.mutate(secret.name, {
            onSuccess: () => {
              setConfirming(false)
              toast.success(`${secret.name} removed.`)
            },
            onError: (error) => {
              setConfirming(false)
              toast.error(errorMessage(error))
            },
          })
        }}
      >
        Its value is deleted. Tools that use it keep the name, and their calls fail until a new value is set.
      </ConfirmDialog>
    </li>
  )
}

/**
 * FR-455, FR-522: the pack's secrets, on the Tools and Rules pages, with who provides each. Everyone sees the names and whether each has a value, with a warning
 * for names a tool uses that have none. Values are never shown; only an Owner sets, replaces or removes them.
 */
export function SecretsPanel({ projectId, access }: { projectId: string; access: PipelineAccess }) {
  const secrets = usePackSecrets(projectId)
  const owner = canManageSecrets(access)
  const [adding, setAdding] = useState(false)

  let body: ReactNode
  if (secrets.isPending) {
    body = <Loading label="Loading the secrets…" />
  } else if (secrets.isError) {
    body = <ErrorState error={secrets.error} onRetry={() => void secrets.refetch()} title="The secrets couldn't load" />
  } else {
    const missing = secrets.data.filter(isMissing)
    body = (
      <div className="flex flex-col gap-3">
        <p className="text-sm text-muted-foreground">
          Named values a tool’s headers send as {'{{secret.NAME}}'}. They are stored encrypted, never shown, and left out of
          exports.
          {!owner && ' Only project Owners set, replace or remove them.'}
        </p>
        {missing.length > 0 && (
          <Alert tone="warning" role="status" title="Missing values">
            {missing.length === 1 ? 'A secret your tools use has no value: ' : 'Secrets your tools use have no value: '}
            {missing.map((s) => s.name).join(', ')}.{owner ? ' Set them below.' : ' Ask a project Owner to set them.'}
          </Alert>
        )}
        {secrets.data.length === 0 ? (
          <p className="text-sm text-muted-foreground">This pack has no secrets yet.</p>
        ) : (
          <ul aria-label="Pack secrets" className="flex flex-col divide-y divide-border/60 rounded-lg border border-border">
            {secrets.data.map((s) => (
              <SecretRow key={s.name} projectId={projectId} secret={s} owner={owner} />
            ))}
          </ul>
        )}
        {owner &&
          (adding ? (
            <SecretValueForm
              projectId={projectId}
              secret={null}
              onDone={() => {
                setAdding(false)
              }}
            />
          ) : (
            <div>
              <Button
                variant="secondary"
                onClick={() => {
                  setAdding(true)
                }}
              >
                Add a secret
              </Button>
            </div>
          ))}
      </div>
    )
  }
  return (
    <Section id="pack-secrets-title" title="Pack secrets">
      {body}
    </Section>
  )
}
