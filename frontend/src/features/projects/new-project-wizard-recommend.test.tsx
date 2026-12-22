import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { signInAs } from '../../mocks/handlers/auth'
import { projectsDb } from '../../mocks/handlers/projects'
import { renderRoute } from '../../test/render'
import { RECOMMEND_HAS_CODE } from './wizard-create-error'
import { allowedStackKind, repositoryHasCode } from './wizard-stack'

type User = ReturnType<typeof userEvent.setup>

const next = (user: User) => user.click(screen.getByRole('button', { name: 'Next' }))
const stepHeading = (name: RegExp) => screen.findByRole('heading', { level: 2, name })
const createBody = () =>
  projectsDb.requests.find((r) => r.method === 'POST' && r.path === '/api/projects')?.body as Schemas['CreateProjectRequest'] | undefined

/** A new project (`local` repository, or a GitHub URL) up to the Stack step. */
async function scratchToStack(repo: 'local' | 'github_pat' = 'local') {
  signInAs({ systemRole: 'user' })
  const utils = await renderRoute('/build/new')
  const user = userEvent.setup()
  await stepHeading(/Step 1 of 8: Source/)
  await next(user)
  await user.type(await screen.findByLabelText('Project name'), 'Shop')
  await user.type(screen.getByLabelText('Your idea'), 'Sell posters online.')
  await next(user)
  await stepHeading(/Step 3 of 8: Repository/)
  if (repo === 'local') {
    await user.click(screen.getByRole('radio', { name: 'Local repository' }))
  } else {
    await user.type(screen.getByLabelText('Repository URL'), 'https://github.com/ada/shop')
  }
  await next(user)
  await stepHeading(/Step 4 of 8: Version/)
  await next(user)
  await stepHeading(/Step 5 of 8: Stack/)
  return { ...utils, user }
}

async function stackToCreate(user: User) {
  await next(user)
  await stepHeading(/Step 6 of 8: Configuration/)
  await next(user)
  await stepHeading(/Step 8 of 8: Review & create/)
  await user.click(screen.getByRole('button', { name: 'Create build project' }))
}

describe('Wizard → Recommend a stack (FR-641)', () => {
  it('FR641_a_new_project_defaults_to_recommend_says_what_happens_next_and_opens_on_analysis', async () => {
    const { user, router } = await scratchToStack()

    const group = screen.getByRole('group', { name: 'How should the agents build it?' })
    expect(within(group).getAllByRole('radio').map((r) => r.getAttribute('value'))).toEqual(['recommend', 'compose'])
    expect(within(group).getByRole('radio', { name: 'Recommend a stack (recommended)' })).toBeChecked()
    expect(within(group).getByRole('radio', { name: 'Choose the stack' })).not.toBeChecked()
    expect(screen.queryByText(/No stack \(general\)/)).not.toBeInTheDocument()
    expect(screen.getByText('What happens next')).toBeInTheDocument()
    expect(screen.getByText(/Refinement starts after you approve the stack/)).toBeInTheDocument()

    await next(user)
    await stepHeading(/Step 6 of 8: Configuration/)
    await next(user)
    await stepHeading(/Step 8 of 8: Review & create/)
    expect(screen.getByRole('region', { name: 'Stack' })).toHaveTextContent('Recommend a stack')
    await user.click(screen.getByRole('button', { name: 'Create build project' }))

    await screen.findByRole('heading', { level: 2, name: 'Analysis' })
    const created = projectsDb.projects.at(-1)
    expect(router.state.location.pathname).toBe(`/build/${created?.id ?? ''}/analysis`)
    expect(createBody()).toMatchObject({ source: 'scratch', stackSource: 'recommend' })
    expect(createBody()).not.toHaveProperty('stack')
    expect(createBody()).not.toHaveProperty('deployment')
    expect(created?.currentPhase).toBe('analysis')
  })

  it('FR641_choose_the_stack_sends_the_stack_and_no_stack_source', async () => {
    const { user } = await scratchToStack()
    await user.click(screen.getByRole('radio', { name: 'Choose the stack' }))
    expect(screen.queryByText('What happens next')).not.toBeInTheDocument()
    const layer = (name: string) => screen.findByRole('heading', { level: 3, name })
    await layer('Frontend')
    await user.click(await screen.findByRole('radio', { name: 'React + Vite' }))
    await next(user)
    await layer('Backend')
    await user.click(await screen.findByRole('radio', { name: 'ASP.NET Core' }))
    await next(user)
    await layer('Data')
    await user.click(await screen.findByRole('radio', { name: 'EF Core + PostgreSQL' }))
    await next(user)
    await layer('Version control')
    await user.click(await screen.findByRole('radio', { name: 'GitHub' }))
    await next(user)
    await layer('Deployment')
    await next(user)
    await stepHeading(/Step 6 of 8: Configuration/)
    await next(user)
    await stepHeading(/Step 7 of 8: Deployment/)
    await next(user)
    await stepHeading(/Step 8 of 8: Review & create/)
    await user.click(screen.getByRole('button', { name: 'Create build project' }))
    await waitFor(() => {
      expect(createBody()).toBeDefined()
    })
    expect(createBody()?.stack).toMatchObject({ frontend: { pack: 'fe-react-vite' }, backend: { pack: 'be-aspnet' } })
    expect(createBody()).not.toHaveProperty('stackSource')
  })

  it('FR641_a_repository_that_already_has_code_returns_to_the_stack_step_with_the_way_on', async () => {
    projectsDb.scratchHasCode = true
    const { user } = await scratchToStack('github_pat')
    await stackToCreate(user)

    expect(createBody()).toMatchObject({ stackSource: 'recommend', git: { mode: 'github_pat' } })
    await stepHeading(/Step 5 of 8: Stack/)
    expect(await screen.findAllByText(RECOMMEND_HAS_CODE)).not.toHaveLength(0)
    expect(screen.getByRole('radio', { name: 'Choose the stack' })).toBeInTheDocument()
  })

  it('FR641_recommend_is_for_repositories_without_code_and_infer_for_those_with_code', () => {
    expect(repositoryHasCode({ source: 'scratch', gitMode: 'github_app', repoHasCode: false })).toBe(false)
    expect(repositoryHasCode({ source: 'scratch', gitMode: 'github_app', repoHasCode: true })).toBe(true)
    // A picker's answer doesn't apply once another mode is chosen.
    expect(repositoryHasCode({ source: 'scratch', gitMode: 'local', repoHasCode: true })).toBe(false)
    expect(repositoryHasCode({ source: 'import', gitMode: 'local', repoHasCode: false })).toBe(true)
    expect(allowedStackKind('recommend', true)).toBe('infer')
    expect(allowedStackKind('infer', false)).toBe('recommend')
    expect(allowedStackKind('compose', true)).toBe('compose')
  })
})
