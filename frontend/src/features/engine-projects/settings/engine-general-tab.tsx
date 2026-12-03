import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import type { Schemas } from '../../../api/client'
import { ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { fieldErrorSummary } from '../../../components/ui/form-errors'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { applyFieldErrors, errorMessage, isApiError } from '../../../lib/errors'
import { useUpdateProject, type Project } from '../../projects/projects-api'
import { engineProjectLimits } from '../engine-project-rules'

/** `PATCH /api/projects/{id}` limits a name to 100 characters (ProjectLimits.NameMaxLength). */
const RENAME_MAX = 100

const generalSchema = z.object({
  name: z.string().trim().min(1, 'Enter a name for the engine project.').max(RENAME_MAX, `Use at most ${String(RENAME_MAX)} characters.`),
  description: z
    .string()
    .trim()
    .max(engineProjectLimits.descriptionMax, `Use at most ${String(engineProjectLimits.descriptionMax)} characters.`),
})
type GeneralValues = z.infer<typeof generalSchema>

const fieldIds = { name: 'engine-settings-name', description: 'engine-settings-description' } as const

const toValues = (p: Project): GeneralValues => ({ name: p.name, description: p.description ?? '' })

/** Only changed fields are sent; an emptied description is sent as `""`, which clears it (FR-441, FR-442). */
function toPatch(p: Project, v: GeneralValues): Schemas['UpdateProjectRequest'] {
  const patch: Schemas['UpdateProjectRequest'] = {}
  if (v.name !== p.name) {
    patch.name = v.name
  }
  if (v.description !== (p.description ?? '')) {
    patch.description = v.description
  }
  return patch
}

/** FR-442 General, read-only for Contributors and Viewers: the name, description and pack. */
export function EngineGeneralReadOnly({ project }: { project: Project }) {
  return (
    <section aria-labelledby="general-title">
      <h2 id="general-title" className="text-xl">
        General
      </h2>
      <p className="mt-1 mb-3 text-sm text-muted-foreground">Only project Owners can change these settings.</p>
      <dl className="divide-y divide-border/60">
        <div className="grid gap-1 py-2 sm:grid-cols-3">
          <dt className="text-sm font-medium text-muted-foreground">Name</dt>
          <dd className="break-words sm:col-span-2">{project.name}</dd>
        </div>
        <div className="grid gap-1 py-2 sm:grid-cols-3">
          <dt className="text-sm font-medium text-muted-foreground">Description</dt>
          <dd className="break-words whitespace-pre-line sm:col-span-2">{project.description ?? 'None'}</dd>
        </div>
        <PackRow project={project} />
      </dl>
    </section>
  )
}

function PackRow({ project }: { project: Project }) {
  return (
    <div className="grid gap-1 py-2 sm:grid-cols-3">
      <dt className="text-sm font-medium text-muted-foreground">Pack</dt>
      <dd className="break-words sm:col-span-2">
        {project.pack ? `${project.pack.title}${project.pack.kind === 'official' ? ' (official)' : ''}` : '—'}
      </dd>
    </div>
  )
}

/** FR-442 General for Owners: rename and describe the engine project. The pack can't change here. */
export function EngineGeneralForm({ project }: { project: Project }) {
  const update = useUpdateProject(project.id)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitted },
  } = useForm<GeneralValues>({
    resolver: zodResolver(generalSchema),
    values: toValues(project),
    resetOptions: { keepDirtyValues: true },
  })

  const onSubmit = handleSubmit((values) => {
    setServerErrors([])
    const patch = toPatch(project, values)
    if (Object.keys(patch).length === 0) {
      toast.success('Settings saved.')
      return
    }
    update.mutate(patch, {
      onSuccess: (updated) => {
        reset(toValues(updated))
        toast.success('Settings saved.')
      },
      onError: (error) => {
        const unmatched = applyFieldErrors(error, setError, ['name', 'description'])
        setServerErrors(unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [errorMessage(error)])
      },
    })
  })

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} aria-labelledby="general-title" className="max-w-2xl">
      <h2 id="general-title" className="mb-4 text-xl">
        General
      </h2>
      <ErrorSummary
        title="We couldn't save the settings"
        errors={[...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, fieldIds) : [])]}
      />
      <div className="mt-2 flex flex-col gap-5">
        <TextField id={fieldIds.name} label="Name" maxLength={RENAME_MAX} error={errors.name?.message} {...register('name')} />
        <TextAreaField
          id={fieldIds.description}
          label="Description (optional)"
          rows={3}
          maxLength={engineProjectLimits.descriptionMax}
          error={errors.description?.message}
          {...register('description')}
        />
        <dl>
          <PackRow project={project} />
        </dl>
      </div>
      <div className="mt-6">
        <Button type="submit" pending={update.isPending} pendingLabel="Saving…">
          Save changes
        </Button>
      </div>
    </form>
  )
}
