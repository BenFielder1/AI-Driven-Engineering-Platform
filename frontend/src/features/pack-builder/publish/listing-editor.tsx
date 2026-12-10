import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm, useWatch } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { fieldErrorSummary } from '../../../components/ui/form-errors'
import { RadioGroup } from '../../../components/ui/radio-group'
import { SelectField } from '../../../components/ui/select-field'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { Section } from '../../../engine/pages/run-states'
import { applyFieldErrors, errorMessage, isApiError, messageFor } from '../../../lib/errors'
import { listingStatusLabels, listingVisibilityLabels } from '../../marketplace/marketplace-model'
import { useUpdateListing, type PackListing } from './publish-api'
import { DESCRIPTION_MAX, parseTags, SUMMARY_MAX, tagsProblem } from './publish-model'

const listingSchema = z.object({
  visibility: z.enum(['public', 'private']),
  status: z.enum(['listed', 'unlisted']),
  summary: z
    .string()
    .max(SUMMARY_MAX, { error: `Use at most ${String(SUMMARY_MAX)} characters.` })
    .refine((v) => !/[\r\n]/.test(v), { error: 'Keep the summary to one line.' }),
  description: z.string().max(DESCRIPTION_MAX, { error: 'Use at most 10,000 characters.' }),
  tags: z.string().superRefine((v, ctx) => {
    const problem = tagsProblem(parseTags(v))
    if (problem) {
      ctx.addIssue({ code: 'custom', message: problem })
    }
  }),
})

type ListingValues = z.infer<typeof listingSchema>

const fieldIds = {
  visibility: 'listing-visibility',
  status: 'listing-status',
  summary: 'listing-summary',
  description: 'listing-description',
  tags: 'listing-tags',
} as const

const valuesOf = (listing: PackListing): ListingValues => ({
  visibility: listing.visibility,
  status: listing.status === 'unlisted' ? 'unlisted' : 'listed',
  summary: listing.summary,
  description: listing.description,
  tags: listing.tags.join(', '),
})

const visibilityOptions = [
  { value: 'public', label: 'Public', description: 'Anyone signed in to this Tevrin can find it and ask for access.' },
  {
    value: 'private',
    label: 'Private',
    description: 'Only this project’s members and the invited addresses (once verified) can see it.',
  },
] as const

/** What everyone but an Owner sees: the listing's fields, read-only. */
function ListingSummary({ listing }: { listing: PackListing }) {
  return (
    <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
      <dt className="text-muted-foreground">Visibility</dt>
      <dd>{listingVisibilityLabels[listing.visibility]}</dd>
      <dt className="text-muted-foreground">Status</dt>
      <dd>{listingStatusLabels[listing.status]}</dd>
      <dt className="text-muted-foreground">Summary</dt>
      <dd className="break-words">{listing.summary || '—'}</dd>
      <dt className="text-muted-foreground">Tags</dt>
      <dd>{listing.tags.length > 0 ? listing.tags.join(', ') : '—'}</dd>
    </dl>
  )
}

/**
 * FR-480: the listing an Owner writes: visibility (public or private), status (listed or unlisted: unlisted hides it
 * from browsing and from new access requests, while existing access keeps working), a one-line summary (≤ 160), a
 * Markdown description (≤ 10,000) and up to 5 tags. `version` guards the write; a 409 CONFLICT offers a reload. A
 * withdrawn listing is restored first (FR-481), so its editor is read-only.
 */
export function ListingEditor({ projectId, listing, owner, onReload }: { projectId: string; listing: PackListing; owner: boolean; onReload: () => void }) {
  const update = useUpdateListing(projectId)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const [stale, setStale] = useState(false)
  const {
    register,
    handleSubmit,
    setError,
    reset,
    control,
    formState: { errors, isSubmitted, isDirty },
  } = useForm<ListingValues>({ resolver: zodResolver(listingSchema), values: valuesOf(listing) })
  const summaryLength = useWatch({ control, name: 'summary' }).length

  if (!owner || listing.status === 'withdrawn') {
    return (
      <Section id="publish-listing-title" title="Listing">
        {listing.status === 'withdrawn' && owner && <p className="mb-3 text-sm text-muted-foreground">Restore the pack to edit its listing.</p>}
        <ListingSummary listing={listing} />
      </Section>
    )
  }

  const onValid = (values: ListingValues) => {
    setServerErrors([])
    setStale(false)
    update.mutate(
      {
        visibility: values.visibility,
        status: values.status,
        summary: values.summary.trim(),
        description: values.description,
        tags: parseTags(values.tags),
        version: listing.exists ? listing.version : null,
      },
      {
        onSuccess: (saved) => {
          reset(valuesOf(saved))
          toast.success('Listing saved.')
        },
        onError: (error) => {
          const unmatched = applyFieldErrors(error, setError, ['visibility', 'status', 'summary', 'description', 'tags'])
          if (unmatched.length > 0) {
            setServerErrors(unmatched)
          } else if (isApiError(error, 'CONFLICT')) {
            setStale(true)
          } else if (!isApiError(error, 'VALIDATION')) {
            setServerErrors([errorMessage(error, 'packListing')])
          }
        },
      },
    )
  }

  const summary = [
    ...serverErrors.map((message) => ({ message })),
    ...(stale ? [{ message: messageFor('CONFLICT', 'packListing') }] : []),
    ...(isSubmitted ? fieldErrorSummary(errors, fieldIds) : []),
  ]

  return (
    <Section id="publish-listing-title" title="Listing">
      <form noValidate aria-label="Listing" onSubmit={(e) => void handleSubmit(onValid)(e)} className="flex flex-col gap-4">
        <ErrorSummary title="The listing wasn't saved" errors={summary} />
        {stale && (
          <div>
            <Button
              variant="secondary"
              onClick={() => {
                setStale(false)
                onReload()
              }}
            >
              Reload the listing
            </Button>
          </div>
        )}
        {!listing.exists && (
          <p className="text-sm text-muted-foreground">
            Not saved yet. The first publish creates the listing as private and listed unless you save it first.
          </p>
        )}
        <RadioGroup legend="Visibility" id={fieldIds.visibility} options={visibilityOptions} inputProps={register('visibility')} error={errors.visibility?.message} />
        <SelectField
          id={fieldIds.status}
          label="Status"
          hint="Unlisted hides it from the marketplace and from new access requests. Apps that have access keep it."
          error={errors.status?.message}
          {...register('status')}
        >
          <option value="listed">{listingStatusLabels.listed}</option>
          <option value="unlisted">{listingStatusLabels.unlisted}</option>
        </SelectField>
        <TextField
          id={fieldIds.summary}
          label="Summary"
          hint={`One line, up to ${String(SUMMARY_MAX)} characters (${String(summaryLength)} used).`}
          maxLength={SUMMARY_MAX}
          error={errors.summary?.message}
          {...register('summary')}
        />
        <TextAreaField
          id={fieldIds.description}
          label="Description"
          hint="Markdown, up to 10,000 characters: what the workflow does and what it needs."
          rows={8}
          error={errors.description?.message}
          {...register('description')}
        />
        <TextField
          id={fieldIds.tags}
          label="Tags"
          hint="Up to 5, separated by commas, such as crm, support. Lower-case letters, digits and hyphens."
          autoComplete="off"
          error={errors.tags?.message}
          {...register('tags')}
        />
        <div>
          <Button type="submit" pending={update.isPending} pendingLabel="Saving…" disabled={!isDirty && listing.exists}>
            Save listing
          </Button>
        </div>
      </form>
    </Section>
  )
}
