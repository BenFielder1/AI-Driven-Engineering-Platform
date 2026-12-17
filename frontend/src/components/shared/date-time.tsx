import { formatDateTime, useDisplayTimeZone } from '../../lib/format'

/**
 * FR-590: a date and time as `<time>`, in the zone the user chose (Settings → Appearance). It re-renders when the zone
 * changes, so pages already open follow the account's value as soon as it loads.
 */
export function DateTime({ iso, className }: { iso: string; className?: string }) {
  const timeZone = useDisplayTimeZone()
  return (
    <time dateTime={iso} className={className}>
      {formatDateTime(iso, timeZone)}
    </time>
  )
}
