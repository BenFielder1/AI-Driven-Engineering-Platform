import { cleanup, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'

import { fixtures, nextVersion } from '../../../mocks/handlers/user-pack-store'
import { axeViolations } from '../../../test/axe'
import { requestsTo } from '../../../test/project-settings'
import { openEngine } from '../../engine-projects/project/engine-project.test-utils'
import { userPackMemberOf } from '../pack-builder.test-utils'
import { DRAFT_2020_12, fieldProblems, fieldsFromSchema, schemaFromFields } from './schema-fields'

const postDraft = () => fixtures.template('post_draft', { title: 'Post draft' })

describe('FR-454: artefact templates', () => {
  it('FR454_list: lists templates with their format; artefact templates live under /templates', async () => {
    const { project } = userPackMemberOf('contributor', { artifacts: [postDraft(), fixtures.template('brief', { title: 'Brief', format: 'markdown', schema: null, input: true })] })
    await openEngine(`/engine/${project.id}/templates`)
    const list = await screen.findByRole('list', { name: 'Artefact templates' })
    expect(within(list).getByRole('link', { name: 'Post draft' })).toHaveAttribute('href', `/engine/${project.id}/templates/post_draft`)
    expect(list).toHaveTextContent('Markdown · run input')
    expect(screen.getByRole('button', { name: 'Upload a template' })).toBeInTheDocument()
  })

  it('FR454_empty_viewer: an empty pack says so; a Viewer has no New or Upload and reads the template', async () => {
    const { project } = userPackMemberOf('viewer', { artifacts: [] })
    await openEngine(`/engine/${project.id}/templates`)
    expect(await screen.findByText('No artefact templates yet')).toBeInTheDocument()
    expect(screen.getByText('This pack has no artefact templates yet.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'New artefact template' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Upload a template' })).not.toBeInTheDocument()

    cleanup()
    const viewer = userPackMemberOf('viewer', { artifacts: [postDraft()] })
    await openEngine(`/engine/${viewer.project.id}/templates/post_draft`)
    expect(await screen.findByLabelText('Name of field 1')).toHaveAttribute('readonly')
    expect(screen.queryByRole('button', { name: 'Add a field' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument()
  })

  it('FR454_sample_check: a sample without a required property names it; a matching sample passes', async () => {
    const { project } = userPackMemberOf('contributor', { artifacts: [postDraft()] })
    const { user } = await openEngine(`/engine/${project.id}/templates/post_draft`)
    const check = await screen.findByRole('region', { name: 'Check a sample' })
    await user.type(within(check).getByLabelText('Sample (JSON)'), '{{"body": "Hello"}')
    await user.click(within(check).getByRole('button', { name: 'Check the sample' }))
    expect(within(within(check).getByRole('list', { name: 'Sample problems' })).getByText('title is required')).toBeInTheDocument()

    await user.clear(within(check).getByLabelText('Sample (JSON)'))
    await user.type(within(check).getByLabelText('Sample (JSON)'), '{{"title": "Launch"}')
    await user.click(within(check).getByRole('button', { name: 'Check the sample' }))
    expect(await within(check).findByText('The sample matches the schema.')).toBeInTheDocument()
  })

  it('FR454_invalid_schema: an invalid schema saved as raw JSON gives 400 VALIDATION under the schema', async () => {
    const { project } = userPackMemberOf('contributor', { artifacts: [postDraft()] })
    const { user } = await openEngine(`/engine/${project.id}/templates/post_draft`)
    await user.click(await screen.findByRole('button', { name: 'Raw JSON' }))
    const json = screen.getByLabelText('Schema JSON')
    expect(JSON.parse((json as HTMLTextAreaElement).value)).toMatchObject({ type: 'object', required: ['title'] })
    await user.clear(json)
    await user.type(json, '{{"type": "strng"}')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText(`'"strng"' is not a JSON Schema type.`, { selector: 'p' })).toBeInTheDocument()
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/artifacts/post_draft`)).toHaveLength(1)
  })

  it('FR454_field_builder: adding a required field saves it in the schema; raw JSON that the list can show toggles back', async () => {
    const { project } = userPackMemberOf('contributor', { artifacts: [postDraft()] })
    const { user } = await openEngine(`/engine/${project.id}/templates/post_draft`)
    await user.click(await screen.findByRole('button', { name: 'Add a field' }))
    await user.type(screen.getByLabelText('Name of field 2'), 'score')
    await user.selectOptions(screen.getByLabelText('Type of score'), 'number')
    await user.click(screen.getByRole('checkbox', { name: 'Required: score' }))
    await user.click(screen.getByRole('button', { name: 'Raw JSON' }))
    await user.click(screen.getByRole('button', { name: 'Field list' }))
    expect(screen.getByLabelText('Name of field 2')).toHaveValue('score')
    await user.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => {
      expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/artifacts/post_draft`)).toHaveLength(1)
    })
    expect(requestsTo('PUT', `/api/engine-projects/${project.id}/pack/artifacts/post_draft`)[0]?.body).toMatchObject({
      format: 'json',
      schema: { type: 'object', required: ['title', 'score'], properties: { title: { type: 'string' }, score: { type: 'number' } } },
    })
  })

  it('FR454_conflict: a stale save offers Reload', async () => {
    const { project, pack } = userPackMemberOf('contributor', { artifacts: [postDraft()] })
    const { user } = await openEngine(`/engine/${project.id}/templates/post_draft`)
    await screen.findByLabelText('Title')
    pack.artifacts = [{ ...postDraft(), title: 'Renamed', version: nextVersion() }]
    await user.click(screen.getByRole('button', { name: 'Save' }))
    expect(await screen.findByText('Someone else changed this artefact template')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reload' }))
    await waitFor(() => {
      expect(screen.getByLabelText('Title')).toHaveValue('Renamed')
    })
  })

  it('FR454_markdown_skeleton: a markdown template edits its skeleton and has no schema', async () => {
    const { project } = userPackMemberOf('owner', { artifacts: [fixtures.template('brief', { title: 'Brief', format: 'markdown', schema: null, skeleton: '# Brief\n' })] })
    await openEngine(`/engine/${project.id}/templates/brief`)
    expect(await screen.findByLabelText('Skeleton (optional)')).toHaveValue('# Brief\n')
    expect(screen.queryByRole('group', { name: /Schema/ })).not.toBeInTheDocument()
  })

  it('FR454_a11y: the editor has no axe violations', async () => {
    const { project } = userPackMemberOf('contributor', { artifacts: [postDraft()] })
    const { container } = await openEngine(`/engine/${project.id}/templates/post_draft`)
    await screen.findByLabelText('Name of field 1')
    expect(await axeViolations(container)).toEqual([])
  })
})

describe('FR-454: the field-list model', () => {
  it('FR454_fields_round_trip: a flat object schema is fields and back, keeping its root keywords', () => {
    const schema = { $schema: DRAFT_2020_12, type: 'object', required: ['title'], properties: { title: { type: 'string', description: 'Headline' }, n: { type: 'integer' } }, additionalProperties: false }
    const read = fieldsFromSchema(schema)
    expect(read?.fields).toEqual([
      { name: 'title', type: 'string', required: true, description: 'Headline' },
      { name: 'n', type: 'integer', required: false, description: '' },
    ])
    expect(schemaFromFields(read?.fields ?? [], read?.extras)).toEqual(schema)
  })

  it('FR454_fields_refuse_richer: enums, formats and nesting stay as JSON', () => {
    expect(fieldsFromSchema({ type: 'object', properties: { a: { type: 'string', format: 'date' } } })).toBeNull()
    expect(fieldsFromSchema({ type: 'object', properties: { a: { enum: ['x'] } } })).toBeNull()
    expect(fieldsFromSchema({ type: 'array' })).toBeNull()
    expect(fieldsFromSchema({ type: 'object', required: ['missing'], properties: {} })).toBeNull()
  })

  it('FR454_field_names: blank, malformed and repeated names are problems', () => {
    const f = (name: string) => ({ name, type: 'string' as const, required: false, description: '' })
    expect([...fieldProblems([f(''), f('1x'), f('ok'), f('ok')])]).toEqual([
      [0, 'Enter a field name.'],
      [1, 'Use letters, digits and underscores, starting with a letter or underscore.'],
      [3, 'ok is listed twice.'],
    ])
  })
})
