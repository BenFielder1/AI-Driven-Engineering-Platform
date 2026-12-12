import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'

import { coachRunControlDefinition, incidentDefinition, intakeDefinition, runControlDb } from '../../mocks/handlers/engine-run-control'
import { pipelinesDb } from '../../mocks/handlers/pipeline-store'
import { InputEditor } from '../schema-form/input-editor'
import { installRunControlMocks, memberOf, renderPipeline } from './pipeline-harness.test-utils'

const notes = '# Incident notes'

beforeEach(() => {
  installRunControlMocks()
  runControlDb.definitions = [coachRunControlDefinition, intakeDefinition, incidentDefinition]
})

async function openStartRunOnIncident() {
  const { project, access } = memberOf('contributor')
  const utils = await renderPipeline(project.id, access)
  await utils.user.click(await screen.findByRole('button', { name: 'Start run' }))
  const dialog = within(await screen.findByRole('dialog', { name: 'Start a run' }))
  await utils.user.selectOptions(dialog.getByRole('combobox', { name: 'Pipeline' }), 'incident-review')
  await dialog.findByRole('textbox', { name: 'Incident notes (Markdown)' })
  return { ...utils, project, dialog }
}

describe('FR-525: Markdown run inputs', () => {
  it('FR525_start_run_shows_a_markdown_editor_and_sends_the_text_as_a_string', async () => {
    const { dialog, user } = await openStartRunOnIncident()
    expect(dialog.queryByRole('textbox', { name: /\(JSON\)/ })).not.toBeInTheDocument()
    expect(dialog.queryByLabelText('Upload a JSON file')).not.toBeInTheDocument()
    expect(dialog.queryByRole('button', { name: 'Insert template' })).not.toBeInTheDocument()
    const picker = dialog.getByLabelText('Upload a Markdown file')
    expect(picker).toHaveAttribute('type', 'file')
    expect(picker.getAttribute('accept')?.split(',')).toEqual(expect.arrayContaining(['.md', '.markdown', '.txt']))

    await user.type(dialog.getByRole('textbox', { name: 'Incident notes (Markdown)' }), notes)
    await user.click(dialog.getByRole('button', { name: 'Start run' }))

    await waitFor(() => {
      expect(runControlDb.lastStart).toEqual({ pipelineId: 'incident-review', approvalMode: null, inputs: { incident_notes: notes } })
    })
    expect(within(await screen.findByTestId('run-summary')).getByRole('heading', { name: 'Incident review' })).toBeInTheDocument()
  })

  it('FR525_markdown_upload_fills_the_editor_without_json_parsing', async () => {
    const { dialog, user } = await openStartRunOnIncident()
    const text = '# Outage\n\n- DB failover at 02:10\n- {not json}'
    await user.upload(dialog.getByLabelText('Upload a Markdown file'), new File([text], 'notes.md', { type: 'text/markdown' }))
    await waitFor(() => {
      expect(dialog.getByRole('textbox', { name: 'Incident notes (Markdown)' })).toHaveValue(text)
    })
    await user.click(dialog.getByRole('button', { name: 'Start run' }))
    await waitFor(() => {
      expect(runControlDb.lastStart?.inputs).toEqual({ incident_notes: text })
    })
  })

  it('FR525_empty_markdown_at_start_waits_and_submit_input_sends_the_text', async () => {
    const { dialog, user } = await openStartRunOnIncident()
    await user.click(dialog.getByRole('button', { name: 'Start run' }))
    await waitFor(() => {
      expect(runControlDb.lastStart).toEqual({ pipelineId: 'incident-review', approvalMode: null, inputs: null })
    })

    // FR-389: the run waits on its one missing input, so the control takes that input's title.
    await user.click(await screen.findByRole('button', { name: 'Incident notes' }))
    const submit = within(await screen.findByRole('dialog', { name: 'Incident notes' }))
    const editor = submit.getByRole('textbox', { name: 'Incident notes (Markdown)' })
    await user.click(submit.getByRole('button', { name: 'Incident notes' }))
    expect(await submit.findByText('Enter the incident notes text, or upload a file.')).toBeInTheDocument()
    expect(runControlDb.lastSubmit).toBeNull()

    const text = '# Incident notes\n\nDB failover at 02:10.  \n'
    await user.click(editor)
    await user.paste(text)
    await user.click(submit.getByRole('button', { name: 'Incident notes' }))
    expect(await screen.findByText('Incident notes submitted. The run continues.')).toBeInTheDocument()
    expect(runControlDb.lastSubmit).toMatchObject({ artifactKey: 'incident_notes', content: text })
    const run = pipelinesDb.runs.find((r) => r.run.id === runControlDb.lastSubmit?.runId)
    expect(run?.artifacts.get('incident_notes')?.[0]?.content).toBe(text)
  })
})

describe('FR-525: the shared Markdown editor', () => {
  it('FR525_insert_skeleton_puts_the_template_skeleton_in_an_empty_editor', async () => {
    const user = userEvent.setup()
    const skeleton = '# Incident\n\n## Timeline\n\n## Impact\n'
    render(<InputEditor idPrefix="t" title="Incident notes" schema={null} format="markdown" skeleton={skeleton} required={false} />)
    await user.click(screen.getByRole('button', { name: 'Insert skeleton' }))
    expect(screen.getByRole('textbox', { name: 'Incident notes (Markdown)' })).toHaveValue(skeleton)
  })

  it('FR525_no_insert_skeleton_without_a_skeleton', () => {
    render(<InputEditor idPrefix="t" title="Incident notes" schema={null} format="markdown" skeleton={null} required />)
    expect(screen.getByRole('textbox', { name: 'Incident notes (Markdown)' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Insert skeleton' })).not.toBeInTheDocument()
  })

  it('FR525_a_json_input_keeps_the_json_editor', () => {
    render(<InputEditor idPrefix="t" title="Session log" schema={{ type: 'array' }} format="json" required />)
    expect(screen.getByRole('textbox', { name: 'Session log (JSON)' })).toBeInTheDocument()
    expect(screen.getByLabelText('Upload a JSON file')).toHaveAttribute('accept', 'application/json,.json')
    expect(screen.queryByLabelText('Upload a Markdown file')).not.toBeInTheDocument()
  })
})
