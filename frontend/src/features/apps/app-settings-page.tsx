import { PageHeader } from '../../components/shared/page-header'
import { SkeletonPage } from '../../components/shared/skeletons'
import { buttonClasses } from '../../components/ui/button-classes'
import { ErrorState } from '../../components/ui/states'
import { isApiError } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { AppNotFound } from './app-detail-page'
import { AppLlmSettings } from './app-llm-form'
import { useApp } from './apps-api'

/** /apps/{id}/settings (SPEC §7, FR-497): the app's LLM binding. The name and details are edited on the app's page. */
export function AppSettingsPage({ appId }: { appId: string }) {
  const app = useApp(appId)
  if (app.isPending) {
    return <SkeletonPage />
  }
  if (app.isError) {
    if (isApiError(app.error, 'NOT_FOUND') || isApiError(app.error, 'FORBIDDEN')) {
      return <AppNotFound />
    }
    return <ErrorState error={app.error} onRetry={() => void app.refetch()} title="The app couldn't load" />
  }
  return (
    <>
      <PageHeader
        title={`${app.data.name} settings`}
        description="What the app's runs use."
        actions={
          <Link to="/apps/$appId" params={{ appId }} className={buttonClasses('ghost')}>
            Back to the app
          </Link>
        }
        className="mb-6"
      />
      <div className="flex max-w-3xl flex-col gap-6">
        <AppLlmSettings appId={appId} />
      </div>
    </>
  )
}
