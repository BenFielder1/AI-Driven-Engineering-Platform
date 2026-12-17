import { ProviderIcon, type ProviderIconSpec } from '../../../components/brand-icons'
import { cn } from '../../../lib/utils'

/**
 * FR-222, FR-594: a monochrome mark beside an integration's name, from the icon set the app shares
 * (`src/components/brand-icons`). Always decorative: the name is the text next to it.
 */
export function IntegrationMark({ icon, className }: { icon: ProviderIconSpec; className?: string }) {
  return <ProviderIcon icon={icon} className={cn('size-5', className)} />
}
