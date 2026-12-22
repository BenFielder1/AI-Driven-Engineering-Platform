import { useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'

import { ErrorSummary } from '../../../components/ui/alert'
import { Button } from '../../../components/ui/button'
import { fieldErrorSummary } from '../../../components/ui/form-errors'
import { TextField } from '../../../components/ui/text-field'
import { applyFieldErrors, errorMessage, isApiError } from '../../../lib/errors'
import { useUpdateProject, type Project } from '../projects-api'
import { DEFAULT_PARALLEL_STEPS, DEFAULT_STEP_TOOL_CALLS, executionSettingsSchema, limits, type ExecutionSettingsValues } from '../schemas'

const fieldIds = { maxStepToolCalls: 'settings-max-step-tool-calls', maxParallelSteps: 'settings-max-parallel-steps' } as const

const toolCallsOf = (p: Project) => p.maxStepToolCalls ?? DEFAULT_STEP_TOOL_CALLS
const parallelStepsOf = (p: Project) => p.maxParallelSteps ?? DEFAULT_PARALLEL_STEPS

const toValues = (p: Project): ExecutionSettingsValues => ({
  maxStepToolCalls: String(toolCallsOf(p)),
  maxParallelSteps: String(parallelStepsOf(p)),
})

/** FR-631, §4.136: what the limit costs, and that reaching it doesn't lose work. */
function ToolCallsNote() {
  return (
    <p className="text-sm text-muted-foreground">
      An agent uses tool calls to read, search and edit files. A higher limit lets it do more in one conversation, but
      long conversations use more tokens and cost more. At the limit, the step keeps its edits and carries on in a new
      conversation, up to twice per attempt.
    </p>
  )
}

/** FR-636, §7.1: what running steps at the same time costs and gives, and when it does nothing. */
function ParallelStepsNote() {
  return (
    <p className="text-sm text-muted-foreground">
      Running steps at the same time can finish a plan sooner, but it may cost more. It only works for plans that say
      what their steps read and share. Steps of other plans still run one at a time.
    </p>
  )
}

/** Settings → Execution for Contributors and Viewers (FR-631, FR-636: only Owners change it). */
export function ExecutionReadOnly({ project }: { project: Project }) {
  return (
    <section aria-labelledby="execution-settings-title" className="max-w-2xl">
      <h2 id="execution-settings-title" className="text-xl">
        Execution
      </h2>
      <p className="mb-3 mt-1 text-sm text-muted-foreground">Only project Owners can change these settings.</p>
      <dl>
        <div className="grid gap-1 py-2 sm:grid-cols-3">
          <dt className="text-sm font-medium text-muted-foreground">Tool calls per step</dt>
          <dd className="sm:col-span-2">{toolCallsOf(project)}</dd>
        </div>
        <div className="grid gap-1 py-2 sm:grid-cols-3">
          <dt className="text-sm font-medium text-muted-foreground">Steps at the same time</dt>
          <dd className="sm:col-span-2">{parallelStepsOf(project)}</dd>
        </div>
      </dl>
      <div className="flex flex-col gap-2">
        <ToolCallsNote />
        <ParallelStepsNote />
      </div>
    </section>
  )
}

/** Settings → Execution for Owners (FR-631, FR-636): a step's tool calls per conversation, and how many steps run at once. */
export function ExecutionForm({ project }: { project: Project }) {
  const update = useUpdateProject(project.id)
  const [serverErrors, setServerErrors] = useState<string[]>([])
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitted },
  } = useForm<ExecutionSettingsValues>({
    resolver: zodResolver(executionSettingsSchema),
    values: toValues(project),
    resetOptions: { keepDirtyValues: true },
  })

  const onSubmit = handleSubmit((values) => {
    setServerErrors([])
    const maxStepToolCalls = Number(values.maxStepToolCalls)
    const maxParallelSteps = Number(values.maxParallelSteps)
    const changes = {
      ...(maxStepToolCalls === toolCallsOf(project) ? {} : { maxStepToolCalls }),
      ...(maxParallelSteps === parallelStepsOf(project) ? {} : { maxParallelSteps }),
    }
    if (Object.keys(changes).length === 0) {
      toast.success('Settings saved.')
      return
    }
    update.mutate(
      changes,
      {
        onSuccess: (updated) => {
          reset(toValues(updated))
          toast.success('Settings saved.')
        },
        onError: (error) => {
          const unmatched = applyFieldErrors(error, setError, ['maxStepToolCalls', 'maxParallelSteps'])
          setServerErrors(unmatched.length > 0 ? unmatched : isApiError(error, 'VALIDATION') ? [] : [errorMessage(error)])
        },
      },
    )
  })

  return (
    <form noValidate onSubmit={(e) => void onSubmit(e)} aria-labelledby="execution-settings-title" className="max-w-2xl">
      <h2 id="execution-settings-title" className="mb-4 text-xl">
        Execution
      </h2>
      <ErrorSummary
        title="We couldn't save the settings"
        errors={[...serverErrors.map((message) => ({ message })), ...(isSubmitted ? fieldErrorSummary(errors, fieldIds) : [])]}
      />
      <div className="mt-2 flex flex-col gap-5">
        <div className="flex flex-col gap-2">
          <TextField
            id={fieldIds.maxStepToolCalls}
            label="Tool calls per step"
            hint={`${String(limits.stepToolCallsMin)}–${String(limits.stepToolCallsMax)}. The default is ${String(DEFAULT_STEP_TOOL_CALLS)}.`}
            type="number"
            inputMode="numeric"
            min={limits.stepToolCallsMin}
            max={limits.stepToolCallsMax}
            step={1}
            error={errors.maxStepToolCalls?.message}
            {...register('maxStepToolCalls')}
          />
          <ToolCallsNote />
        </div>
        <div className="flex flex-col gap-2">
          <TextField
            id={fieldIds.maxParallelSteps}
            label="Steps at the same time"
            hint={`${String(limits.parallelStepsMin)}–${String(limits.parallelStepsMax)}. The default is ${String(DEFAULT_PARALLEL_STEPS)}.`}
            type="number"
            inputMode="numeric"
            min={limits.parallelStepsMin}
            max={limits.parallelStepsMax}
            step={1}
            error={errors.maxParallelSteps?.message}
            {...register('maxParallelSteps')}
          />
          <ParallelStepsNote />
        </div>
      </div>
      <div className="mt-6">
        <Button type="submit" pending={update.isPending} pendingLabel="Saving…">
          Save changes
        </Button>
      </div>
    </form>
  )
}
