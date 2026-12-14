import { zodResolver } from '@hookform/resolvers/zod'
import { useEffect, useState, type ReactNode } from 'react'
import { useForm, useWatch } from 'react-hook-form'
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
import type { Project } from '../../projects/projects-api'
import { useCreateEngineProject, useOfficialPacks, type OfficialPack } from '../engine-projects-api'
import { engineProjectLimits, newEngineProjectSchema, type NewEngineProjectValues } from '../engine-project-rules'
import { PackFileField, PackImportRecovery, useImportIntoNewProject } from './import-into-new-project'

const fieldIds = {
  name: 'engine-project-name',
  description: 'engine-project-description',
  source: 'engine-project-source',
  packId: 'engine-project-pack',
  file: 'engine-project-file',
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

const sourceOptions = [
  { value: 'blank', label: 'Start blank', description: 'An empty pack of your own: add agents, artefact templates, flows and pipelines.' },
  { value: 'official', label: 'From an official pack', description: "Run one of Tevrin's packs as it is." },
  { value: 'import', label: 'From a pack file', description: 'Upload a pack .zip (from Export) to start your own pack from it.' },
] as const

function OfficialPacks({ form }: { form: ReturnType<typeof useForm<NewEngineProjectValues>> }) {
  const packList = useOfficialPacks()
  if (packList.isPending) {
    return <LoadingState label="Loading packs…" />
  }
  if (packList.isError) {
    return <ErrorState error={packList.error} onRetry={() => void packList.refetch()} title="The packs couldn't load" />
  }
  const options = packList.data.map(packOption)
  return options.length === 0 ? (
    <EmptyState variant="no_data" bare headingLevel={3} title="No packs are available" description="This server has no official packs to run." />
  ) : (
    <RadioGroup
      id={fieldIds.packId}
      legend="Official pack"
      inputProps={form.register('packId')}
      error={form.formState.errors.packId?.message}
      options={options}
    />
  )
}

/**
 * /engine/new (FR-441, SPEC §7): name, description, and how to start: a blank pack of the project's own, an official
 * pack, or a pack file. A pack file creates the project with an empty pack, then imports the upload into it (FR-462); if
 * the upload has problems the project exists, and the page lists them with a retry. On success the Overview opens.
 * FR-573: `?source=official` (the engine projects empty state's "Start from an official pack") opens with the pack choice.
 */
export function NewEngineProjectPage({ initialSource = 'blank' }: { initialSource?: 'blank' | 'official' } = {}) {
  const create = useCreateEngineProject()
  const navigate = useNavigate()
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const [file, setFile] = useState<File | null>(null)
  const [fileError, setFileError] = useState<string | undefined>(undefined)
  const form = useForm<NewEngineProjectValues>({
    resolver: zodResolver(newEngineProjectSchema),
    defaultValues: { name: '', description: '', source: initialSource, packId: '' },
  })
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitted },
  } = form
  const source = useWatch({ control: form.control, name: 'source' })
  // FR-573: a client navigation to `?source=official` (the form is already mounted) switches the choice too.
  const { getValues, setValue } = form
  useEffect(() => {
    if (initialSource === 'official' && getValues('source') !== 'official') {
      setValue('source', 'official')
    }
  }, [initialSource, getValues, setValue])
  const open = (project: Project) => {
    toast.success(`${project.name} created.`)
    void navigate({ to: '/engine/$id', params: { id: project.id } })
  }
  const importer = useImportIntoNewProject(open)
  const packs = useOfficialPacks()

  const missingFile = () => (source === 'import' && file === null ? 'Choose a pack file (.zip).' : undefined)
  const onValid = (values: NewEngineProjectValues) => {
    setServerErrors([])
    if (missingFile()) {
      return
    }
    create.mutate(
      {
        name: values.name,
        description: values.description === '' ? null : values.description,
        source: values.source === 'official' ? { type: 'official', packId: values.packId } : { type: values.source },
      },
      {
        onSuccess: (project) => {
          if (values.source === 'import' && file) {
            importer.start(project, file)
          } else {
            open(project)
          }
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
  }

  if (importer.recovery) {
    return <PackImportRecovery recovery={importer.recovery} onRetry={importer.retry} pending={importer.pending} />
  }

  let sourceBody: ReactNode = null
  if (source === 'official') {
    sourceBody = <OfficialPacks form={form} />
  } else if (source === 'import') {
    sourceBody = (
      <PackFileField
        id={fieldIds.file}
        error={fileError}
        onChange={(next) => {
          setFile(next)
          setFileError(undefined)
        }}
      />
    )
  }

  const summary = [
    ...serverErrors.map((message) => ({ message })),
    ...(isSubmitted ? fieldErrorSummary(errors, fieldIds) : []),
    ...(fileError ? [{ fieldId: fieldIds.file, message: fileError }] : []),
  ]

  return (
    <>
      <PageHeader
        title="New engine project"
        description="An engine project runs one pack's pipelines, with its own members, LLM settings, runs and gates."
        className="mb-6"
      />
      <form
        noValidate
        onSubmit={(e) => {
          setFileError(missingFile())
          void handleSubmit(onValid)(e)
        }}
        aria-label="New engine project"
        className={cn(panelClass, 'flex max-w-2xl flex-col gap-5 p-4 sm:p-6')}
      >
        <ErrorSummary title="We couldn't create the engine project" errors={summary} />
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
        <RadioGroup id={fieldIds.source} legend="Start from" inputProps={register('source')} error={errors.source?.message} options={sourceOptions} />
        {sourceBody}
        <div className="flex flex-wrap gap-2">
          <Button
            type="submit"
            pending={create.isPending || importer.pending}
            pendingLabel={importer.pending ? 'Importing…' : 'Creating…'}
            disabled={source === 'official' && !packs.isSuccess}
          >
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
