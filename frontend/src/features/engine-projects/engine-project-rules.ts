import { z } from 'zod'

/** The API's limits (EngineProjectRules): name 1–100 characters (as PATCH), description up to 2,000. */
export const engineProjectLimits = { nameMax: 100, descriptionMax: 2000 } as const

/** FR-441: where a new engine project's pack comes from (the API's `source.type`). */
export const projectSources = ['blank', 'official', 'import'] as const
export type ProjectSource = (typeof projectSources)[number]

export const newEngineProjectSchema = z
  .object({
    name: z
      .string()
      .trim()
      .min(1, 'Enter a name for the engine project.')
      .max(engineProjectLimits.nameMax, `Use at most ${String(engineProjectLimits.nameMax)} characters.`),
    description: z
      .string()
      .trim()
      .max(engineProjectLimits.descriptionMax, `Use at most ${String(engineProjectLimits.descriptionMax)} characters.`),
    source: z.enum(projectSources, 'Choose how to start.'),
    packId: z.string(),
  })
  .superRefine((values, ctx) => {
    if (values.source === 'official' && values.packId === '') {
      ctx.addIssue({ code: 'custom', path: ['packId'], message: 'Choose a pack.' })
    }
  })

export type NewEngineProjectValues = z.infer<typeof newEngineProjectSchema>
