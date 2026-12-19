import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { LlmRefusal } from '../../../components/shared/llm-refusal'
import { ApiError } from '../../../lib/errors'
import { fixtures } from '../../../mocks/handlers/user-pack-store'
import type { ProjectRole } from '../../../lib/permissions'
import { renderWithProviders } from '../../../test/render'
import { engineMemberOf } from '../../engine-projects/project/engine-project.test-utils'
import { ProjectContext } from '../../projects/project-context'
import { useProject } from '../../projects/projects-api'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { LlmRefusalAgentsProvider } from './llm-refusal-agents'

const refused = new ApiError({
  status: 409,
  errorCode: 'MODEL_UNAVAILABLE',
  agents: [
    { agent: 'writer', provider: 'gemini', model: 'gemini-3.8-flash' },
    { agent: 'editor', provider: 'anthropic', model: 'claude-haiku-4-5' },
  ],
})

/** A refusal inside the engine project's context, as the engine project layout renders it. */
function Probe({ projectId }: { projectId: string }) {
  const project = useProject(projectId)
  if (!project.data) {
    return null
  }
  return (
    <ProjectContext value={project.data}>
      <LlmRefusalAgentsProvider>
        <LlmRefusal error={refused} project={{ id: projectId, kind: 'engine' }} />
      </LlmRefusalAgentsProvider>
    </ProjectContext>
  )
}

function ownPack(role: ProjectRole) {
  // The writer has its own choice; the editor is on the project default.
  return userPackMemberOf(role, {
    agents: [
      fixtures.agent('writer', { title: 'Writer', model: 'gemini-3.8-flash', llm: { provider: 'gemini', model: 'gemini-3.8-flash' } }),
      fixtures.agent('editor', { title: 'Editor' }),
    ],
  })
}

describe('FR-610: a model refusal links an agent’s editor only where it can be fixed there', () => {
  it('FR610_own_pack_agent_with_own_choice_links_its_editor_and_the_rest_link_settings', async () => {
    const { project } = ownPack('contributor')
    renderWithProviders(<Probe projectId={project.id} />)
    const refusal = await screen.findByTestId('llm-refusal')
    const edit = await within(refusal).findByRole('link', { name: 'Edit Writer' })
    expect(edit).toHaveAttribute('href', `/engine/${project.id}/agents/writer`)
    expect(within(refusal).queryByRole('link', { name: 'Edit Editor' })).not.toBeInTheDocument()
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute('href', `/engine/${project.id}/settings/llm`)
    expect(refusal).toHaveTextContent('Choose another model for the linked agents in the pack, and for the others in the LLM settings')
  })

  it('FR610_reader_of_an_own_pack_gets_settings_only', async () => {
    const { project } = ownPack('viewer')
    renderWithProviders(<Probe projectId={project.id} />)
    const refusal = await screen.findByTestId('llm-refusal')
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toBeInTheDocument()
    expect(within(refusal).queryByRole('link', { name: /^Edit / })).not.toBeInTheDocument()
  })

  it('FR610_official_pack_links_settings_not_an_agent_editor', async () => {
    const { project } = engineMemberOf('owner')
    renderWithProviders(<Probe projectId={project.id} />)
    const refusal = await screen.findByTestId('llm-refusal')
    expect(within(refusal).getByRole('link', { name: 'Open LLM settings' })).toHaveAttribute('href', `/engine/${project.id}/settings/llm`)
    expect(within(refusal).queryByRole('link', { name: /^Edit / })).not.toBeInTheDocument()
    expect(refusal).toHaveTextContent('Choose another model for each agent in the LLM settings, then start again.')
  })
})
