import { screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { seedArtifactHistory } from '../../mocks/handlers/artifacts'
import { addEvent } from '../../mocks/handlers/lifecycle'
import { openOverviewAs } from '../../test/overview'
import { validateArtifactVersionSearch } from '../artifacts/artifact-stage-route'
import { artifactReceipt, gateReceipt } from './activity-receipts'

const SPEC = 'technical_specification'

describe('FR-572: receipts in the Build project activity', () => {
  it('FR572_receipt_rules: artefact events name their version; spec, plan and release gate decisions their card', () => {
    expect(artifactReceipt({ type: 'ARTIFACT_APPROVED', payload: { type: SPEC, version: 2 } })).toEqual({ type: SPEC, version: 2 })
    expect(artifactReceipt({ type: 'ARTIFACT_APPROVED', payload: { type: 'nonsense', version: 2 } })).toBeNull()
    expect(artifactReceipt({ type: 'PHASE_CHANGED', payload: { type: SPEC, version: 2 } })).toBeNull()
    expect(gateReceipt({ type: 'GATE_APPROVED', payload: { type: 'spec_approval', gateId: 'g1' } })).toEqual({
      path: '/build/$projectId/specification',
      hash: 'gate-card-g1',
      label: 'Specification approval',
    })
    // An escalation's stage isn't recorded, and a gate raised isn't a decision.
    expect(gateReceipt({ type: 'GATE_APPROVED', payload: { type: 'escalation', gateId: 'g1' } })).toBeNull()
    expect(gateReceipt({ type: 'GATE_CREATED', payload: { type: 'spec_approval', gateId: 'g1' } })).toBeNull()
    // `?compare=M` rides along with `?version=N` (FR-572's "Changes" link).
    expect(validateArtifactVersionSearch({ version: '3', compare: '2' })).toEqual({ version: 3, compare: 2 })
    expect(validateArtifactVersionSearch({ version: '3', compare: '3' })).toEqual({ version: 3 })
    expect(validateArtifactVersionSearch({ compare: '2' })).toEqual({ version: undefined })
  })

  it('FR572_activity_links_and_restore: a version entry links to it and its changes and offers the restore; a gate decision opens its card', async () => {
    // The project is in Specification, so its spec versions can be restored (FR-58).
    const { project } = await openOverviewAs('owner', { currentPhase: 'specification' }, (p) => {
      seedArtifactHistory(p, SPEC, ['# Spec\n\none', '# Spec\n\ntwo'], 'locked')
      addEvent(p, { type: 'ARTIFACT_APPROVED', category: 'artifact', summary: 'approved', payload: { type: SPEC, version: 1 } })
      addEvent(p, { type: 'ARTIFACT_APPROVED', category: 'artifact', summary: 'approved', payload: { type: SPEC, version: 2 } })
      addEvent(p, { type: 'GATE_APPROVED', category: 'gate', summary: 'approved', payload: { type: 'spec_approval', gateId: 'gate-1', decision: null } })
    })
    const feed = await screen.findByRole('list', { name: 'Activity' })
    const v2 = within(feed).getByRole('link', { name: 'Open Technical specification v2' })
    expect(v2).toHaveAttribute('href', `/build/${project.id}/artifacts/${SPEC}?version=2`)
    expect(within(feed).getByRole('link', { name: 'Changes in Technical specification v2 from v1' })).toHaveAttribute(
      'href',
      `/build/${project.id}/artifacts/${SPEC}?version=2&compare=1`,
    )
    expect(within(feed).queryByRole('link', { name: /Changes in Technical specification v1/ })).not.toBeInTheDocument()
    expect(within(feed).getByRole('link', { name: 'Open the Specification approval gate card' })).toHaveAttribute(
      'href',
      `/build/${project.id}/specification#gate-card-gate-1`,
    )
    // v1 is older than the latest: the existing restore, with its confirmation, where the rules allow it.
    const restore = await within(feed).findByRole('button', { name: 'Restore Technical specification v1' })
    expect(within(feed).queryByRole('button', { name: 'Restore Technical specification v2' })).not.toBeInTheDocument()
    restore.click()
    await waitFor(() => {
      expect(screen.getByRole('dialog', { name: /Restore technical specification v1\?/ })).toBeInTheDocument()
    })
  })

  it('FR572_changes_link_focuses_the_comparison: "Changes" opens the version with the comparison focused', async () => {
    await openOverviewAs('owner', { currentPhase: 'specification' }, (p) => {
      seedArtifactHistory(p, SPEC, ['# Spec\n\none', '# Spec\n\ntwo'], 'locked')
      addEvent(p, { type: 'ARTIFACT_APPROVED', category: 'artifact', summary: 'approved', payload: { type: SPEC, version: 2 } })
    })
    const feed = await screen.findByRole('list', { name: 'Activity' })
    within(feed).getByRole('link', { name: 'Changes in Technical specification v2 from v1' }).click()
    await waitFor(() => {
      expect(document.activeElement).toHaveTextContent('Compare versions')
    })
  })
})
