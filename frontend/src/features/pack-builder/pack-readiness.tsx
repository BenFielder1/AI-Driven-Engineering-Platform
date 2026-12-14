import { Badge, type BadgeTone } from '../../components/ui/badge'
import { Link } from '../../lib/navigation'
import { engineRoutes } from '../engine-projects/project/engine-project-access'
import type { UserPack } from './pack-api'

type Readiness = UserPack['readiness']

interface Item {
  id: string
  tone: BadgeTone
  state: string
  text: string
  to: string
  key?: string
}

const plural = (n: number, word: string) => `${String(n)} ${word}${n === 1 ? '' : 's'}`

/** An unused component's noun and builder page (FR-467: `kind` is agent, artifact, tool, rule or flow). */
const componentLink: Record<string, { noun: string; to: string }> = {
  agent: { noun: 'Agent', to: engineRoutes.agent },
  artifact: { noun: 'Artefact template', to: engineRoutes.template },
  tool: { noun: 'Tool', to: engineRoutes.tool },
  rule: { noun: 'Rule', to: engineRoutes.rule },
  flow: { noun: 'Flow', to: engineRoutes.flow },
}

/** The checklist's rows, in the order to work through them. */
export function readinessItems(r: Readiness): Item[] {
  const items: Item[] = []
  if (r.pipelines.length === 0) {
    items.push({ id: 'no-pipelines', tone: 'warning', state: 'To do', text: 'Add a pipeline: a pack needs at least one to run.', to: engineRoutes.pipelines })
  }
  for (const p of r.pipelines) {
    const problems = [p.errors > 0 ? plural(p.errors, 'error') : null, p.warnings > 0 ? plural(p.warnings, 'warning') : null].filter(Boolean).join(', ')
    items.push({
      id: `pipeline-${p.key}`,
      tone: p.errors > 0 ? 'danger' : p.warnings > 0 ? 'warning' : 'success',
      state: p.errors > 0 ? 'Fix' : p.warnings > 0 ? 'Check' : 'Ready',
      text: problems ? `Pipeline ${p.title}: ${problems}` : `Pipeline ${p.title}: no problems`,
      to: engineRoutes.pipeline,
      key: p.key,
    })
  }
  // FR-514: a rule with problems (a failing example is one) keeps the pack from running and publishing.
  for (const rule of r.rules.filter((x) => x.errors > 0)) {
    items.push({ id: `rule-${rule.key}`, tone: 'danger', state: 'Fix', text: `Rule ${rule.title}: ${plural(rule.errors, 'problem')}`, to: engineRoutes.rule, key: rule.key })
  }
  for (const c of r.unusedComponents) {
    const link = componentLink[c.kind] ?? { noun: c.kind, to: engineRoutes.overview }
    items.push({ id: `unused-${c.kind}-${c.key}`, tone: 'warning', state: 'Check', text: `${link.noun} ${c.key} isn't used by any pipeline`, to: link.to, key: c.key })
  }
  for (const name of r.missingSecrets) {
    items.push({ id: `secret-${name}`, tone: 'danger', state: 'Fix', text: `Secret ${name} has no value`, to: engineRoutes.tools })
  }
  for (const s of r.unconfirmedSecretHosts) {
    items.push({ id: `hosts-${s.name}`, tone: 'warning', state: 'Check', text: `Secret ${s.name} isn't confirmed for ${s.hosts.join(', ')}`, to: engineRoutes.tools })
  }
  return items
}

/**
 * FR-467: the Overview's readiness checklist for a project's own pack: each pipeline's errors and warnings, the
 * components no pipeline uses, the secrets with no value and the hosts not confirmed, each linked to where to fix it,
 * and whether the pack can run and can be published.
 */
export function PackReadiness({ projectId, readiness }: { projectId: string; readiness: Readiness }) {
  const items = readinessItems(readiness)
  return (
    <section aria-labelledby="pack-readiness-title" className="flex flex-col gap-2">
      <h3 id="pack-readiness-title" className="label text-muted-foreground">
        Readiness
      </h3>
      <ul aria-label="Pack status" className="flex flex-wrap gap-2">
        <li>
          <Badge tone={readiness.canRun ? 'success' : 'warning'}>{readiness.canRun ? 'Can run' : "Can't run yet"}</Badge>
        </li>
        <li>
          <Badge tone={readiness.canPublish ? 'success' : 'warning'}>{readiness.canPublish ? 'Can be published' : "Can't be published yet"}</Badge>
        </li>
      </ul>
      <ul aria-label="Readiness checklist" className="flex flex-col gap-1">
        {items.map((item) => (
          <li key={item.id} className="flex items-center gap-2">
            <Badge tone={item.tone}>{item.state}</Badge>
            <Link to={item.to} params={item.key ? { id: projectId, key: item.key } : { id: projectId }} className="underline-offset-4 hover:underline">
              {item.text}
            </Link>
          </li>
        ))}
      </ul>
    </section>
  )
}
