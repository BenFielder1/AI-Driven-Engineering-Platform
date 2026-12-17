import { PageHeader } from '../../components/ui/states'
import { ApiTokensSection } from '../account/api-tokens-section'

/** /settings/tokens (FR-4, FR-586): personal API tokens, as on 1.0.0's Account page. */
export function TokensPage() {
  return (
    <div className="flex flex-col gap-6">
      <PageHeader title="API tokens" description="Tokens for your scripts and tools to call the Tevrin API as you." />
      <ApiTokensSection />
    </div>
  )
}
