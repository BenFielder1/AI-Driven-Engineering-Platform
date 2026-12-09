import { panelClass } from '../../components/shared/panel-class'
import { Alert } from '../../components/ui/alert'
import { buttonClasses } from '../../components/ui/button-classes'
import { LoadingState } from '../../components/ui/states'
import { errorMessage } from '../../lib/errors'
import { Link } from '../../lib/navigation'
import { cn } from '../../lib/utils'
import { bindingStatus, hasBinding, unusableReason } from './app-llm-model'
import { useAppLlmBinding } from './llm-api'

/**
 * FR-497 on the app's overview: "Runs use <provider>/<model> with <connection>", or "No LLM set: runs are refused with
 * PROVIDER_NOT_CONFIGURED", with a link to the app's Settings page to set it.
 */
export function AppLlmStatus({ appId }: { appId: string }) {
  const binding = useAppLlmBinding(appId)
  const set = binding.isSuccess && hasBinding(binding.data)
  const reason = binding.isSuccess ? unusableReason(binding.data) : null
  return (
    <section aria-labelledby="app-llm-status-title" className={cn(panelClass, 'flex flex-col gap-3 p-4 sm:p-6')}>
      <h2 id="app-llm-status-title" className="text-lg">
        LLM
      </h2>
      {binding.isPending && <LoadingState label="Loading the LLM binding…" />}
      {binding.isError && <p className="text-sm text-destructive">{errorMessage(binding.error)}</p>}
      {binding.isSuccess &&
        (set && reason === null ? (
          <p className="text-sm" data-testid="app-llm-status">
            {bindingStatus(binding.data)}
          </p>
        ) : (
          <Alert tone="warning" role="status" title={bindingStatus(binding.data)}>
            {reason !== null && <p>{reason}</p>}
          </Alert>
        ))}
      <div>
        <Link to="/apps/$appId/settings" params={{ appId }} className={buttonClasses('secondary')}>
          {set ? 'Change the LLM' : 'Set the LLM'}
        </Link>
      </div>
    </section>
  )
}
