import { useRef, useState } from 'react'
import { toast } from 'sonner'

import { Button } from '../../components/ui/button'
import { useRunArtifacts } from '../api/hooks'
import { useScopedPipelines } from '../api/pipeline-scope'
import type { ArtifactDefinition, PipelineDefinition, PipelineRun, RunArtifact } from '../api/types'
import { canStartRuns, type PipelineAccess } from './access'
import { StartRunDialog } from './start-run-dialog'
import { SubmitInputDialog } from './submit-input-dialog'

/**
 * FR-362: the Start run button, for Contributors and up when the registry has an engine-controlled pipeline (`host`
 * pipelines, the SDLC, start from their own pages). A Viewer sees no button. A started run is landed on.
 */
export function StartRunAction(props: { projectId: string; access: PipelineAccess; onStarted: (runId: string) => void }) {
  return canStartRuns(props.access) ? <StartRunButton projectId={props.projectId} onStarted={props.onStarted} /> : null
}

function StartRunButton({ projectId, onStarted }: { projectId: string; onStarted: (runId: string) => void }) {
  const pipelines = useScopedPipelines()
  const [open, setOpen] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  const engine = (pipelines.data ?? []).filter((p) => p.runControl === 'engine')
  if (engine.length === 0) {
    return null
  }
  return (
    <>
      <Button
        ref={opener}
        onClick={() => {
          setOpen(true)
        }}
      >
        Start run
      </Button>
      {open && (
        <StartRunDialog
          projectId={projectId}
          pipelines={engine}
          fallbackFocusRef={opener}
          onClose={() => {
            setOpen(false)
          }}
          onStarted={(run) => {
            setOpen(false)
            toast.success(`${run.pipelineTitle} started.`)
            onStarted(run.id)
          }}
        />
      )}
    </>
  )
}

/**
 * FR-362, FR-389: what the Submit input control says. When exactly one declared input has no version yet, it is what
 * the run waits for, so the control takes that artifact's definition title (e.g. a pack titles its input "Mark sent");
 * otherwise it says "Submit input".
 */
export function submitLabel(inputs: readonly ArtifactDefinition[], artifacts: readonly RunArtifact[] | undefined): string {
  const missing = inputs.filter((a) => !artifacts?.some((r) => r.key === a.key && r.versions.length > 0))
  return missing.length === 1 && missing[0] ? missing[0].title : 'Submit input'
}

/**
 * FR-362: whether this viewer may submit the input the run waits for (Contributor and up, engine-controlled, with an
 * input artifact). A host-controlled pipeline (the SDLC) takes input from its own pages: the API answers 409
 * RUN_CONTROLLED_BY_HOST. FR-565 reads it as "can act" on a run waiting on input.
 */
export function canSubmitInput(run: PipelineRun, definition: PipelineDefinition | undefined, access: PipelineAccess): boolean {
  const hasInputs = definition?.artifacts.some((a) => a.input === true) ?? false
  return run.status === 'waiting_on_input' && definition?.runControl === 'engine' && canStartRuns(access) && hasInputs
}

/** FR-362: Submit input on an engine-controlled run waiting on input (Contributor and up), with the same editor as Start run. */
export function SubmitInputAction({
  run,
  definition,
  access,
  projectKind = 'engine',
}: {
  run: PipelineRun
  definition: PipelineDefinition | undefined
  access: PipelineAccess
  /** FR-610: the run's project kind, for a refusal's links (an app workspace is `other`). */
  projectKind?: 'build' | 'engine' | 'other'
}) {
  const inputs = definition?.artifacts.filter((a) => a.input === true) ?? []
  if (!canSubmitInput(run, definition, access)) {
    return null
  }
  return <SubmitInputButton run={run} inputs={inputs} projectKind={projectKind} />
}

function SubmitInputButton({ run, inputs, projectKind }: { run: PipelineRun; inputs: readonly ArtifactDefinition[]; projectKind: 'build' | 'engine' | 'other' }) {
  const [open, setOpen] = useState(false)
  const opener = useRef<HTMLButtonElement>(null)
  const artifacts = useRunArtifacts(run.id)
  const label = submitLabel(inputs, artifacts.data)
  return (
    <>
      <Button
        ref={opener}
        onClick={() => {
          setOpen(true)
        }}
      >
        {label}
      </Button>
      {open && (
        <SubmitInputDialog
          run={run}
          inputs={inputs}
          artifacts={artifacts.data}
          title={label}
          projectKind={projectKind}
          fallbackFocusRef={opener}
          onClose={() => {
            setOpen(false)
          }}
          onSubmitted={(title) => {
            setOpen(false)
            toast.success(`${title} submitted. The run continues.`)
          }}
        />
      )}
    </>
  )
}
