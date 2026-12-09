import { useId, useRef, useState } from 'react'
import { toast } from 'sonner'

import { Button } from '../../../components/ui/button'
import { TextField } from '../../../components/ui/text-field'
import { isApiError, secretProviderErrorMessage } from '../../../lib/errors'
import { publisherProviderLabels, publisherProviderOptions } from '../../marketplace/marketplace-model'
import { useUpdateSecretProvider, type PackSecret } from './tools-api'

type Provider = PackSecret['providedBy']

/** The form: a description and who provides the value. A refusal (the 409 for a data source's base) shows inline. */
function ProviderForm({ projectId, secret, onDone }: { projectId: string; secret: PackSecret; onDone: () => void }) {
  const update = useUpdateSecretProvider(projectId)
  const base = useId()
  const [providedBy, setProvidedBy] = useState<Provider>(secret.providedBy)
  const [description, setDescription] = useState(secret.description ?? '')
  const [error, setError] = useState<{ field: 'providedBy' | 'description'; message: string } | null>(null)
  const errorId = `${base}-error`

  const submit = () => {
    setError(null)
    update.mutate(
      { name: secret.name, description: description.trim(), providedBy },
      {
        onSuccess: (saved) => {
          toast.success(`${saved.name} saved.`)
          onDone()
        },
        onError: (e) => {
          const descriptionError = isApiError(e) ? e.fieldErrors.description?.[0] : undefined
          setError(
            descriptionError
              ? { field: 'description', message: descriptionError }
              : { field: 'providedBy', message: secretProviderErrorMessage(e, secret.name) },
          )
        },
      },
    )
  }

  return (
    <form
      noValidate
      aria-label={`Who provides ${secret.name}`}
      className="flex flex-col gap-3 rounded-lg border border-border p-3"
      onSubmit={(e) => {
        e.preventDefault()
        submit()
      }}
    >
      <TextField
        id={`${base}-description`}
        label="Description"
        hint="Shown on the listing, so people know what value to give."
        maxLength={1000}
        value={description}
        error={error?.field === 'description' ? error.message : undefined}
        onChange={(e) => {
          setDescription(e.target.value)
        }}
      />
      <fieldset className="flex flex-col gap-2" aria-describedby={error?.field === 'providedBy' ? errorId : undefined}>
        <legend className="mb-1 text-sm font-medium">Who provides the value</legend>
        {publisherProviderOptions.map((option) => {
          const inputId = `${base}-${option.value}`
          return (
            <div key={option.value} className="flex items-start gap-3 rounded-lg border border-border bg-background p-3 has-checked:border-primary/60 has-checked:bg-primary/10">
              <input
                type="radio"
                id={inputId}
                name={`${base}-provider`}
                value={option.value}
                checked={providedBy === option.value}
                aria-describedby={`${inputId}-desc`}
                className="mt-1 size-4 accent-primary"
                onChange={() => {
                  setProvidedBy(option.value)
                }}
              />
              <div>
                <label htmlFor={inputId} className="font-medium">
                  {option.label}
                </label>
                <p id={`${inputId}-desc`} className="text-sm text-muted-foreground">
                  {option.description}
                </p>
              </div>
            </div>
          )
        })}
        {error?.field === 'providedBy' && (
          <p id={errorId} role="alert" className="text-sm text-destructive">
            {error.message}
          </p>
        )}
      </fieldset>
      <p className="text-sm text-muted-foreground">Published versions keep what they were published with. A change applies from the next version.</p>
      <div className="flex flex-wrap gap-2">
        <Button type="submit" pending={update.isPending} pendingLabel="Saving…">
          Save
        </Button>
        <Button
          variant="secondary"
          onClick={() => {
            onDone()
          }}
        >
          Cancel
        </Button>
      </div>
    </form>
  )
}

/**
 * FR-522: who provides a secret's value (publisher, either, consumer) and its description, on the Tools and Rules
 * pages and the Publish page. Everyone sees the setting; an Owner changes it. Focus returns to the button on close.
 */
export function SecretProviderEditor({ projectId, secret, owner }: { projectId: string; secret: PackSecret; owner: boolean }) {
  const [editing, setEditing] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  return (
    <div className="flex flex-col gap-2 text-sm">
      <p>
        <span className="text-muted-foreground">Provided by: </span>
        {publisherProviderLabels[secret.providedBy]}
      </p>
      {owner && !editing && (
        <div>
          <Button
            ref={opener}
            variant="secondary"
            aria-label={`Change who provides ${secret.name}`}
            onClick={() => {
              setEditing(true)
            }}
          >
            Who provides it
          </Button>
        </div>
      )}
      {editing && (
        <ProviderForm
          projectId={projectId}
          secret={secret}
          onDone={() => {
            setEditing(false)
            requestAnimationFrame(() => opener.current?.focus())
          }}
        />
      )}
    </div>
  )
}
