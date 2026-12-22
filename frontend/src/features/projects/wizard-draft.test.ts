import { describe, expect, it } from 'vitest'

import { hasWizardDraft, readWizardDraft, WIZARD_DRAFT_KEY } from './wizard-draft'

/** FR-368: the pre-0.8.0 key, no longer read since 0.9.0. */
const RETIRED_WIZARD_DRAFT_KEY = 'aide.new-project-wizard.draft'

describe('FR-368: the new-project wizard draft key', () => {
  it('FR-368 wizard_draft_retired_key_ignored: a draft saved only under the pre-0.8.0 key is ignored', () => {
    sessionStorage.setItem(RETIRED_WIZARD_DRAFT_KEY, JSON.stringify({ values: { name: 'Inventory tracker' }, step: 2 }))
    expect(hasWizardDraft()).toBe(false)
    expect(readWizardDraft()).toBeNull()
  })

  it('FR-368 wizard_draft_key: a draft under tevrin.new-project-wizard.draft is read', () => {
    sessionStorage.setItem(WIZARD_DRAFT_KEY, JSON.stringify({ values: { name: 'Inventory tracker' }, step: 2 }))
    expect(hasWizardDraft()).toBe(true)
    expect(readWizardDraft()?.step).toBe(2)
  })
})

describe('FR-641: a draft saved before Recommend a stack', () => {
  const save = (values: Record<string, unknown>) => {
    sessionStorage.setItem(WIZARD_DRAFT_KEY, JSON.stringify({ values: { name: 'Inventory tracker', ...values }, step: 4 }))
    return readWizardDraft()?.values.stackKind
  }

  it('FR641_draft_with_no_stack_general_falls_back_to_recommend, or to infer for a repository with code', () => {
    expect(save({ source: 'scratch', stackKind: 'general' })).toBe('recommend')
    expect(save({ source: 'import', gitMode: 'local', stackKind: 'general' })).toBe('infer')
  })

  it('FR641_draft_keeps_a_choice_that_is_still_offered', () => {
    expect(save({ source: 'scratch', stackKind: 'compose' })).toBe('compose')
    expect(save({ source: 'import', gitMode: 'local', stackKind: 'infer' })).toBe('infer')
  })
})
