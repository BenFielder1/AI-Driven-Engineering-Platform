import type { FieldErrors, UseFormRegister } from 'react-hook-form'

import { TextAreaField } from '../../components/ui/textarea-field'
import { TextField } from '../../components/ui/text-field'
import { appLimits, type AppFormValues } from './app-rules'

export const appFieldIds = { name: 'app-name', description: 'app-description', websiteUrl: 'app-website' } as const

/** FR-472: the name, description and website fields the create and edit forms share. */
export function AppFormFields({ register, errors }: { register: UseFormRegister<AppFormValues>; errors: FieldErrors<AppFormValues> }) {
  return (
    <>
      <TextField
        id={appFieldIds.name}
        label="Name"
        hint="Unique among your apps."
        maxLength={appLimits.nameMax}
        autoComplete="off"
        error={errors.name?.message}
        {...register('name')}
      />
      <TextAreaField
        id={appFieldIds.description}
        label="Description (optional)"
        rows={3}
        maxLength={appLimits.descriptionMax}
        error={errors.description?.message}
        {...register('description')}
      />
      <TextField
        id={appFieldIds.websiteUrl}
        label="Website (optional)"
        type="url"
        inputMode="url"
        placeholder="https://example.com"
        maxLength={appLimits.websiteUrlMax}
        autoComplete="url"
        error={errors.websiteUrl?.message}
        {...register('websiteUrl')}
      />
    </>
  )
}

/** The `""`-clears body fields of a form submit (FR-472 PATCH; on create blank fields are left out). */
export function optionalText(value: string): string | null {
  return value === '' ? null : value
}
