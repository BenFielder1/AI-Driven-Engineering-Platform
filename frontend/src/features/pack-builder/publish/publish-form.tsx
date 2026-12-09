import { useState } from 'react'
import { toast } from 'sonner'

import { ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { buttonClasses } from '../../../components/ui/button-classes'
import { TextAreaField } from '../../../components/ui/textarea-field'
import { TextField } from '../../../components/ui/text-field'
import { errorMessage, isApiError } from '../../../lib/errors'
import { Link } from '../../../lib/navigation'
import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { usePublishVersion, type PackVersion } from './publish-api'
import { NOTES_MAX, nextVersion, slugProblem, suggestSlug, versionProblem } from './publish-model'

type Field = 'slug' | 'version' | 'notes'

/** Codes the API answers about one field, shown under it. */
const fieldOfCode: Partial<Record<string, Field>> = {
  VERSION_INVALID: 'version',
  VERSION_NOT_GREATER: 'version',
  PACK_SLUG_TAKEN: 'slug',
}

/**
 * FR-479: publish the current draft as `x.y.z` with release notes (Owner). The first publish also sets the pack's
 * address (`slug`, §4.103), which never changes after, so the field shows only then. The API's refusals map to copy:
 * VERSION_INVALID and VERSION_NOT_GREATER under the version, PACK_SLUG_TAKEN under the slug, PACK_INVALID (with a link
 * to the pipelines) and CONFLICT (nothing changed) above the form.
 */
export function PublishForm({
  projectId,
  packTitle,
  slug,
  versions,
}: {
  projectId: string
  packTitle: string
  /** The pack's slug, or null before the first publish. */
  slug: string | null
  versions: readonly PackVersion[]
}) {
  const publish = usePublishVersion(projectId)
  const first = slug === null
  const [slugText, setSlugText] = useState(() => suggestSlug(packTitle))
  const [version, setVersion] = useState(() => nextVersion(versions))
  const [notes, setNotes] = useState('')
  const [errors, setErrors] = useState<Partial<Record<Field, string>>>({})
  const [summary, setSummary] = useState<{ message: string; invalid: boolean } | null>(null)

  const submit = () => {
    const found: Partial<Record<Field, string>> = {}
    const slugError = first ? slugProblem(slugText.trim()) : null
    if (slugError) {
      found.slug = slugError
    }
    const versionError = versionProblem(version)
    if (versionError) {
      found.version = versionError
    }
    if (notes.length > NOTES_MAX) {
      found.notes = 'Use at most 10,000 characters.'
    }
    setErrors(found)
    setSummary(null)
    if (Object.keys(found).length > 0) {
      return
    }
    publish.mutate(
      { version: version.trim(), notes: notes.trim() === '' ? null : notes, slug: first ? slugText.trim() : null },
      {
        onSuccess: (published) => {
          toast.success(`Version ${published.version} published.`)
          setNotes('')
          setVersion(nextVersion([published]))
        },
        onError: (error) => {
          if (isApiError(error) && Object.keys(error.fieldErrors).length > 0) {
            const mapped: Partial<Record<Field, string>> = {}
            for (const [key, messages] of Object.entries(error.fieldErrors)) {
              const field = (['slug', 'version', 'notes'] as const).find((f) => f === key.toLowerCase())
              if (field) {
                mapped[field] = messages[0] ?? ''
              }
            }
            if (Object.keys(mapped).length > 0) {
              setErrors(mapped)
              return
            }
          }
          const field = isApiError(error) && error.errorCode ? fieldOfCode[error.errorCode] : undefined
          if (field) {
            setErrors({ [field]: errorMessage(error, 'publishVersion') })
            return
          }
          setSummary({ message: errorMessage(error, 'publishVersion'), invalid: isApiError(error, 'PACK_INVALID') })
        },
      },
    )
  }

  return (
    <form
      noValidate
      aria-labelledby="publish-form-title"
      className="flex flex-col gap-3"
      onSubmit={(e) => {
        e.preventDefault()
        submit()
      }}
    >
      <h4 id="publish-form-title" className="text-base">
        Publish a new version
      </h4>
      {summary && (
        <div className="flex flex-col gap-2">
          <ErrorSummary title="The version wasn't published" errors={[{ message: summary.message }]} />
          {summary.invalid && (
            <div>
              <Link to={engineRoutes.pipelines} params={{ id: projectId }} className={buttonClasses('secondary')}>
                Check the pipelines
              </Link>
            </div>
          )}
        </div>
      )}
      <p className="text-sm text-muted-foreground">
        Publishing freezes the current draft. Apps keep using a version until you withdraw it; edits after this go into the next
        version.
      </p>
      {first && (
        <TextField
          id="publish-slug"
          label="Address"
          hint="The pack's permanent name in the marketplace and the consumer API, such as acme-triage. It can't be changed after the first publish."
          autoComplete="off"
          spellCheck={false}
          maxLength={40}
          value={slugText}
          error={errors.slug}
          onChange={(e) => {
            setSlugText(e.target.value)
          }}
        />
      )}
      <TextField
        id="publish-version"
        label="Version"
        hint="MAJOR.MINOR.PATCH, greater than every earlier version."
        autoComplete="off"
        spellCheck={false}
        maxLength={40}
        value={version}
        error={errors.version}
        onChange={(e) => {
          setVersion(e.target.value)
        }}
      />
      <TextAreaField
        id="publish-notes"
        label="Release notes (optional)"
        hint="Markdown, up to 10,000 characters. Shown with the version on the listing."
        rows={5}
        value={notes}
        error={errors.notes}
        onChange={(e) => {
          setNotes(e.target.value)
        }}
      />
      <div>
        <Button type="submit" pending={publish.isPending} pendingLabel="Publishing…">
          Publish version
        </Button>
      </div>
    </form>
  )
}
