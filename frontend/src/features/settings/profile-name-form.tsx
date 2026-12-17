import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { panelClass } from '../../components/shared/panel-class'
import { ErrorSummary } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { TextField } from '../../components/ui/text-field'
import { applyFieldErrors, errorMessage, isApiError } from '../../lib/errors'
import { cn } from '../../lib/utils'
import { useUpdateMe, type User } from '../auth/auth-api'

/** FR-587: the most characters a display name may have after trimming (Unicode code points, as the server counts). */
export const DISPLAY_NAME_MAX = 80

/** Control characters (Unicode Cc) and the line and paragraph separators, which the server refuses. */
const FORBIDDEN = /[\p{Cc}\u2028\u2029]/u

/**
 * FR-587: the display name rules the server applies (`ProfileRules.DisplayName`), checked here first: trimmed, then
 * 1–80 characters and no control characters. The server's answer still wins (400 VALIDATION on `name`).
 */
export const displayNameSchema = z
  .string()
  .transform((value) => value.trim())
  .refine((value) => value.length > 0, 'Enter your name.')
  .refine((value) => !FORBIDDEN.test(value), "Your name can't contain control characters.")
  .refine((value) => Array.from(value).length <= DISPLAY_NAME_MAX, `Your name can be at most ${String(DISPLAY_NAME_MAX)} characters.`)

const schema = z.object({ name: displayNameSchema })
type NameInput = z.input<typeof schema>
type NameValues = z.output<typeof schema>

/** Settings → Profile → Name (FR-587): PATCH /api/auth/me with `name`. */
export function ProfileNameForm({ user }: { user: User }) {
  const update = useUpdateMe()
  const [serverError, setServerError] = useState<string | null>(null)
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors },
  } = useForm<NameInput, unknown, NameValues>({ resolver: zodResolver(schema), defaultValues: { name: user.name } })

  const onSubmit = handleSubmit((values) => {
    setServerError(null)
    update.mutate(
      { name: values.name },
      {
        onSuccess: (saved) => {
          reset({ name: saved.name })
          toast.success('Name saved.')
        },
        onError: (error) => {
          const unmatched = applyFieldErrors(error, setError, ['name'])
          if (unmatched.length > 0) {
            setServerError(unmatched.join(' '))
          } else if (!isApiError(error, 'VALIDATION')) {
            setServerError(errorMessage(error))
          }
        },
      },
    )
  })

  return (
    <section aria-labelledby="name-title" className={cn(panelClass, 'p-4')}>
      <h2 id="name-title" className="mb-3 text-lg">
        Name
      </h2>
      <form noValidate aria-labelledby="name-title" onSubmit={(e) => void onSubmit(e)} className="flex flex-col gap-4">
        <ErrorSummary title="Your name wasn't saved" errors={serverError ? [{ message: serverError }] : []} />
        <TextField
          id="profile-name"
          label="Display name"
          hint="Shown to the people you work with: on projects, gates and activity."
          autoComplete="name"
          error={errors.name?.message}
          {...register('name')}
        />
        <div>
          <Button type="submit" pending={update.isPending} pendingLabel="Saving…">
            Save name
          </Button>
        </div>
      </form>
    </section>
  )
}
