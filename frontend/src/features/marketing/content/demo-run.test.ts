import { readFileSync } from 'node:fs'
import path from 'node:path'

import Ajv2020 from 'ajv/dist/2020'
import { describe, expect, it } from 'vitest'

import { DEMO_RUN_ID, demoArtefacts, demoStages, demoSteps, GATE_STEP_INDEX, type DemoArtefactKey } from './demo-run'

/** Vitest runs from frontend/. */
const packDir = path.resolve(process.cwd(), '../backend/src/Tevrin.Packs/Packs/careers')
const read = (...parts: string[]) => readFileSync(path.join(packDir, ...parts), 'utf8')

/** Draft 2020-12, as the schemas declare. The formats the careers schemas use, checked as RFC 3339 and RFC 4122 forms. */
function validator() {
  const ajv = new Ajv2020({ allErrors: true, strictTypes: false })
  ajv.addFormat('date', /^\d{4}-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])$/)
  ajv.addFormat('date-time', /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$/)
  ajv.addFormat('uuid', /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i)
  return ajv
}

const jsonKeys = (Object.keys(demoArtefacts) as DemoArtefactKey[]).filter((key) => demoArtefacts[key].format === 'json')

describe('FR-561 sample run fixture', () => {
  it('FR561_definition: the stages and artefacts are the job-application pipeline’s, in order', () => {
    const yaml = read('pipelines', 'job-application.pipeline.yaml')
    const stages = [...yaml.matchAll(/^ {2}- id: (\S+)\n {4}title: (.+)$/gm)].map((m) => [m[1], m[2]])
    expect(demoStages.map((s) => [s.id, s.title])).toEqual(stages)
    const formats = new Map(
      [...yaml.matchAll(/^ {2}(\w+): +\{ title: ([^,]+), format: (\w+)/gm)].map((m): [string, string[]] => [m[1] ?? '', [m[2] ?? '', m[3] ?? '']]),
    )
    for (const artefact of Object.values(demoArtefacts)) {
      expect(formats.get(artefact.key), artefact.key).toEqual([artefact.title, artefact.format])
    }
    // The gate approves the application pack and sends a rejection back to tailor (what the gate card says).
    expect(yaml).toMatch(/gate: \{ type: application_approval, modes: \[strict, advisory\], approves: application_pack \}/)
    expect(yaml).toMatch(/on_reject: \{ to: tailor, max_iterations: 4 \}/)
  })

  it.each(jsonKeys.map((k) => [k]))('FR561_schema: the %s artefact validates against its careers schema', (key) => {
    const artefact = demoArtefacts[key]
    const schema = JSON.parse(read('artifacts', `${key}.schema.json`)) as object
    const validate = validator().compile(schema)

    const valid = validate(artefact.content)

    expect(validate.errors ?? [], key).toEqual([])
    expect(valid).toBe(true)
  })

  it('FR561_schema_checks_bite: a broken artefact fails its schema (the validator really checks)', () => {
    const schema = JSON.parse(read('artifacts', 'fit.schema.json')) as object
    expect(validator().compile(schema)({ ...demoArtefacts.fit.content, band: 'excellent' })).toBe(false)
  })

  it('FR561_fit_rule: the fit is what the fit-score rule computes from the job and the assessment', () => {
    const job = demoArtefacts.job.content as { requirements: { id: string; kind: string }[] }
    const assessment = demoArtefacts.fit_assessment.content as { matches: { requirementId: string; match: string }[] }
    const level = (id: string) => assessment.matches.find((m) => m.requirementId === id)?.match
    const weight = (kind: string) => (kind === 'must' ? 3 : 1)
    const value = (match: string | undefined) => (match === 'met' ? 1 : match === 'partial' ? 0.5 : 0)
    const weights = job.requirements.reduce((sum, r) => sum + weight(r.kind), 0)
    const total = job.requirements.reduce((sum, r) => sum + weight(r.kind) * value(level(r.id)), 0)
    const score = Math.round((100 * total) / weights)
    const mustMissing = job.requirements.filter((r) => r.kind === 'must' && value(level(r.id)) === 0).map((r) => r.id)

    expect(demoArtefacts.fit.content).toMatchObject({
      score,
      band: score >= 75 ? 'strong' : score >= 60 ? 'good' : score >= 40 ? 'weak' : 'poor',
      mustMissing,
      counts: {
        met: assessment.matches.filter((m) => m.match === 'met').length,
        partial: assessment.matches.filter((m) => m.match === 'partial').length,
        missing: assessment.matches.filter((m) => m.match === 'missing').length,
      },
    })
  })

  it('FR561_track_rule: the application record is what the track rule writes from the job, fit, posting and Mark sent', () => {
    const job = demoArtefacts.job.content
    const fit = demoArtefacts.fit.content
    const posting = demoArtefacts.job_posting.content
    const sent = demoArtefacts.submission.content

    expect(demoArtefacts.application_record.content).toEqual({
      status: sent.status === 'sent' ? 'applied' : 'not_sent',
      company: job.company,
      title: job.title,
      url: posting.url,
      fitScore: fit.score,
      band: fit.band,
      sentAt: sent.sentAt,
      channel: sent.channel,
      notes: sent.notes,
      runId: DEMO_RUN_ID,
    })
  })

  it('FR561_pack_markdown: the application pack opens like the render step’s output and says Tevrin sends nothing', () => {
    const pack = demoArtefacts.application_pack
    expect(pack.format).toBe('markdown')
    expect(pack.content).toMatch(/^# Application: Data Analyst, Fernhill Foods\n\n> Fit 77 \(strong\) · .+ · Review before sending: Tevrin sends nothing\./)
    expect(pack.content).toContain('# Cover letter')
  })

  it('FR561_steps: the replay advances one stage a step, stops waiting at the gate, and ends done with every artefact made', () => {
    expect(demoSteps.map((s) => s.completed)).toEqual([0, 1, 2, 3, 4, 5, 6, 7, 8])
    expect(GATE_STEP_INDEX).toBe(6)
    expect(demoSteps[GATE_STEP_INDEX]?.current).toBe('review')
    expect(demoSteps.filter((s) => s.word === 'Waiting for you')).toHaveLength(1)
    expect(demoSteps.at(-1)).toMatchObject({ word: 'Done', current: null, completed: demoStages.length })
    const made = new Set(demoSteps.flatMap((s) => s.entries.flatMap((e) => (e.artefact ? [e.artefact] : []))))
    expect([...made].sort()).toEqual(Object.keys(demoArtefacts).sort())
  })

  it('FR561_example_data: nothing claims the run is live, and no artefact links to a real site', () => {
    const text = JSON.stringify([demoArtefacts, demoSteps])
    expect(text).not.toMatch(/\blive\b/i)
    for (const url of text.match(/https?:\/\/[^\s"')]+/g) ?? []) {
      expect(new URL(url).hostname, url).toMatch(/(^|\.)example\.com$/)
    }
  })
})
