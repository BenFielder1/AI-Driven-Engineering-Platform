import { useRef, useState } from 'react'

import { Alert } from '../../../components/ui/alert'
import { Badge } from '../../../components/ui/badge'
import { Button } from '../../../components/ui/button'
import { ConfirmDialog } from '../../../components/ui/confirm-dialog'
import { Section } from '../../../engine/pages/run-states'
import { asSchema } from '../../../engine/schema-form/json-schema'
import { InputEditor, type InputEditorHandle } from '../../../engine/schema-form/input-editor'
import { isApiError, toolTestErrorMessage, toolTestOutcomeMessage } from '../../../lib/errors'
import type { PackTool } from '../pack-api'
import { useTestPackTool, type ToolTestResult } from './tools-api'

const statusTone = (status: number) => (status >= 200 && status < 300 ? 'success' : status < 400 ? 'info' : 'danger')

/** FR-457: what the test call came to: status and duration, the redacted body, and the request as recorded. */
function TestResult({ result }: { result: ToolTestResult }) {
  return (
    <div className="flex flex-col gap-3 text-sm">
      <dl className="flex flex-wrap gap-x-6 gap-y-1">
        <div className="flex gap-2">
          <dt className="text-muted-foreground">Status</dt>
          <dd>{result.status === null ? 'No response' : <Badge tone={statusTone(result.status)}>{result.status}</Badge>}</dd>
        </div>
        <div className="flex gap-2">
          <dt className="text-muted-foreground">Duration</dt>
          <dd>{result.durationMs} ms</dd>
        </div>
        {result.contentType && (
          <div className="flex gap-2">
            <dt className="text-muted-foreground">Content type</dt>
            <dd>
              <code className="font-mono text-xs">{result.contentType}</code>
            </dd>
          </div>
        )}
      </dl>
      {result.errorCode && <Alert tone="error">{toolTestOutcomeMessage(result.errorCode, result.message)}</Alert>}
      {result.body !== null && (
        <div className="flex flex-col gap-1">
          <p className="font-medium">Response body{result.truncated ? ' (first 4,000 characters)' : ''}</p>
          <pre aria-label="Response body" className="max-h-80 overflow-auto rounded-lg border border-border p-3 font-mono text-xs break-words whitespace-pre-wrap">
            {result.body}
          </pre>
        </div>
      )}
      <details className="rounded-lg border border-border p-3">
        <summary className="cursor-pointer font-medium">Request sent</summary>
        <p className="mt-2 font-mono text-xs break-all">
          {result.request.method} {result.request.url}
        </p>
        <ul aria-label="Request headers" className="mt-1 font-mono text-xs">
          {Object.entries(result.request.headers).map(([k, v]) => (
            <li key={k}>
              {k}: {v}
            </li>
          ))}
        </ul>
      </details>
      <p className="text-muted-foreground">Secrets and credential headers are shown as [redacted].</p>
    </div>
  )
}

/**
 * FR-457: test the saved tool with sample arguments (Contributors and up). The arguments form comes from the input
 * schema (or JSON for a richer one). A destructive tool asks for confirmation first, because the call is real. Tests
 * are limited to 10 a minute.
 */
export function ToolTestPanel({ projectId, tool, editable }: { projectId: string; tool: PackTool; editable: boolean }) {
  const test = useTestPackTool(projectId, tool.key)
  const editor = useRef<InputEditorHandle>(null)
  const [pendingArgs, setPendingArgs] = useState<unknown>(null)
  const [confirming, setConfirming] = useState(false)
  const destructive = tool.tier === 'destructive'
  const schema = asSchema(tool.inputSchema)
  // An object schema with no properties takes no arguments: the test sends {}.
  const noArguments = schema?.type === 'object' && Object.keys(schema.properties ?? {}).length === 0

  const send = (args: unknown, confirm: boolean) => {
    test.mutate({ args, confirm })
  }
  const start = async () => {
    const collected = noArguments ? { kind: 'value' as const, value: {} } : await editor.current?.collect()
    if (collected?.kind !== 'value') {
      return
    }
    if (destructive) {
      setPendingArgs(collected.value)
      setConfirming(true)
      return
    }
    send(collected.value, false)
  }

  const failure = test.error
  return (
    <Section id="tool-test-title" title="Test call">
      {editable ? (
        <div className="flex flex-col gap-4">
          <p className="text-sm text-muted-foreground">
            Runs one real call of the saved tool under the same rules as an agent’s call. Save your changes first.
          </p>
          {destructive && (
            <Alert tone="warning">
              This tool is destructive: a test may change or delete data. You’ll be asked to confirm.
            </Alert>
          )}
          {noArguments ? (
            <p className="text-sm">This tool takes no arguments.</p>
          ) : (
            <InputEditor key={tool.version} ref={editor} idPrefix={`tool-test-${tool.key}`} title="Sample arguments" schema={schema} required />
          )}
          <div>
            <Button pending={test.isPending} pendingLabel="Testing…" onClick={() => void start()}>
              Run test
            </Button>
          </div>
          <div role="status" aria-live="polite" className="flex flex-col gap-2">
            {test.isSuccess && <TestResult result={test.data} />}
            {failure && (
              <Alert tone="error" title="The test didn't run">
                {isApiError(failure, 'VALIDATION') && Object.keys(failure.fieldErrors).length > 0 ? (
                  <ul className="list-disc pl-5">
                    {Object.values(failure.fieldErrors).flat().map((m) => (
                      <li key={m}>{m}</li>
                    ))}
                  </ul>
                ) : (
                  <p>{toolTestErrorMessage(failure)}</p>
                )}
              </Alert>
            )}
          </div>
          <ConfirmDialog
            open={confirming}
            title={`Run a real ${tool.method} call?`}
            confirmLabel="Run the test"
            pendingLabel="Testing…"
            pending={test.isPending}
            destructive
            onCancel={() => {
              setConfirming(false)
            }}
            onConfirm={() => {
              setConfirming(false)
              send(pendingArgs, true)
            }}
          >
            {tool.title} is destructive. The test sends the request for real and may change or delete data.
          </ConfirmDialog>
        </div>
      ) : (
        <p className="text-sm text-muted-foreground">Contributors and Owners can test a tool.</p>
      )}
    </Section>
  )
}
