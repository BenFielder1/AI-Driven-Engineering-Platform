import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'

import { PageHeader } from '../../components/shared/page-header'
import { panelClass } from '../../components/shared/panel-class'
import { ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { applyFieldErrors, errorMessage, isApiError, limitExceededMessage } from '../../lib/errors'
import { Link, useNavigate } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { AppFormFields, appFieldIds, optionalText } from './app-form-fields'
import { appFormSchema, type AppFormValues } from './app-rules'
import { useCreateApp, type CreatedDeveloperApp } from './apps-api'
import { CopyField, ShownOnce } from './copy-field'

/** A created app's credentials: in this component's state only, gone on "I've saved it" or when the page is left. */
function NewAppCredentials({ created, onDone }: { created: CreatedDeveloperApp; onDone: () => void }) {
  return (
    <ShownOnce
      title={`${created.app.name} is registered`}
      warning="Copy the client secret now. It won't be shown again: if you lose it, rotate it to get a new one."
      doneLabel="I've saved it, open the app"
      onDone={onDone}
    >
      <CopyField label="Client id" value={created.app.clientId} copyLabel="Copy client id" />
      <CopyField label="Client secret" value={created.clientSecret} copyLabel="Copy client secret" />
      <CopyField label="Token endpoint" value={created.app.endpoints.tokenEndpoint} copyLabel="Copy token endpoint" />
    </ShownOnce>
  )
}

/**
 * /apps/new (FR-472, FR-476): name, description and website. On success the client id and secret show once, with copy
 * buttons and a warning; "I've saved it" opens the app, which never shows the secret.
 */
export function NewAppPage() {
  const create = useCreateApp()
  const navigate = useNavigate()
  const [created, setCreated] = useState<CreatedDeveloperApp | null>(null)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitted },
  } = useForm<AppFormValues>({
    resolver: zodResolver(appFormSchema),
    defaultValues: { name: '', description: '', websiteUrl: '' },
  })

  const onValid = (values: AppFormValues) => {
    setServerErrors([])
    create.mutate(
      { name: values.name, description: optionalText(values.description), websiteUrl: optionalText(values.websiteUrl) },
      {
        onSuccess: (result) => {
          setCreated(result)
          // The secret now lives only in `created`: drop the mutation's copy.
          create.reset()
        },
        onError: (error) => {
          if (isApiError(error, 'LIMIT_EXCEEDED')) {
            setServerErrors([limitExceededMessage(error)])
            return
          }
          const unmatched = applyFieldErrors(error, setError, ['name', 'description', 'websiteUrl'])
          if (isApiError(error, 'CONFLICT') && !('name' in error.fieldErrors)) {
            setError('name', { type: 'server', message: errorMessage(error, 'createApp') })
            return
          }
          setServerErrors(unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') || isApiError(error, 'CONFLICT') ? [] : [errorMessage(error)])
        },
      },
    )
  }

  const summary = [...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, appFieldIds) : [])]

  return (
    <>
      <PageHeader
        title="New app"
        description="Register an OAuth client for your own software. It gets a client id and secret for the client credentials grant."
        className="mb-6"
      />
      {created ? (
        <div className="max-w-2xl">
          <NewAppCredentials
            created={created}
            onDone={() => {
              const id = created.app.id
              setCreated(null)
              void navigate({ to: '/apps/$appId', params: { appId: id } })
            }}
          />
        </div>
      ) : (
        <form
          noValidate
          onSubmit={(e) => void handleSubmit(onValid)(e)}
          aria-label="New app"
          className={cn(panelClass, 'flex max-w-2xl flex-col gap-5 p-4 sm:p-6')}
        >
          <ErrorSummary title="We couldn't register the app" errors={summary} />
          <AppFormFields register={register} errors={errors} />
          <div className="flex flex-wrap gap-2">
            <Button type="submit" pending={create.isPending} pendingLabel="Registering…">
              Register app
            </Button>
            <Link to="/apps" className={buttonClasses('secondary')}>
              Cancel
            </Link>
          </div>
        </form>
      )}
    </>
  )
}
