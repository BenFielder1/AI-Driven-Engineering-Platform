import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'

import { EmptyState } from '../../../components/shared/empty-state'
import { PageHeader } from '../../../components/shared/page-header'
import { panelClass } from '../../../components/shared/panel-class'
import { ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { fieldErrorSummary } from '../../../components/ui/form-errors'
import { RadioGroup } from '../../../components/ui/radio-group'
import { ErrorState, LoadingState } from '../../../components/ui/states'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { applyFieldErrors, errorMessage, isApiError } from '../../../lib/errors'
import { Link, useNavigate } from '../../../lib/navigation'
import { cn } from '../../../lib/utils'
import { useCreateEngineProject, useOfficialPacks, type OfficialPack } from '../engine-projects-api'
import { engineProjectLimits, newEngineProjectSchema, type NewEngineProjectValues } from '../engine-project-rules'

const fieldIds = {
  name: 'engine-project-name',
  description: 'engine-project-description',
  packId: 'engine-project-pack',
} as const

/** A pack's option: its title, with its pipelines as the description; the value is its slug (the API's `packId`). */
function packOption(pack: OfficialPack) {
  const titles = pack.pipelines.map((p) => p.title).join(', ')
  return {
    value: pack.slug,
    label: pack.title,
    description: pack.pipelines.length === 0 ? 'No pipelines yet' : `${pack.pipelines.length === 1 ? 'Pipeline' : 'Pipelines'}: ${titles}`,
  }
}

/**
 * /engine/new (FR-441, SPEC §7): name, description and the official pack to run. Until PR 3 adds user packs only
 * official packs are offered (PROGRESS decision, PR 2). On 201 the new project's Overview opens.
 */
export function NewEngineProjectPage() {
  const packList = useOfficialPacks()
  const create = useCreateEngineProject()
  const navigate = useNavigate()
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitted },
  } = useForm<NewEngineProjectValues>({
    resolver: zodResolver(newEngineProjectSchema),
    defaultValues: { name: '', description: '', packId: '' },
  })

  const onSubmit = handleSubmit((values) => {
    setServerErrors([])
    create.mutate(
      {
        name: values.name,
        description: values.description === '' ? null : values.description,
        source: { type: 'official', packId: values.packId },
      },
      {
        onSuccess: (project) => {
          toast.success(`${project.name} created.`)
          void navigate({ to: '/engine/$id', params: { id: project.id } })
        },
        onError: (error) => {
          if (isApiError(error, 'NOT_FOUND')) {
            setError('packId', { type: 'server', message: "That pack isn't available. Choose another." })
            return
          }
          const unmatched = applyFieldErrors(error, setError, ['name', 'description'])
          setServerErrors(unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [errorMessage(error)])
        },
      },
    )
  })

  let packs: ReactNode
  if (packList.isPending) {
    packs = <LoadingState label="Loading packs…" />
  } else if (packList.isError) {
    packs = <ErrorState error={packList.error} onRetry={() => void packList.refetch()} title="The packs couldn't load" />
  } else {
    const options = packList.data.map(packOption)
    packs =
      options.length === 0 ? (
        <EmptyState variant="no_data" bare headingLevel={3} title="No packs are available" description="This server has no official packs to run." />
      ) : (
        <RadioGroup id={fieldIds.packId} legend="Official pack" inputProps={register('packId')} error={errors.packId?.message} options={options} />
      )
  }

  return (
    <>
      <PageHeader
        title="New engine project"
        description="An engine project runs one pack's pipelines, with its own members, LLM settings, runs and gates."
        className="mb-6"
      />
      <form
        noValidate
        onSubmit={(e) => void onSubmit(e)}
        aria-label="New engine project"
        className={cn(panelClass, 'flex max-w-2xl flex-col gap-5 p-4 sm:p-6')}
      >
        <ErrorSummary
          title="We couldn't create the engine project"
          errors={[...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, fieldIds) : [])]}
        />
        <TextField
          id={fieldIds.name}
          label="Name"
          maxLength={engineProjectLimits.nameMax}
          autoComplete="off"
          error={errors.name?.message}
          {...register('name')}
        />
        <TextAreaField
          id={fieldIds.description}
          label="Description (optional)"
          rows={3}
          maxLength={engineProjectLimits.descriptionMax}
          error={errors.description?.message}
          {...register('description')}
        />
        {packs}
        <div className="flex flex-wrap gap-2">
          <Button type="submit" pending={create.isPending} pendingLabel="Creating…" disabled={!packList.isSuccess}>
            Create engine project
          </Button>
          <Link to="/engine" className={buttonClasses('secondary')}>
            Cancel
          </Link>
        </div>
      </form>
    </>
  )
}
