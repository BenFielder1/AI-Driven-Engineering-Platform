import { formatRelativeTime } from './labels'
import { formatDateTime, useDisplayTimeZone } from '../../lib/format'

/** "3 hours ago", with the absolute date and time (in the user's zone, FR-590) as the title and the ISO value for machines. */
export function RelativeTime({ iso }: { iso: string }) {
  const timeZone = useDisplayTimeZone()
  return (
    <time dateTime={iso} title={formatDateTime(iso, timeZone)}>
      {formatRelativeTime(iso)}
    </time>
  )
}
