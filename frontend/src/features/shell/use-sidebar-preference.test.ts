import { act, renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { readSidebarMode, SIDEBAR_STORAGE_KEY, useSidebarPreference } from './use-sidebar-preference'

/** FR-368: the pre-0.8.0 key, no longer read since 0.9.0. */
const RETIRED_SIDEBAR_KEY = 'aide.sidebar'

describe('FR-326, FR-368: the sidebar preference key', () => {
  it('FR-326 sidebar_key: the pin is stored under tevrin.sidebar', () => {
    expect(SIDEBAR_STORAGE_KEY).toBe('tevrin.sidebar')
    localStorage.setItem(SIDEBAR_STORAGE_KEY, 'collapsed')
    expect(readSidebarMode()).toBe('collapsed')
  })

  it('FR-368 sidebar_retired_key_ignored: a pin saved only under the pre-0.8.0 key is ignored (auto)', () => {
    localStorage.setItem(RETIRED_SIDEBAR_KEY, 'expanded')
    expect(readSidebarMode()).toBe('auto')

    const { result } = renderHook(() => useSidebarPreference())
    expect(result.current.mode).toBe('auto')
    act(() => {
      result.current.toggle()
    })
    expect(localStorage.getItem(SIDEBAR_STORAGE_KEY)).not.toBeNull()
  })
})
