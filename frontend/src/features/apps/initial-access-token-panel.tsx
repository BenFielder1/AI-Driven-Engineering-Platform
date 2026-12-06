import { useRef, useState } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { errorMessage, isApiError, limitExceededMessage } from '../../lib/errors'
import { formatDateTime } from '../../lib/format'
import { cn } from '../../lib/utils'
import { registrationRequestSnippet } from './app-rules'
import { useCreateInitialAccessToken, type CreatedInitialAccessToken } from './apps-api'
import { CopyField, ShownOnce } from './copy-field'

/** Copy for a refused token: the §6 limit line naming "5 unexpired initial access tokens", or the code's usual copy. */
function tokenErrorMessage(error: unknown): string {
  return isApiError(error, 'LIMIT_EXCEEDED') ? limitExceededMessage(error) : errorMessage(error)
}

/**
 * FR-474, FR-475, FR-476: creates an initial access token and shows it once, with the ready-to-run RFC 7591 registration
 * request that uses it. The token is held only in this component's state, so leaving the page drops it.
 */
export function InitialAccessTokenPanel({ className }: { className?: string }) {
  const create = useCreateInitialAccessToken()
  const [token, setToken] = useState<CreatedInitialAccessToken | null>(null)
  const [error, setError] = useState<unknown>(null)
  const createRef = useRef<HTMLButtonElement>(null)

  function start() {
    setError(null)
    create.mutate(undefined, {
      onSuccess: (created) => {
        setToken(created)
        create.reset()
      },
      onError: (e) => {
        setError(e)
        create.reset()
      },
    })
  }

  return (
    <section aria-labelledby="iat-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6', className)}>
      <h2 id="iat-title" className="text-lg">
        Register apps from code
      </h2>
      <p className="text-sm text-muted-foreground">
        An initial access token lets your software register an app itself with OAuth dynamic client registration (RFC
        7591). Each token works for one registration within an hour, and you can hold at most 5 unused ones.
      </p>
      {error !== null && (
        <Alert tone="error" role="alert" title="We couldn't create the token">
          <p>{tokenErrorMessage(error)}</p>
        </Alert>
      )}
      {token ? (
        <ShownOnce
          title="Your initial access token"
          warning="Copy the token or the request now. The token won't be shown again."
          returnFocusRef={createRef}
          onDone={() => {
            setToken(null)
          }}
        >
          <CopyField label="Initial access token" value={token.token} copyLabel="Copy initial access token" />
          <p className="text-sm">
            It expires at <time dateTime={token.expiresAt}>{formatDateTime(token.expiresAt)}</time> and works for one
            registration. The response holds the new app&apos;s client id and secret.
          </p>
          <CopyField
            label="Registration request"
            multiline
            value={registrationRequestSnippet(token.registrationEndpoint, token.token)}
            copyLabel="Copy registration request"
            hint={
              <>
                Change <code className="font-mono">client_name</code> to your app&apos;s name. Only the client
                credentials grant is accepted.
              </>
            }
          />
        </ShownOnce>
      ) : (
        <div>
          <Button ref={createRef} variant="secondary" onClick={start} pending={create.isPending} pendingLabel="Creating…">
            Create initial access token
          </Button>
        </div>
      )}
    </section>
  )
}
