/**
 * FR-454: the field-list schema builder's model. A `json` template's schema (JSON Schema, draft 2020-12) is shown as a
 * list of top-level fields when it is a flat object schema the list can say exactly; anything richer (nested keywords,
 * enums, formats…) is edited as raw JSON, so the builder never drops part of a schema. Pure.
 */

export const fieldTypes = ['string', 'number', 'integer', 'boolean', 'array', 'object'] as const
export type FieldType = (typeof fieldTypes)[number]

export const fieldTypeLabels: Record<FieldType, string> = {
  string: 'Text',
  number: 'Number',
  integer: 'Whole number',
  boolean: 'True or false',
  array: 'List',
  object: 'Object',
}

export interface SchemaField {
  name: string
  type: FieldType
  required: boolean
  description: string
}

/** The root keywords the field list keeps as they are. */
const ROOT_KEYS = new Set(['$schema', 'title', 'description', 'type', 'required', 'properties', 'additionalProperties'])
const PROPERTY_KEYS = new Set(['type', 'description'])

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value)

const isFieldType = (value: unknown): value is FieldType => typeof value === 'string' && (fieldTypes as readonly string[]).includes(value)

/** A new schema's starting point: draft 2020-12, an object with no fields yet. */
export const DRAFT_2020_12 = 'https://json-schema.org/draft/2020-12/schema'

/**
 * The schema as fields, with the root keywords kept aside (`extras`), or `null` when the field list can't show it
 * exactly (then it is edited as JSON).
 */
export function fieldsFromSchema(schema: unknown): { fields: SchemaField[]; extras: Record<string, unknown> } | null {
  if (!isRecord(schema) || schema.type !== 'object' || Object.keys(schema).some((k) => !ROOT_KEYS.has(k))) {
    return null
  }
  if (schema.additionalProperties !== undefined && typeof schema.additionalProperties !== 'boolean') {
    return null
  }
  const properties = schema.properties ?? {}
  const required = schema.required ?? []
  if (!isRecord(properties) || !Array.isArray(required) || !required.every((r) => typeof r === 'string' && r in properties)) {
    return null
  }
  const fields: SchemaField[] = []
  for (const [name, property] of Object.entries(properties)) {
    if (!isRecord(property) || !isFieldType(property.type) || Object.keys(property).some((k) => !PROPERTY_KEYS.has(k))) {
      return null
    }
    if (property.description !== undefined && typeof property.description !== 'string') {
      return null
    }
    fields.push({ name, type: property.type, required: required.includes(name), description: property.description ?? '' })
  }
  const extras: Record<string, unknown> = {}
  for (const key of ['$schema', 'title', 'description', 'additionalProperties']) {
    if (schema[key] !== undefined) {
      extras[key] = schema[key]
    }
  }
  return { fields, extras }
}

/** The fields as a JSON Schema object (root keywords from `extras` first, as the schema had them). */
export function schemaFromFields(fields: readonly SchemaField[], extras: Record<string, unknown> = { $schema: DRAFT_2020_12 }): Record<string, unknown> {
  const properties: Record<string, unknown> = {}
  for (const field of fields) {
    properties[field.name] = field.description.trim() === '' ? { type: field.type } : { type: field.type, description: field.description.trim() }
  }
  const required = fields.filter((f) => f.required).map((f) => f.name)
  const { additionalProperties, ...head } = extras
  return {
    ...head,
    type: 'object',
    ...(required.length > 0 ? { required } : {}),
    properties,
    ...(additionalProperties !== undefined ? { additionalProperties } : {}),
  }
}

/** A field name: a JSON property name the engine's placeholders and paths can use. */
const FIELD_NAME = /^[A-Za-z_][A-Za-z0-9_]{0,63}$/

/** Each field's problem (by index): a missing, malformed or repeated name. */
export function fieldProblems(fields: readonly SchemaField[]): Map<number, string> {
  const problems = new Map<number, string>()
  const seen = new Set<string>()
  fields.forEach((field, i) => {
    if (field.name.trim() === '') {
      problems.set(i, 'Enter a field name.')
    } else if (!FIELD_NAME.test(field.name)) {
      problems.set(i, 'Use letters, digits and underscores, starting with a letter or underscore.')
    } else if (seen.has(field.name)) {
      problems.set(i, `${field.name} is listed twice.`)
    }
    seen.add(field.name)
  })
  return problems
}
