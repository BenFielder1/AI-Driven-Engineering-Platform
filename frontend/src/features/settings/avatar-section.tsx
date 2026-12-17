import { useEffect, useId, useRef, useState } from 'react'
import { toast } from 'sonner'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { AVATAR_MAX_BYTES, AVATAR_TYPES, avatarErrorMessage, avatarRejectionMessage } from '../../lib/errors'
import { cn } from '../../lib/utils'
import type { User } from '../auth/auth-api'
import { UserAvatar } from '../shell/user-avatar'
import { useRemoveAvatar, useUploadAvatar } from './settings-api'

/**
 * FR-589's checks the browser can make before sending: a JPEG, PNG or WebP (by its declared type) of at most 2 MB.
 * The server decides (it reads the bytes, the size in pixels and the frames); this only saves a pointless upload.
 */
export function checkAvatarFile(file: Pick<File, 'size' | 'type'>): string | null {
  if (file.size === 0) {
    return avatarRejectionMessage('empty')
  }
  if (!(AVATAR_TYPES as readonly string[]).includes(file.type)) {
    return avatarRejectionMessage('unsupported_type')
  }
  if (file.size > AVATAR_MAX_BYTES) {
    return avatarRejectionMessage('too_large')
  }
  return null
}

function readAsDataUrl(file: File): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onload = () => {
      resolve(typeof reader.result === 'string' ? reader.result : '')
    }
    reader.onerror = () => {
      reject(reader.error ?? new Error('The picture could not be read.'))
    }
    reader.readAsDataURL(file)
  })
}

/**
 * Settings → Profile → Picture (FR-589): upload a JPEG, PNG or WebP up to 2 MB, see it before saving, or remove it.
 * Without one, initials show. The preview is a `data:` URL (the web CSP allows `img-src 'self' data:`, not `blob:`).
 */
export function AvatarSection({ user }: { user: User }) {
  const upload = useUploadAvatar()
  const remove = useRemoveAvatar()
  const inputId = useId()
  const hintId = `${inputId}-hint`
  const inputRef = useRef<HTMLInputElement>(null)
  const [chosen, setChosen] = useState<{ file: File; preview: string } | null>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const busy = upload.isPending || remove.isPending
  // Where focus goes once the buttons it was on are gone: Save after choosing a file, the heading after Save, Cancel or
  // Remove (NFR-A11Y: never to <body>).
  const focusNext = useRef<'save' | 'heading' | null>(null)
  const saveRef = useRef<HTMLButtonElement>(null)
  const headingRef = useRef<HTMLHeadingElement>(null)
  // Runs after the render that the same change caused (a file chosen, cleared or removed).
  useEffect(() => {
    const target = focusNext.current === 'save' ? saveRef.current : focusNext.current === 'heading' ? headingRef.current : null
    if (target) {
      focusNext.current = null
      target.focus()
    }
  })

  /** Back to the upload control; `moveFocus` when the button focus was on goes away (Save, Cancel). */
  const reset = (moveFocus = true) => {
    setChosen(null)
    if (inputRef.current) {
      inputRef.current.value = ''
    }
    if (moveFocus) {
      focusNext.current = 'heading'
    }
  }

  const choose = async (file: File | undefined) => {
    setProblem(null)
    if (!file) {
      return
    }
    const refused = checkAvatarFile(file)
    if (refused) {
      // The upload control is still there, with focus on it.
      reset(false)
      setProblem(refused)
      return
    }
    try {
      setChosen({ file, preview: await readAsDataUrl(file) })
      focusNext.current = 'save'
    } catch {
      reset(false)
      setProblem(avatarRejectionMessage('unreadable'))
    }
  }

  const save = () => {
    if (!chosen) {
      return
    }
    setProblem(null)
    upload.mutate(chosen.file, {
      onSuccess: () => {
        reset()
        toast.success('Picture saved.')
      },
      onError: (error) => {
        setProblem(avatarErrorMessage(error))
      },
    })
  }

  const removePicture = () => {
    setProblem(null)
    remove.mutate(undefined, {
      onSuccess: () => {
        focusNext.current = 'heading'
        toast.success('Picture removed. Your initials show instead.')
      },
      onError: (error) => {
        setProblem(avatarErrorMessage(error))
      },
    })
  }

  const hasPicture = Boolean(user.avatarUrl)

  return (
    <section aria-labelledby="picture-title" className={cn(panelClass, 'flex flex-col gap-4 p-4')}>
      <div>
        <h2 id="picture-title" ref={headingRef} tabIndex={-1} className="text-lg outline-none">
          Picture
        </h2>
        <p id={hintId} className="mt-1 text-sm text-muted-foreground">
          A JPEG, PNG or WebP up to 2 MB. It&apos;s cropped to a square. Without one, your initials show.
        </p>
      </div>
      <div className="flex flex-col gap-4 sm:flex-row sm:items-center">
        {chosen ? (
          <img
            src={chosen.preview}
            alt="Preview of your new picture"
            data-testid="avatar-preview"
            className="size-20 shrink-0 rounded-full bg-muted object-cover"
          />
        ) : (
          <UserAvatar user={user} className="size-20 text-2xl" label={hasPicture ? 'Your picture' : `Your initials`} />
        )}
        <div className="flex flex-wrap items-center gap-2">
          {chosen ? (
            <>
              <Button ref={saveRef} pending={upload.isPending} pendingLabel="Saving…" disabled={remove.isPending} onClick={save}>
                Save picture
              </Button>
              <Button
                variant="ghost"
                disabled={busy}
                onClick={() => {
                  reset()
                }}
              >
                Cancel
              </Button>
            </>
          ) : (
            <>
              <input
                ref={inputRef}
                id={inputId}
                type="file"
                accept={AVATAR_TYPES.join(',')}
                aria-describedby={hintId}
                disabled={busy}
                className="peer sr-only"
                onChange={(event) => {
                  void choose(event.currentTarget.files?.[0])
                }}
              />
              <label
                htmlFor={inputId}
                className={cn(
                  buttonClasses('secondary'),
                  'cursor-pointer peer-focus-visible:ring-[3px] peer-focus-visible:ring-ring/50 peer-disabled:cursor-not-allowed peer-disabled:opacity-50',
                )}
              >
                {hasPicture ? 'Choose a new picture' : 'Upload a picture'}
              </label>
              {hasPicture && (
                <Button variant="danger" pending={remove.isPending} pendingLabel="Removing…" onClick={removePicture}>
                  Remove picture
                </Button>
              )}
            </>
          )}
        </div>
      </div>
      <div role="alert" aria-live="assertive">
        {problem && (
          <Alert tone="error" title="The picture wasn't saved">
            <p>{problem}</p>
          </Alert>
        )}
      </div>
    </section>
  )
}
