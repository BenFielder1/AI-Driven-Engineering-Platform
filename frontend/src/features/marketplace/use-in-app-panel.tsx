import { useRef, useState } from 'react'

import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { Button } from '../../components/ui/button'
import { buttonClasses } from '../../components/ui/button-classes'
import { SelectField } from '../../components/ui/select-field'
import { ErrorState, LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { useAppAccess, useRequestAppAccess } from '../apps/access-api'
import { ACCESS_TOKEN_ENV_VAR, canRequestAgain, grantStateCopy, startRunSnippet } from '../apps/access-model'
import { SECRET_ENV_VAR, tokenRequestSnippet } from '../apps/app-rules'
import { useApp, useApps, type DeveloperAppDetail } from '../apps/apps-api'
import { CopyField } from '../apps/copy-field'
import type { MarketplaceListingDetail } from './marketplace-api'

/**
 * FR-485, FR-492: the exact token and start-run requests for one app and this workflow: the app's client id, the pack's
 * scope and the consumer API's run route. The secret and the access token come from environment variables, so neither
 * snippet ever holds one.
 */
function Requests({ app, listing }: { app: DeveloperAppDetail; listing: MarketplaceListingDetail }) {
  const pipelines = listing.detail?.pipelines ?? []
  const [pipelineId, setPipelineId] = useState(pipelines[0]?.id ?? '')
  const pipeline = pipelines.find((p) => p.id === pipelineId) ?? pipelines[0]
  const scope = listing.detail?.scope ?? `pack:${listing.listing.slug}`
  return (
    <div className="flex flex-col gap-4">
      <CopyField
        label="Token request"
        multiline
        value={tokenRequestSnippet(app.endpoints.tokenEndpoint, app.clientId, scope)}
        copyLabel="Copy token request"
        hint={
          <>
            Set <code className="font-mono">{SECRET_ENV_VAR}</code> to {app.name}&apos;s client secret first. The answer&apos;s{' '}
            <code className="font-mono">access_token</code> lasts 30 minutes.
          </>
        }
      />
      {pipelines.length > 1 && (
        <SelectField
          label="Pipeline"
          value={pipeline?.id ?? ''}
          onChange={(e) => {
            setPipelineId(e.target.value)
          }}
        >
          {pipelines.map((p) => (
            <option key={p.id} value={p.id}>
              {p.title} ({p.id})
            </option>
          ))}
        </SelectField>
      )}
      <CopyField
        label="Start-run request"
        multiline
        value={startRunSnippet(app.endpoints.consumerApiBaseUrl, listing.listing.slug, pipeline)}
        copyLabel="Copy start-run request"
        hint={
          <>
            Set <code className="font-mono">{ACCESS_TOKEN_ENV_VAR}</code> to the <code className="font-mono">access_token</code>{' '}
            from the token request, and fill in the inputs: their schemas are listed above.
          </>
        }
      />
    </div>
  )
}

/** FR-485, FR-486: one app's access to this workflow: request it, see why it can't be, or the filled-in requests. */
function AppAccessForListing({ appId, listing }: { appId: string; listing: MarketplaceListingDetail }) {
  const app = useApp(appId)
  const grants = useAppAccess(appId)
  const request = useRequestAppAccess(appId)
  const resultRef = useRef<HTMLHeadingElement>(null)
  const slug = listing.listing.slug

  if (app.isPending || grants.isPending) {
    return <LoadingState label="Loading the app's access…" />
  }
  if (app.isError || grants.isError) {
    const failed = app.isError ? app : grants
    return <ErrorState error={failed.error} onRetry={() => void failed.refetch()} title="The app's access couldn't load" />
  }
  const grant = grants.data.find((g) => g.slug === slug)
  const accessPage = (
    <Link to="/apps/$appId/access" params={{ appId }} className="text-primary underline-offset-4 hover:underline">
      {app.data.name}&apos;s access and secrets
    </Link>
  )

  if (grant?.state === 'active') {
    const needsValues = (listing.detail?.secrets ?? []).filter((s) => s.providedBy !== 'publisher')
    return (
      <div className="flex flex-col gap-4">
        <div className="flex flex-col gap-1">
          <h3 ref={resultRef} tabIndex={-1} className="text-base">
            {app.data.name} has access
          </h3>
          <p className="text-sm text-muted-foreground">
            It may ask for the scope <code className="font-mono text-foreground">{grant.scope}</code>. Manage it on {accessPage}.
          </p>
        </div>
        {needsValues.length > 0 && (
          <Alert tone="info" role="status" title="This workflow can use your own credentials">
            <p>
              Give the values of {needsValues.map((s) => s.name).join(', ')} on {accessPage}.
              {needsValues.some((s) => s.providedBy === 'consumer') && ' Runs are refused until the required ones are set.'}
            </p>
          </Alert>
        )}
        <Requests app={app.data} listing={listing} />
      </div>
    )
  }

  if (grant?.state === 'blocked') {
    return (
      <Alert tone="warning" role="status" title="Blocked">
        <p>{grantStateCopy.blocked.text}</p>
      </Alert>
    )
  }

  const again = grant !== undefined && canRequestAgain(grant.state)
  return (
    <div className="flex flex-col gap-3">
      {again && <p className="text-sm">{grantStateCopy[grant.state].text}</p>}
      {request.isError && (
        <Alert tone="error" role="alert" title="Access wasn't granted">
          <p>{errorMessage(request.error, 'requestAppAccess')}</p>
        </Alert>
      )}
      {listing.status === 'unlisted' ? (
        <p className="text-sm">This workflow isn&apos;t accepting new apps.</p>
      ) : (
        <p className="text-sm text-muted-foreground">
          Access is granted at once. {app.data.name} can then get tokens for this workflow and start runs.
        </p>
      )}
      {listing.status !== 'unlisted' && (
        <div>
          <Button
            pending={request.isPending}
            pendingLabel="Requesting…"
            onClick={() => {
              request.mutate(slug, {
                onSuccess: () => {
                  // The button leaves the page with the grant: focus moves to the result (WCAG 2.4.3).
                  window.requestAnimationFrame(() => resultRef.current?.focus())
                },
              })
            }}
          >
            {again ? 'Request access again' : 'Request access'}
          </Button>
        </div>
      )}
    </div>
  )
}

/**
 * FR-485's "Use in an app" panel: pick one of your apps, request access (FR-486), then see the exact token and start-run
 * requests filled in for that app and this workflow (its client id and the pack's scope; never a secret).
 */
export function UseInAppPanel({ listing }: { listing: MarketplaceListingDetail }) {
  const apps = useApps()
  const [picked, setPicked] = useState<string | null>(null)
  const appId = apps.data?.some((a) => a.id === picked) ? picked : (apps.data?.[0]?.id ?? null)

  let body
  if (apps.isPending) {
    body = <LoadingState label="Loading your apps…" />
  } else if (apps.isError) {
    body = <ErrorState error={apps.error} onRetry={() => void apps.refetch()} title="Your apps couldn't load" />
  } else if (appId === null) {
    body = (
      <div className="flex flex-col gap-2">
        <p className="text-sm">Register an app to call this workflow from your own software.</p>
        <div>
          <Link to="/apps/new" className={buttonClasses('secondary')}>
            Register an app
          </Link>
        </div>
      </div>
    )
  } else {
    body = (
      <div className="flex flex-col gap-4">
        <SelectField
          label="App"
          value={appId}
          onChange={(e) => {
            setPicked(e.target.value)
          }}
        >
          {apps.data.map((a) => (
            <option key={a.id} value={a.id}>
              {a.name}
            </option>
          ))}
        </SelectField>
        <AppAccessForListing key={appId} appId={appId} listing={listing} />
      </div>
    )
  }

  return (
    <section aria-labelledby="listing-use" className={cn(panelClass, 'flex flex-col gap-3 p-4')}>
      <h2 id="listing-use" className="text-lg">
        Use in an app
      </h2>
      {body}
    </section>
  )
}
