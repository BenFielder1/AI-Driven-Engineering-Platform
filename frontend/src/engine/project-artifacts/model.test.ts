import { describe, expect, it } from 'vitest'

import type { ProjectArtifactVersion } from '../api/types'
import { canCompare, collapseDiff, lineDiff, maxCompareCells } from '../diff/line-diff'
import { cvFixtureDefinition } from '../../mocks/handlers/project-artifacts'
import { intakeDefinition } from '../../mocks/handlers/engine-run-control'
import { editableContent, isLockable, newestLocked, projectArtifactsOf } from './model'

const version = (n: number, status: ProjectArtifactVersion['status'], content = '{}'): ProjectArtifactVersion => ({
  id: `id-${String(n)}`,
  key: 'k',
  title: 'K',
  version: n,
  parentVersion: n > 1 ? n - 1 : null,
  status,
  hash: 'h',
  intact: true,
  content,
  agentRunId: null,
  createdAt: '2026-11-20T09:00:00Z',
  approvedAt: null,
})

describe('FR-372: project artifact rules in the UI', () => {
  it('FR372_project_artifacts_of_lists_project_scope_once_per_key', () => {
    const second = { ...cvFixtureDefinition, pipelineId: 'other' }
    const entries = projectArtifactsOf([intakeDefinition, cvFixtureDefinition, second])
    expect(entries.map((e) => [e.key, e.pipelineId])).toEqual([['master_cv', 'fixture-cv']])
  })

  it('FR372_newest_locked_and_lockable_follow_D_0_8_0_19', () => {
    const versions = [version(3, 'draft'), version(2, 'locked'), version(1, 'superseded')]
    expect(newestLocked(versions)).toBe(2)
    expect(newestLocked([version(1, 'draft')])).toBeNull()
    expect(isLockable(version(3, 'draft'), 2)).toBe(true)
    expect(isLockable(version(1, 'draft'), 2)).toBe(false)
    expect(isLockable(version(2, 'locked'), 2)).toBe(false)
    expect(isLockable(version(1, 'draft'), null)).toBe(true)
  })

  it('FR372_editable_content_parses_json_and_keeps_markdown', () => {
    expect(editableContent(version(1, 'draft', '{"a":1}'), 'json')).toEqual({ a: 1 })
    expect(editableContent(version(1, 'draft', 'not json'), 'json')).toBeUndefined()
    expect(editableContent(version(1, 'draft', '# Hi'), 'markdown')).toBe('# Hi')
    expect(editableContent(undefined, 'json')).toBeUndefined()
  })

  it('FR372_line_diff_marks_changes_and_collapses_far_context', () => {
    const lines = lineDiff('a\nb\nc', 'a\nB\nc')
    expect(lines.map((l) => [l.kind, l.text])).toEqual([
      ['context', 'a'],
      ['removed', 'b'],
      ['added', 'B'],
      ['context', 'c'],
    ])
    const long = Array.from({ length: 20 }, (_, i) => `line ${String(i)}`)
    const changed = [...long.slice(0, 19), 'last']
    const collapsed = collapseDiff(lineDiff(long.join('\n'), changed.join('\n')))
    expect(collapsed[0]).toMatchObject({ kind: 'skipped', skipped: 16, oldLine: 1, newLine: 1 })
    expect(collapseDiff(lineDiff('same', 'same'))).toEqual([{ kind: 'skipped', oldLine: 1, newLine: 1, text: '', skipped: 1 }])
  })

  it('FR372_very_large_pairs_are_not_compared_in_the_browser', () => {
    const side = Math.ceil(Math.sqrt(maxCompareCells))
    const big = Array.from({ length: side }, () => 'x').join('\n')
    expect(canCompare('a', 'b')).toBe(true)
    expect(canCompare(big, big)).toBe(false)
  })
})
