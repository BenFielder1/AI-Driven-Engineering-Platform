import { screen, waitFor, within } from '@testing-library/react'
import { http, HttpResponse } from 'msw'
import { beforeEach, describe, expect, it } from 'vitest'

import type { Schemas } from '../../api/client'
import { runControlDb } from '../../mocks/handlers/engine-run-control'
import { sdlcDefinition } from '../../mocks/handlers/pipeline-definitions'
import { pipelinesDb, projectArtifactKey } from '../../mocks/handlers/pipeline-store'
import { problem } from '../../mocks/handlers/problem'
import { cvFixtureDefinition, handbookFixtureDefinition, seedProjectArtifactVersion } from '../../mocks/handlers/project-artifacts'
import { server } from '../../mocks/server'
import type { ProjectRole } from '../../lib/permissions'
import { installRunControlMocks, memberOf, renderPipeline } from '../run-control/pipeline-harness.test-utils'

const cvPath = '*/api/projects/:id/pipelines/:pipelineId/artifacts/:key'

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions.push(cvFixtureDefinition, handbookFixtureDefinition)
})

/** The Pipeline tab for a member with `role`, with `seed` run against the new project first. */
async function renderAs(role: ProjectRole, seed: (projectId: string) => void = () => undefined) {
  const { project, access } = memberOf(role)
  seed(project.id)
  const utils = await renderPipeline(project.id, access)
  const region = await screen.findByRole('region', { name: 'Project artifacts' })
  return { ...utils, project, region, section: within(region) }
}

/** One artifact's card in the section, by its definition title. */
async function card(region: HTMLElement, title: string) {
  const heading = await within(region).findByRole('heading', { level: 4, name: title })
  const article = heading.closest('article')
  if (!article) {
    throw new Error(`No card for ${title}`)
  }
  return within(article)
}

const cv = (name: string, headline: string) => JSON.stringify({ name, headline })

describe('FR-372: Project artifacts on the Pipeline tab', () => {
  it('FR372_coach_and_fixture_render_from_the_definition_alone: each project-scope artifact once, with its title and format', async () => {
    const { region, section } = await renderAs('contributor')
    // The coach pack's athlete_profile and the fixture's master_cv come from their definitions; run-scope ones don't show.
    const titles = (await section.findAllByRole('heading', { level: 4 })).map((h) => h.textContent)
    expect(titles).toEqual(['Athlete profile', 'Master CV', 'Team handbook'])
    const master = await card(region, 'Master CV')
    expect(await master.findByText('No versions of Master CV yet')).toBeInTheDocument()
    expect(master.getByText(/^JSON/)).toBeInTheDocument()
    expect((await card(region, 'Team handbook')).getByText(/^Markdown/)).toBeInTheDocument()
  })

  it('FR372_shared_key_is_listed_once: pipelines declaring the same key share one history (D-0.8.0-19)', async () => {
    runControlDb.definitions.push({ ...cvFixtureDefinition, pipelineId: 'fixture-cv-2', title: 'Fixture CV 2', hash: 'e'.repeat(64) })
    const { region, section } = await renderAs('viewer')
    await card(region, 'Master CV')
    expect(section.getAllByRole('heading', { level: 4, name: 'Master CV' })).toHaveLength(1)
  })

  it('FR372_empty_state_is_generic: the copy names the artifact from its definition', async () => {
    const { region } = await renderAs('contributor')
    const master = await card(region, 'Master CV')
    expect(await master.findByText('Add a version of Master CV to start runs.')).toBeInTheDocument()
    expect(master.getByText(/No locked version yet/)).toBeInTheDocument()
  })

  it('FR372_contributor_adds_a_version_through_the_schema_editor_and_it_lists_as_draft', async () => {
    const { region, user, project } = await renderAs('contributor')
    const master = await card(region, 'Master CV')
    await user.click(await master.findByRole('button', { name: 'Add version of Master CV' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Add a version of Master CV' }))
    // A flat object schema gets the generated form (FR-362), labelled from the schema's titles.
    expect(dialog.getByLabelText('Upload a JSON file')).toHaveAttribute('type', 'file')
    await user.click(dialog.getByRole('button', { name: 'Add version' }))
    expect(await dialog.findAllByText(/required|Enter/i)).not.toHaveLength(0)
    expect(pipelinesDb.projectArtifacts.get(projectArtifactKey(project.id, 'master_cv')) ?? []).toHaveLength(0)

    await user.type(dialog.getByRole('textbox', { name: 'Full name' }), 'Sam Example')
    await user.type(dialog.getByRole('textbox', { name: 'Headline' }), 'Platform engineer')
    await user.click(dialog.getByRole('button', { name: 'Add version' }))

    await waitFor(() => {
      expect(screen.queryByRole('dialog', { name: 'Add a version of Master CV' })).not.toBeInTheDocument()
    })
    const table = within(await master.findByRole('table', { name: 'Versions of Master CV' }))
    const row = within(table.getByRole('row', { name: /v1/ }))
    expect(row.getByText('Draft')).toBeInTheDocument()
    expect(row.getByText('by Member')).toBeInTheDocument()
    expect(await screen.findByText('Master CV v1 added as a draft.')).toBeInTheDocument()
    // A Contributor can't lock.
    expect(master.queryByRole('button', { name: /^Lock/ })).not.toBeInTheDocument()
    expect(JSON.parse(pipelinesDb.projectArtifacts.get(projectArtifactKey(project.id, 'master_cv'))?.[0]?.content ?? '')).toEqual({
      name: 'Sam Example',
      headline: 'Platform engineer',
    })
  })

  it('FR372_owner_locks_a_draft_and_it_shows_as_newest_locked', async () => {
    const { region, user } = await renderAs('owner', (projectId) => {
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'draft', content: cv('Sam', 'Engineer'), title: 'Master CV' })
    })
    const master = await card(region, 'Master CV')
    await user.click(await master.findByRole('button', { name: 'Lock v1 of Master CV' }))
    const confirm = within(await screen.findByRole('alertdialog', { name: 'Lock Master CV v1?' }))
    await user.click(confirm.getByRole('button', { name: 'Lock version' }))

    const row = within(await master.findByRole('row', { name: /v1/ }))
    expect(await row.findByText('Newest locked')).toBeInTheDocument()
    expect(row.getByText('Locked')).toBeInTheDocument()
    expect(master.getByText(/Newest locked: v1/)).toBeInTheDocument()
    expect(master.queryByRole('button', { name: /^Lock/ })).not.toBeInTheDocument()
    expect(await screen.findByText('Master CV v1 locked. Runs started from now on use it.')).toBeInTheDocument()
  })

  it('FR372_viewer_sees_the_list_with_no_add_or_lock_controls', async () => {
    const { region, section } = await renderAs('viewer', (projectId) => {
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'locked', content: cv('Sam', 'Engineer'), title: 'Master CV' })
      seedProjectArtifactVersion(projectId, 'master_cv', {
        status: 'draft',
        content: cv('Sam', 'Staff engineer'),
        title: 'Master CV',
        createdBy: { id: 'u-pat', name: 'Pat Owner' },
      })
    })
    const master = await card(region, 'Master CV')
    const table = within(await master.findByRole('table', { name: 'Versions of Master CV' }))
    expect(table.getAllByRole('row')).toHaveLength(3)
    // createdBy: "by {name}" when the API names the person, nothing when it is null.
    expect(within(table.getByRole('row', { name: /v2/ })).getByText('by Pat Owner')).toBeInTheDocument()
    expect(within(table.getByRole('row', { name: /v1/ })).queryByText(/^by /)).not.toBeInTheDocument()
    expect(within(table.getByRole('row', { name: /v1/ })).getByText('Newest locked')).toBeInTheDocument()
    expect(section.queryByRole('button', { name: /^Add version/ })).not.toBeInTheDocument()
    expect(section.queryByRole('button', { name: /^Lock/ })).not.toBeInTheDocument()
    expect((await card(region, 'Athlete profile')).getByText(/Runs can start once a Contributor adds a version of Athlete profile/)).toBeInTheDocument()
  })

  it('FR372_only_drafts_newer_than_the_newest_locked_offer_lock (D-0.8.0-19)', async () => {
    const { region } = await renderAs('owner', (projectId) => {
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'superseded', content: cv('Sam', 'One'), title: 'Master CV' })
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'locked', content: cv('Sam', 'Two'), title: 'Master CV' })
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'draft', content: cv('Sam', 'Three'), title: 'Master CV' })
    })
    const master = await card(region, 'Master CV')
    await master.findByRole('button', { name: 'Lock v3 of Master CV' })
    expect(master.getAllByRole('button', { name: /^Lock/ })).toHaveLength(1)
  })

  it('FR372_diff_opens_between_two_versions with the shared diff view', async () => {
    const { region, user } = await renderAs('viewer', (projectId) => {
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'locked', content: cv('Sam', 'Engineer'), title: 'Master CV' })
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'draft', content: cv('Sam', 'Staff engineer'), title: 'Master CV' })
    })
    const master = await card(region, 'Master CV')
    // The newest version shows first, in its format.
    expect(await master.findByRole('group', { name: 'Master CV v2 (JSON)' })).toHaveTextContent('Staff engineer')
    await user.click(master.getByRole('button', { name: 'Compare versions' }))
    const diff = master.getByRole('table', { name: /Changes from v1 to v2: 1 line added, 1 line removed/ })
    expect(within(diff).getByText('"headline": "Staff engineer"', { exact: false })).toBeInTheDocument()
    expect(master.getByRole('combobox', { name: 'From' })).toHaveDisplayValue('v1')
    expect(master.getByRole('combobox', { name: 'To' })).toHaveDisplayValue('v2')
    await user.selectOptions(master.getByRole('combobox', { name: 'From' }), '2')
    expect(master.getByText('Pick two different versions to compare.')).toBeInTheDocument()
  })

  it('FR372_FR525_markdown_artifact_gets_the_shared_markdown_editor_and_upload', async () => {
    const { region, user, project } = await renderAs('contributor')
    const handbook = await card(region, 'Team handbook')
    await user.click(await handbook.findByRole('button', { name: 'Add version of Team handbook' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Add a version of Team handbook' }))
    expect(dialog.getByLabelText('Upload a Markdown file')).toHaveAttribute('accept', expect.stringContaining('.md') as string)
    await user.click(dialog.getByRole('button', { name: 'Add version' }))
    expect(await dialog.findByText('Enter the team handbook text, or upload a file.')).toBeInTheDocument()

    const file = new File(['# Handbook\n\nBe kind.'], 'handbook.md', { type: 'text/markdown' })
    await user.upload(dialog.getByLabelText('Upload a Markdown file'), file)
    await waitFor(() => {
      expect(dialog.getByRole('textbox', { name: 'Team handbook (Markdown)' })).toHaveValue('# Handbook\n\nBe kind.')
    })
    await user.click(dialog.getByRole('button', { name: 'Add version' }))
    expect(await within(await handbook.findByRole('table', { name: 'Versions of Team handbook' })).findByText('Draft')).toBeInTheDocument()
    expect(pipelinesDb.projectArtifacts.get(projectArtifactKey(project.id, 'handbook'))?.[0]?.content).toBe('# Handbook\n\nBe kind.')
  })

  it('FR372_server_input_invalid_lists_the_failing_paths through the shared copy', async () => {
    server.use(
      http.post(`${cvPath}/versions`, () =>
        problem(400, 'INPUT_INVALID', 'The input does not match its schema.', { details: ['master_cv: headline is too long'] }),
      ),
    )
    const { region, user } = await renderAs('contributor')
    const master = await card(region, 'Master CV')
    await user.click(await master.findByRole('button', { name: 'Add version of Master CV' }))
    const dialog = within(await screen.findByRole('dialog', { name: 'Add a version of Master CV' }))
    await user.type(dialog.getByRole('textbox', { name: 'Full name' }), 'Sam')
    await user.type(dialog.getByRole('textbox', { name: 'Headline' }), 'Engineer')
    await user.click(dialog.getByRole('button', { name: 'Add version' }))
    expect(await dialog.findByText("The content doesn't match the artifact's schema. Fix it and try again.")).toBeInTheDocument()
    expect(dialog.getByText('master_cv: headline is too long')).toBeInTheDocument()
  })

  it('FR372_lock_not_draft_shows_the_shared_copy', async () => {
    server.use(http.post(`${cvPath}/versions/:version/lock`, () => problem(409, 'ARTIFACT_NOT_DRAFT', 'The artifact version is not a draft.')))
    const { region, user } = await renderAs('owner', (projectId) => {
      seedProjectArtifactVersion(projectId, 'master_cv', { status: 'draft', content: cv('Sam', 'Engineer'), title: 'Master CV' })
    })
    const master = await card(region, 'Master CV')
    await user.click(await master.findByRole('button', { name: 'Lock v1 of Master CV' }))
    await user.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Lock version' }))
    const alert = await master.findByRole('alert')
    expect(alert).toHaveTextContent("This version isn't a draft any more")
  })

  it('FR372_versions_error_state_offers_a_retry', async () => {
    server.use(http.get(cvPath, ({ params }) => (params.key === 'master_cv' ? problem(500, 'VALIDATION', 'Boom') : HttpResponse.json([]))))
    const { region } = await renderAs('viewer')
    const master = await card(region, 'Master CV')
    expect(await master.findByText("The versions of Master CV couldn't load")).toBeInTheDocument()
    expect(master.getByRole('button', { name: 'Try again' })).toBeInTheDocument()
  })

  it('FR372_section_is_hidden_when_no_pipeline_declares_a_project_artifact', async () => {
    server.use(
      http.get('*/api/pipelines', () =>
        HttpResponse.json<Schemas['PipelineSummaryDto'][]>([
          { id: sdlcDefinition.pipelineId, title: sdlcDefinition.title, version: 1, hash: sdlcDefinition.hash, packId: 'sdlc', runControl: 'host' },
        ]),
      ),
    )
    const { project, access } = memberOf('owner')
    await renderPipeline(project.id, access)
    await screen.findByRole('region', { name: 'Feedback' })
    await waitFor(() => {
      expect(screen.queryByText('Loading project artifacts…')).not.toBeInTheDocument()
    })
    expect(screen.queryByRole('region', { name: 'Project artifacts' })).not.toBeInTheDocument()
  })
})
