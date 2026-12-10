/** What an editor holds when the dialog submits: a value, nothing (an optional input left for later), or errors. */
export type CollectResult = { kind: 'value'; value: unknown } | { kind: 'empty' } | { kind: 'invalid' }

export interface InputEditorHandle {
  /** Validates (showing the errors inline) and returns the value. */
  collect: () => Promise<CollectResult>
}
