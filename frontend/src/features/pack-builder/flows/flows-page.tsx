import { engineRoutes } from '../../engine-projects/project/engine-project-access'
import { ComponentList } from '../component-list'
import { ComponentEditorPage } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { FlowEditor } from './flow-editor'
import { flowKindLabels } from './flow-model'

const upload = {
  label: 'Upload a flow',
  accept: packFileTypes.flow,
  description: 'A flows/<key>.flow.yaml file with its title, kind and settings. A flow with the same key is replaced after you confirm.',
}

/** /engine/:id/flows (FR-458): the pack's communication flows, New (`?new=1`) and Upload. */
export function FlowsPage() {
  return (
    <ComponentList
      kind="flows"
      title="Flows"
      noun="flow"
      listTo={engineRoutes.flows}
      itemTo={engineRoutes.flow}
      emptyDescription="A flow arranges agents: a conversation, a debate, an ensemble, a map over a list, or variants to pick from. Create one, or upload a flow file."
      upload={upload}
      meta={(flow) => flowKindLabels[flow.kind]}
      renderCreate={() => <FlowEditor item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    />
  )
}

/** /engine/:id/flows/:key (FR-458): one flow's editor. */
export function FlowPage({ componentKey }: { componentKey: string }) {
  return (
    <ComponentEditorPage kind="flows" componentKey={componentKey} noun="flow" listTo={engineRoutes.flows} render={(props) => <FlowEditor {...props} />} />
  )
}
