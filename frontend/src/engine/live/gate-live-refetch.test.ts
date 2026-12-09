import { QueryClient } from '@tanstack/react-query'
import { describe, expect, it, vi } from 'vitest'

import { engineKeys } from '../api/keys'
import type { RunGate } from '../api/types'
import { applyPipelineLiveEvent } from './pipeline-live'

const gate = {
  id: 'g1',
  runId: 'r1',
  projectId: 'p1',
  type: 'external_action',
  title: 'Send to the CRM',
  stageId: 'draft',
  status: 'approved',
  createdAt: '2026-12-09T10:00:00Z',
  overdue: false,
  payload: { kind: 'external_handler', stage: 'draft' },
} as unknown as RunGate

describe('FR-500: gateUpdated without pack content', () => {
  it('FR500_gate_live_refetch: a gateUpdated message updates the cached gate and refetches the run\'s gates', async () => {
    const queryClient = new QueryClient()
    queryClient.setQueryData<RunGate[]>(engineKeys.gates('r1'), [{ ...gate, status: 'pending' }])
    const invalidate = vi.spyOn(queryClient, 'invalidateQueries')

    await applyPipelineLiveEvent(queryClient, { type: 'gateUpdated', gate })

    expect(queryClient.getQueryData<RunGate[]>(engineKeys.gates('r1'))?.[0]?.status).toBe('approved')
    expect(invalidate).toHaveBeenCalledWith({ queryKey: engineKeys.gates('r1') }, { cancelRefetch: false })
  })
})
