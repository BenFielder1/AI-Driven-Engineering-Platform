import { renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { CHECKLIST_DISMISSED_KEY, useChecklistDismissed } from './checklist-dismissed'

/** FR-368: the pre-0.8.0 key, no longer read since 0.9.0. */
const RETIRED_CHECKLIST_KEY = 'aide.home.checklist-dismissed'

describe('FR-368: the Home checklist dismissal key', () => {
  it('FR-368 checklist_retired_key_ignored: a dismissal saved only under the pre-0.8.0 key is ignored', () => {
    localStorage.setItem(RETIRED_CHECKLIST_KEY, '1')
    const { result } = renderHook(() => useChecklistDismissed())
    expect(result.current).toBe(false)
  })

  it('FR-368 checklist_key: a dismissal under tevrin.home.checklist-dismissed is read', () => {
    localStorage.setItem(CHECKLIST_DISMISSED_KEY, '1')
    const { result } = renderHook(() => useChecklistDismissed())
    expect(result.current).toBe(true)
  })
})
