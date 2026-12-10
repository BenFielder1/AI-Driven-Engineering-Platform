import { Badge } from '../../../components/ui/badge'
import { engineRoutes, useEngineProject } from '../../engine-projects/project/engine-project-access'
import { Loading } from '../builder-common'
import { ComponentList } from '../component-list'
import { ComponentEditorPage, type EditorProps } from '../editor-kit'
import { packFileTypes } from '../import-dialog'
import { SecretsPanel } from '../tools/secrets-panel'
import { RuleEditor, ruleTypeLabels } from './rule-editor'
import { useRuleCatalogue } from './rules-api'

const upload = {
  label: 'Upload a rule',
  accept: packFileTypes.rule,
  description: 'A rules/<key>.rule.yaml file: its type, title, inputs, checks and examples. A rule with the same key is replaced after you confirm.',
}

const plural = (n: number, word: string) => `${String(n)} ${word}${n === 1 ? '' : 's'}`

/**
 * The editor once the catalogue has loaded (FR-520: completion and help come from it, and a stored definition is laid
 * out in its parameter order). If the catalogue fails, the editor still opens, without completion.
 */
function RuleEditorWithCatalogue(props: EditorProps<'rules'>) {
  const catalogue = useRuleCatalogue()
  if (catalogue.isPending) {
    return <Loading label="Loading the rule catalogue…" />
  }
  return <RuleEditor {...props} catalogue={catalogue.data} onRetryCatalogue={catalogue.isError ? () => void catalogue.refetch() : undefined} />
}

/**
 * /engine/:id/rules (FR-513): the pack's rules with their type, problems and users; New (`?new=1`) and Upload. Then the
 * pack's secrets (data sources read them too), where an Owner says who provides each (FR-522).
 */
export function RulesPage() {
  const { project, access } = useEngineProject()
  return (
    <ComponentList
      kind="rules"
      title="Rules"
      noun="rule"
      listTo={engineRoutes.rules}
      itemTo={engineRoutes.rule}
      emptyDescription="A rule checks an agent's output or a run's artefacts with formulas, and sends what it finds back to the agent. Create one, or upload a rule file."
      upload={upload}
      meta={(rule) => (
        <>
          {ruleTypeLabels[rule.type]}
          {' · '}
          {rule.diagnostics.length > 0 ? <Badge tone="danger">{plural(rule.diagnostics.length, 'problem')}</Badge> : 'no problems'}
          {' · '}
          {rule.usedBy.length > 0 ? `used by ${rule.usedBy.join(', ')}` : 'not used yet'}
        </>
      )}
      renderCreate={() => <RuleEditorWithCatalogue item={undefined} editable onReload={() => Promise.resolve()} reloading={false} />}
    >
      <SecretsPanel projectId={project.id} access={access} />
    </ComponentList>
  )
}

/** /engine/:id/rules/:key (FR-513, FR-514, FR-520): one rule's editor, its problems and the tester. */
export function RulePage({ componentKey }: { componentKey: string }) {
  return <ComponentEditorPage kind="rules" componentKey={componentKey} noun="rule" listTo={engineRoutes.rules} render={(props) => <RuleEditorWithCatalogue {...props} />} />
}
