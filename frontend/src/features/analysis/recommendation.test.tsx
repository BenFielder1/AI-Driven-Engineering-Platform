import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http } from 'msw'
import { describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { contextualErrorMessages } from '../../lib/errors'
import type { ProjectRole } from '../../lib/permissions'
import { failStackAnalysis } from '../../mocks/handlers/analysis'
import { authDb } from '../../mocks/handlers/auth'
import { connectGitHub } from '../../mocks/handlers/github'
import { seedPlatformConnection } from '../../mocks/handlers/platform-connections'
import { problem } from '../../mocks/handlers/problem'
import { nothingFitsAdvice, sampleAdvice } from '../../mocks/handlers/stack-advice'
import { finishRecommendation, seedRecommendation } from '../../mocks/handlers/stack-advice-seed'
import { server } from '../../mocks/server'
import { seedProjectAs } from '../../test/artifacts'
import { projectEvent } from '../../test/fake-live'
import { requestsTo } from '../../test/project-settings'
import { renderRoute } from '../../test/render'
import { ANALYSIS_RETURN_KEY, parseAnalysisReturn } from './analysis-return'
import { parseStackProfile } from './stack-profile-format'

async function open(role: ProjectRole, init: Parameters<typeof seedRecommendation>[1] = {}, connected: Schemas['PlatformProvider'][] = []) {
  const project = seedProjectAs(role, (p) => {
    seedRecommendation(p, init)
  })
  const userId = authDb.users.at(-1)?.id ?? ''
  connectGitHub(userId)
  for (const provider of connected) {
    seedPlatformConnection({ userId, provider })
  }
  const utils = await renderRoute(`/build/${project.id}/analysis`)
  await screen.findByRole('heading', { level: 2, name: 'Analysis' })
  await waitFor(() => {
    expect(screen.queryByText('Loading the analysis…')).not.toBeInTheDocument()
  })
  return { ...utils, project, user: userEvent.setup() }
}

const row = (layer: string) => within(screen.getByTestId(`recommended-${layer}`))
const button = (name: string) => screen.getByRole('button', { name })
const runs = () => requestsTo('POST', '/analysis/run').map((r) => r.body)

describe('Analysis → the stack recommendation (FR-644)', () => {
  it('FR644_one_row_per_layer_with_choice_reason_alternatives_and_connection', async () => {
    await open('owner', {}, ['vercel'])

    const list = await screen.findByRole('list', { name: 'Stack layers' })
    expect(within(list).getAllByRole('heading', { level: 4 }).map((h) => h.textContent)).toEqual([
      'Frontend', 'Backend', 'Data', 'Version control', 'Frontend host', 'Backend host', 'Database host',
    ])
    expect(row('frontend').getByText('React + Vite')).toBeInTheDocument()
    expect(row('frontend').getByText('The app is behind a sign-in, so it needs no server rendering.')).toBeInTheDocument()
    expect(row('frontend').getByRole('list', { name: 'Frontend alternatives' })).toHaveTextContent('Vue: A smaller API to learn.')
    // Nothing to connect: no badge at all.
    expect(row('frontend').queryByText(/onnect/)).not.toBeInTheDocument()
    expect(row('frontendHost').getByText('Connected')).toBeInTheDocument()
    expect(row('backendHost').getByText('Needs a connection')).toBeInTheDocument()
    expect(row('backendHost').getByRole('link', { name: 'Connect Render for Backend host' })).toHaveAttribute(
      'href',
      '/settings/connections#deployment-platforms-title',
    )
    // The codebase summary is for existing code.
    expect(screen.queryByRole('region', { name: 'Codebase summary' })).not.toBeInTheDocument()
  })

  it('FR643_missing_connections_warn_with_the_connected_only_alternative_and_never_block_approval', async () => {
    const { user, project } = await open('owner', { advice: sampleAdvice({ differentStack: 'With only Vercel connected, a Next.js app would fit.' }) }, ['vercel'])

    // Render hosts two layers and is named once.
    expect(await screen.findByText('A connection is missing')).toBeInTheDocument()
    expect(screen.getByText(/Render isn't connected\. You can approve the stack without it/)).toBeInTheDocument()
    expect(screen.getByText('With only Vercel connected, a Next.js app would fit.')).toBeInTheDocument()

    await user.click(button('Approve'))
    await user.click(within(await screen.findByRole('dialog', { name: 'Approve stack profile v1?' })).getByRole('button', { name: /^Approve/ }))
    expect(await screen.findByText('Approved and locked')).toBeInTheDocument()
    expect(project.stack?.composition?.frontend?.pack).toBe('fe-react-vite')

    await user.click(await screen.findByRole('button', { name: 'Continue to Refinement' }))
    await screen.findByRole('heading', { level: 2, name: 'Refinement' })
    expect(project.currentPhase).toBe('refinement')
  })

  it.each(['queued', 'running'] as const)('FR644_while_the_advisor_is_%s_the_recommendation_arrives_live', async (run) => {
    const { live, project } = await open('owner', { run })
    const section = screen.getByRole('region', { name: 'Stack Advisor' })
    expect(within(section).getByRole('status')).toHaveTextContent(
      run === 'queued' ? 'The Stack Advisor is about to start.' : 'The Stack Advisor is reading your idea.',
    )
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()

    finishRecommendation(project)
    live.latest.emit(projectEvent(project.id, 'run', { type: 'RUN_COMPLETED' }))
    expect(await screen.findByRole('list', { name: 'Stack layers' })).toBeInTheDocument()
    expect(button('Approve')).toBeEnabled()
  })

  it('FR644_nothing_fits_says_so_and_offers_choose_the_stack', async () => {
    const { user } = await open('owner', { advice: nothingFitsAdvice() })
    expect(await screen.findByText('Nothing in the catalog fits this idea')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Recommended stack' })).toHaveTextContent('The catalog has web stacks only')
    expect(screen.getByRole('list', { name: 'Not covered by the catalog' })).toHaveTextContent('Device firmware: No catalog option builds or ships firmware.')
    expect(button('Approve')).toBeDisabled()
    expect(screen.getByTestId('approve-reason')).toHaveTextContent('Choose the stack first.')
    expect(screen.queryByText(/No stack \(general\)/)).not.toBeInTheDocument()

    await user.click(button('Choose the stack'))
    expect(await screen.findByRole('heading', { level: 4, name: 'Pick each layer' })).toBeInTheDocument()
  })

  it('FR644_an_invalid_answer_is_explained_and_the_owner_asks_again', async () => {
    const { user } = await open('owner', { run: 'failed', runError: { code: 'STACK_PROFILE_INVALID', message: 'backend: unknown option' } })
    expect(await screen.findByText('The Stack Advisor failed')).toBeInTheDocument()
    expect(screen.getByText(/didn't fit the stack catalog, even after a second try/)).toBeInTheDocument()

    await user.click(button('Ask again'))
    await waitFor(() => {
      expect(runs()).toEqual([{ mode: 'recommend' }])
    })
    expect(await screen.findByText('The Stack Advisor is about to start.', { exact: false })).toBeInTheDocument()
  })

  it('FR644_after_a_failure_the_owner_can_choose_every_layer_from_a_blank_profile', async () => {
    const { user } = await open('owner', { run: 'failed', runError: { code: 'STACK_PROFILE_INVALID', message: 'x' } })
    await user.click(await screen.findByRole('button', { name: 'Choose the stack' }))
    await user.selectOptions(await screen.findByLabelText('Frontend option'), 'fe-react-vite')
    await user.selectOptions(screen.getByLabelText('Backend option'), 'be-aspnet')
    await user.selectOptions(screen.getByLabelText('Data option'), 'data-efcore-postgres')
    await user.click(button('Save as new draft'))

    expect(await screen.findByText(/A person chose this stack\. There is no recommendation/)).toBeInTheDocument()
    expect(row('backend').getByText('ASP.NET Core')).toBeInTheDocument()
  })

  it('FR644_the_owner_changes_a_layer_with_the_recommendation_in_sight', async () => {
    const { user } = await open('owner')
    await user.click(await screen.findByRole('button', { name: 'Change the stack' }))
    expect(await screen.findByText(/^Recommended: React \+ Vite · The app is behind a sign-in/)).toBeInTheDocument()
    expect(screen.getByText('Recommended: Vercel')).toBeInTheDocument()
    await user.selectOptions(screen.getByLabelText('Frontend option'), 'fe-vue')
    await user.click(button('Save as new draft'))

    expect(await screen.findByText('Changed by a person.')).toBeInTheDocument()
    const saved = requestsTo('POST', '/artifacts/stack_profile').at(-1)?.body as Schemas['CreateArtifactDraftRequest'] | undefined
    expect(parseStackProfile(saved?.content ?? '')?.document.layers.frontend.option).toBe('fe-vue')
    expect(row('frontend').getByText('Vue')).toBeInTheDocument()
    expect(row('frontend').getByText(/Recommended: React \+ Vite\./)).toBeInTheDocument()
    // The advisor's note on that alternative is now the reason, so it isn't listed twice.
    expect(row('frontend').getByText('A smaller API to learn.')).toBeInTheDocument()
    expect(row('frontend').queryByRole('list')).not.toBeInTheDocument()
  })

  it('FR645_ask_again_and_reject_run_the_stack_advisor', async () => {
    const { user } = await open('owner')
    await user.click(await screen.findByRole('button', { name: 'Reject' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Reject stack profile v1?' })
    expect(dialog).toHaveTextContent('the Stack Advisor runs again with your feedback')
    await user.type(within(dialog).getByLabelText(/Feedback for the Stack Advisor/), 'Keep everything on one platform')
    await user.click(within(dialog).getByRole('button', { name: /^Reject/ }))
    expect(await screen.findByText(/The Stack Advisor is about to start/)).toBeInTheDocument()
  })

  it('FR645_the_approved_stack_stays_in_force_while_a_newer_draft_is_open_and_after_it_is_rejected', async () => {
    const { user, live, project } = await open('owner', { profileStatus: 'locked' }, ['vercel'])
    expect(await screen.findByRole('button', { name: 'Continue to Refinement' })).toBeEnabled()
    expect(screen.queryByTestId('approved-in-force')).not.toBeInTheDocument()

    // Asked again: v1 stays usable while the advisor works, and while v2 is a draft.
    await user.click(button('Ask again'))
    await screen.findByText(/The Stack Advisor is about to start/)
    expect(button('Continue to Refinement')).toBeEnabled()
    finishRecommendation(project)
    live.latest.emit(projectEvent(project.id, 'run', { type: 'RUN_COMPLETED' }))
    expect(await screen.findByTestId('approved-in-force')).toHaveTextContent('v1 is the approved stack.')
    expect(button('Approve')).toBeEnabled()
    expect(screen.getByRole('region', { name: 'Deployment setup' })).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Continue' })).toHaveTextContent('The project continues with the approved stack, v1.')

    await user.click(button('Reject'))
    const dialog = await screen.findByRole('alertdialog', { name: 'Reject stack profile v2?' })
    await user.type(within(dialog).getByLabelText(/Feedback for the Stack Advisor/), 'Keep v1')
    await user.click(within(dialog).getByRole('button', { name: /^Reject/ }))
    await waitFor(() => {
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    })
    await screen.findByText(/The Stack Advisor is about to start/)
    expect(screen.getByTestId('approved-in-force')).toHaveTextContent('v1 is the approved stack.')
    expect(screen.getByRole('region', { name: 'Deployment setup' })).toBeInTheDocument()

    await user.click(button('Continue to Refinement'))
    await screen.findByRole('heading', { level: 2, name: 'Refinement' })
    expect(project.currentPhase).toBe('refinement')
  })

  it('FR645_without_an_approved_version_a_draft_offers_neither_continue_nor_deployment_setup', async () => {
    await open('owner')
    await screen.findByRole('list', { name: 'Stack layers' })
    expect(screen.queryByRole('button', { name: 'Continue to Refinement' })).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Deployment setup' })).not.toBeInTheDocument()
  })

  it('FR645_ask_again_is_offered_beside_approve_and_explains_a_refusal', async () => {
    const { user } = await open('owner')
    server.use(http.post('*/api/projects/:id/analysis/run', () => problem(409, 'WRONG_PHASE', 'No.')))
    await user.click(await screen.findByRole('button', { name: 'Ask again' }))
    expect(await screen.findByText(contextualErrorMessages.runStackAdvisor.WRONG_PHASE)).toBeInTheDocument()
  })

  it.each(['contributor', 'viewer'] as const)('FR644_a_%s_sees_the_recommendation_read_only', async (role) => {
    await open(role)
    expect(await screen.findByRole('list', { name: 'Stack layers' })).toBeInTheDocument()
    expect(row('backendHost').getByText('Needs a connection')).toBeInTheDocument()
    expect(row('backendHost').queryByRole('link')).not.toBeInTheDocument()
    for (const name of ['Approve', 'Change the stack', 'Ask again', 'Reject']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument()
    }
    expect(screen.getByText('Only build project Owners can change or approve the stack, or ask again.')).toBeInTheDocument()
  })

  it('FR644_a_contributor_sees_a_failure_without_the_owners_actions', async () => {
    const { project } = await open('contributor', { run: 'running' })
    failStackAnalysis(project)
    await renderRoute(`/build/${project.id}/analysis`)
    expect(await screen.findByText('Only build project Owners can ask again or choose the stack.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Ask again' })).not.toBeInTheDocument()
  })

  it('FR644_once_the_project_moved_on_the_page_is_a_read_only_record', async () => {
    await open('owner', { phase: 'refinement', profileStatus: 'locked' })
    expect(await screen.findByText('The stack is approved')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Ask again' })).not.toBeInTheDocument()
  })
})

describe('Analysis → Connections and back (FR-643, FR-644)', () => {
  it('FR643_connect_opens_connections_which_leads_back_to_the_same_layer_now_connected', async () => {
    const { user, project, router } = await open('owner')
    await user.click(row('frontendHost').getByRole('link', { name: 'Connect Vercel for Frontend host' }))
    expect(await screen.findByText('You were agreeing a stack')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/settings/connections')

    seedPlatformConnection({ userId: authDb.users.at(-1)?.id ?? '', provider: 'vercel' })
    await user.click(screen.getByRole('link', { name: 'Back to the stack recommendation' }))
    expect(await screen.findByRole('list', { name: 'Stack layers' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe(`/build/${project.id}/analysis`)
    await waitFor(() => {
      expect(row('frontendHost').getByText('Connected')).toBeInTheDocument()
    })
    expect(screen.getByRole('heading', { level: 4, name: 'Frontend host' })).toHaveFocus()
    // Used once.
    expect(sessionStorage.getItem(ANALYSIS_RETURN_KEY)).toBeNull()
  })

  it('FR643_connections_shows_no_way_back_without_a_recommendation_to_return_to', () => {
    expect(parseAnalysisReturn(null)).toBeNull()
    expect(parseAnalysisReturn('not json')).toBeNull()
    expect(parseAnalysisReturn('{"projectId":"a"}')).toBeNull()
  })
})
