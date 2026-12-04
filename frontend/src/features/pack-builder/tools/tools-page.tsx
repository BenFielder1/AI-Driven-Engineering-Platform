import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { ComponentList } from '../component-list'
import { ComponentEditorPage } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { SecretsPanel } from './secrets-panel'
import { ToolEditor } from './tool-editor'
import { tierLabels } from './tool-model'

const upload = {
  label: 'Upload a tool',
  accept: packFileTypes.tool,
  description: 'A tools/<key>.tool.json file (it never holds secret values). A tool with the same key is replaced after you confirm.',
}

/**
 * /engine/:id/tools (FR-455): the pack's HTTP tools, New (`?new=1`) and Upload, then the pack's secrets. The secrets live
 * here because tools are what use them (and data sources, FR-516, later).
 */
export function ToolsPage() {
  const { project, access } = useEngineProject()
  return (
    <ComponentList
      kind="tools"
      title="Tools"
      noun="tool"
      listTo={engineRoutes.tools}
      itemTo={engineRoutes.tool}
      emptyDescription="A tool is an HTTP request an agent may make, such as looking up an order. Create one, or upload a tool file."
      upload={upload}
      meta={(tool) =>
        `${tool.method} · ${tierLabels[tool.tier]}${tool.usedByAgents.length > 0 ? ` · used by ${tool.usedByAgents.join(', ')}` : ''}`
      }
      renderCreate={() => <ToolEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    >
      <SecretsPanel projectId={project.id} access={access} />
    </ComponentList>
  )
}

/** /engine/:id/tools/:key (FR-455, FR-457): one tool's editor and its test call. */
export function ToolPage({ componentKey }: { componentKey: string }) {
  return (
    <ComponentEditorPage kind="tools" componentKey={componentKey} noun="tool" listTo={engineRoutes.tools} render={(props) => <ToolEditor {...props} />} />
  )
}
