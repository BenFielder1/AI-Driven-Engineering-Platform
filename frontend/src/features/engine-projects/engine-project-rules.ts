import { z } from 'zod'

/** The API's limits (EngineProjectRules): name 1–100 characters (as PATCH), description up to 2,000. */
export const engineProjectLimits = { nameMax: 100, descriptionMax: 2000 } as const

export const newEngineProjectSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, 'Enter a name for the engine project.')
    .max(engineProjectLimits.nameMax, `Use at most ${String(engineProjectLimits.nameMax)} characters.`),
  description: z
    .string()
    .trim()
    .max(engineProjectLimits.descriptionMax, `Use at most ${String(engineProjectLimits.descriptionMax)} characters.`),
  packId: z.string().min(1, 'Choose a pack.'),
})

export type NewEngineProjectValues = z.infer<typeof newEngineProjectSchema>
