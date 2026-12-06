import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { fieldErrorSummary } from '../../components/ui/form-errors'
import { applyFieldErrors, errorMessage, isApiError } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { AppFormFields, appFieldIds } from './app-form-fields'
import { appFormSchema, type AppFormValues } from './app-rules'
import { useUpdateApp, type DeveloperAppDetail } from './apps-api'

const valuesOf = (app: DeveloperAppDetail): AppFormValues => ({
  name: app.name,
  description: app.description ?? '',
  websiteUrl: app.websiteUrl ?? '',
})

/**
 * FR-472: edits the app's name, description and website. Blank optional fields are sent as `""`, which clears them;
 * `version` guards against a concurrent edit (409 CONFLICT without a name error: reload).
 */
export function AppDetailsForm({ app }: { app: DeveloperAppDetail }) {
  const update = useUpdateApp(app.id)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitted, isDirty },
  } = useForm<AppFormValues>({ resolver: zodResolver(appFormSchema), values: valuesOf(app) })

  const onValid = (values: AppFormValues) => {
    setServerErrors([])
    update.mutate(
      { name: values.name, description: values.description, websiteUrl: values.websiteUrl, version: app.version },
      {
        onSuccess: (saved) => {
          reset(valuesOf(saved))
          toast.success('App details saved.')
        },
        onError: (error) => {
          const unmatched = applyFieldErrors(error, setError, ['name', 'description', 'websiteUrl'])
          if (unmatched.length > 0) {
            setServerErrors(unmatched)
          } else if (!isApiError(error, 'VALIDATION') && !(isApiError(error, 'CONFLICT') && 'name' in error.fieldErrors)) {
            setServerErrors([errorMessage(error)])
          }
        },
      },
    )
  }

  const summary = [...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, appFieldIds) : [])]

  return (
    <form
      noValidate
      onSubmit={(e) => void handleSubmit(onValid)(e)}
      aria-labelledby="app-details-title"
      className={cn(panelClass, 'flex flex-col gap-5 p-4 sm:p-6')}
    >
      <h2 id="app-details-title" className="text-lg">
        Details
      </h2>
      <ErrorSummary title="We couldn't save the app" errors={summary} />
      <AppFormFields register={register} errors={errors} />
      <div>
        <Button type="submit" pending={update.isPending} pendingLabel="Saving…" disabled={!isDirty}>
          Save details
        </Button>
      </div>
    </form>
  )
}
