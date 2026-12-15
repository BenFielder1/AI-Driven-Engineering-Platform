import { useEffect, useRef, useState } from 'react'

const entries = (n: number) => `${String(n)} new timeline ${n === 1 ? 'entry' : 'entries'}`

/**
 * SPEC §7: a polite live-region message for timeline entries that arrive without the user asking (live updates
 * refetch the timeline). Entries the user loads with "Load more" or the replay stepper aren't announced: wrap that
 * fetch in `paging`. A page load that fails or brings nothing clears the flag, so the next live entry is announced.
 * FR-570: `describeArrivals(from)` adds what the entries from index `from` on were (gates raised, failures).
 * `pageCount` (the loaded pages): only growth with the same number of pages is announced, i.e. entries arriving at the
 * head of the newest page; a page added by anyone (`fetchNextPage`) is never announced as new entries.
 */
export function useNewEntriesAnnouncement(count: number, ready: boolean, describeArrivals?: (from: number) => string, pageCount?: number) {
  const [announcement, setAnnouncement] = useState('')
  const seen = useRef<number | null>(null)
  const seenPages = useRef<number | undefined>(pageCount)
  const describe = useRef(describeArrivals)
  useEffect(() => {
    describe.current = describeArrivals
  })
  /** The count when a page load started, while it is in flight. */
  const pagingFrom = useRef<number | null>(null)

  useEffect(() => {
    if (!ready) {
      return
    }
    const samePages = pageCount === undefined || seenPages.current === undefined || pageCount === seenPages.current
    seenPages.current = pageCount
    if (seen.current !== null && count > seen.current && pagingFrom.current === null && samePages) {
      const what = describe.current?.(seen.current) ?? ''
      setAnnouncement(what ? `${entries(count - seen.current)}. ${what}` : entries(count - seen.current))
    }
    seen.current = count
    if (pagingFrom.current !== null && count > pagingFrom.current) {
      pagingFrom.current = null
    }
  }, [count, ready, pageCount])

  const paging = (load: () => Promise<{ isError: boolean; data?: { pages: { items: unknown[] }[] } }>) => {
    const from = count
    pagingFrom.current = from
    void load().then((result) => {
      const loaded = result.data?.pages.reduce((n, page) => n + page.items.length, 0) ?? 0
      if (result.isError || loaded <= from) {
        pagingFrom.current = null
      }
    })
  }

  return { announcement, paging }
}
