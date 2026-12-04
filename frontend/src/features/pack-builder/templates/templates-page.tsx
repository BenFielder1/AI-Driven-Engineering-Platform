import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { ComponentList } from '../component-list'
import { ComponentEditorPage } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { formatLabels, TemplateEditor } from './template-editor'

const upload = {
  label: 'Upload a template',
  accept: packFileTypes.template,
  description:
    'An artifacts/<key>.schema.json file: a json template whose key is the file name. A template with the same key is replaced after you confirm.',
}

/** /engine/:id/templates (FR-454): the pack's artefact templates, New (`?new=1`) and Upload. */
export function TemplatesPage() {
  return (
    <ComponentList
      kind="artifacts"
      title="Artefact templates"
      noun="artefact template"
      listTo={engineRoutes.templates}
      itemTo={engineRoutes.template}
      emptyDescription="An artefact template says what a stage produces: its format and, for JSON, its schema. Create one, or upload a schema file."
      upload={upload}
      meta={(t) => `${formatLabels[t.format]}${t.input ? ' · run input' : ''}${t.scope === 'project' ? ' · project scope' : ''}`}
      renderCreate={() => <TemplateEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    />
  )
}

/** /engine/:id/templates/:key (FR-454): one artefact template's editor. */
export function TemplatePage({ componentKey }: { componentKey: string }) {
  return (
    <ComponentEditorPage
      kind="artifacts"
      componentKey={componentKey}
      noun="artefact template"
      listTo={engineRoutes.templates}
      render={(props) => <TemplateEditor {...props} />}
    />
  )
}
