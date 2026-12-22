/** FR-635: what a plan step says it needs. `null`: the plan doesn't say. An empty list: there is nothing to name. */
export interface PlanFields {
  sections: string[] | null
  read: string[] | null
  shared: string[] | null
}

/** The fields of an execution step, which the API may leave out. */
export const planFieldsOf = (step: { [K in keyof PlanFields]?: PlanFields[K] | undefined }): PlanFields => ({
  sections: step.sections ?? null,
  read: step.read ?? null,
  shared: step.shared ?? null,
})

/** Whether a step says anything about what it needs; with none that does, the plan runs one step at a time. */
export const hasPlanFields = (step: PlanFields) => step.sections !== null || step.read !== null || step.shared !== null

function Field({ term, values, code = false }: { term: string; values: string[] | null; code?: boolean }) {
  return (
    <div>
      <dt className="text-muted-foreground">{term}</dt>
      <dd>
        {values === null ? (
          'Not stated'
        ) : values.length === 0 ? (
          'None'
        ) : (
          <ul className="flex flex-col gap-0.5">
            {values.map((value) => (
              <li key={value} className={code ? 'break-all' : 'break-words'}>
                {code ? <code>{value}</code> : value}
              </li>
            ))}
          </ul>
        )}
      </dd>
    </div>
  )
}

/** FR-635: a step's spec sections, files to read and shared resources. */
export function PlanStepFields({ step }: { step: PlanFields }) {
  return (
    <dl className="mt-2 flex min-w-48 flex-col gap-1.5 text-xs">
      <Field term="Spec sections" values={step.sections} />
      <Field term="Files to read" values={step.read} code />
      <Field term="Shared resources" values={step.shared} />
    </dl>
  )
}
