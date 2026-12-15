import { useState, type SyntheticEvent } from 'react'

import { Button } from '../../components/ui/button'
import { SelectField } from '../../components/ui/select-field'
import { TextField } from '../../components/ui/text-field'
import { runStatusLabels } from '../../engine/labels'
import type { RawSearch } from '../../lib/navigation'
import type { AppRunFilters, AppRunStatus } from './app-runs-api'

/** §4.112: a subject is 1–128 of letters, digits and `._:@-` (the API answers 400 otherwise). */
export const SUBJECT_PATTERN = /^[A-Za-z0-9._:@-]{1,128}$/

/**
 * D-1.0.0-100: `active` and `running` both read "Running" (§4.127), so the filter offers one "Running" option, the value
 * `running`, which matches both (`useAppRuns` asks for each). An old `?status=active` link reads as Running too.
 */
const statuses = (Object.keys(runStatusLabels) as AppRunStatus[]).filter((s) => s !== 'active')
const isAnyStatus = (value: string | undefined): value is AppRunStatus =>
  value !== undefined && Object.keys(runStatusLabels).includes(value)

/** A calendar day as `<input type="date">` gives it. */
const DAY = /^\d{4}-\d{2}-\d{2}$/
const isDay = (value: string | undefined): value is string => value !== undefined && DAY.test(value)

const isStatus = (value: string | undefined): value is AppRunStatus => value !== undefined && (statuses as string[]).includes(value)

/** The runs page's filters from its URL (`?workflow=&subject=&status=`); unknown values are ignored. */
export function filtersFromSearch(search: RawSearch): AppRunFilters {
  const subject = search.subject?.trim()
  return {
    ...(search.workflow ? { workflow: search.workflow } : {}),
    ...(subject && SUBJECT_PATTERN.test(subject) ? { subject } : {}),
    ...(isAnyStatus(search.status) ? { status: search.status === 'active' ? 'running' : search.status } : {}),
    ...(search.version?.trim() ? { version: search.version.trim() } : {}),
    ...(isDay(search.from) ? { from: search.from } : {}),
    ...(isDay(search.to) ? { to: search.to } : {}),
  }
}

export const hasFilters = (f: AppRunFilters) => Object.keys(f).length > 0

/**
 * FR-500: filter the app's runs by workflow, version, subject, status and start date (whole UTC days). Applying sets the URL, so a filtered list can be linked
 * (a workspace's "View runs" does). Remount it (`key`) when the URL changes.
 */
export function AppRunsFilters({
  filters,
  workflows,
  onApply,
}: {
  filters: AppRunFilters
  workflows: readonly string[]
  onApply: (filters: AppRunFilters) => void
}) {
  const [workflow, setWorkflow] = useState(filters.workflow ?? '')
  const [subject, setSubject] = useState(filters.subject ?? '')
  const [status, setStatus] = useState<string>(filters.status ?? '')
  const [version, setVersion] = useState(filters.version ?? '')
  const [from, setFrom] = useState(filters.from ?? '')
  const [to, setTo] = useState(filters.to ?? '')
  const [subjectError, setSubjectError] = useState<string | undefined>(undefined)
  const [dateError, setDateError] = useState<string | undefined>(undefined)
  // The URL's workflow stays an option even before the workspaces load (or after its last one is deleted).
  const options = workflow && !workflows.includes(workflow) ? [workflow, ...workflows] : workflows

  function submit(event: SyntheticEvent<HTMLFormElement>) {
    event.preventDefault()
    const trimmed = subject.trim()
    const badSubject = trimmed !== '' && !SUBJECT_PATTERN.test(trimmed)
    const badDates = isDay(from) && isDay(to) && from > to
    setSubjectError(badSubject ? 'A subject is 1 to 128 letters, digits or . _ : @ - characters.' : undefined)
    setDateError(badDates ? 'The end date must be on or after the start date.' : undefined)
    if (badSubject || badDates) {
      return
    }
    onApply({
      ...(workflow ? { workflow } : {}),
      ...(version.trim() ? { version: version.trim() } : {}),
      ...(trimmed ? { subject: trimmed } : {}),
      ...(isStatus(status) ? { status } : {}),
      ...(isDay(from) ? { from } : {}),
      ...(isDay(to) ? { to } : {}),
    })
  }

  return (
    <form role="search" aria-label="Filter runs" noValidate onSubmit={submit} className="flex flex-wrap items-end gap-3">
      <SelectField label="Workflow" className="min-w-40" value={workflow} onChange={(e) => { setWorkflow(e.target.value) }}>
        <option value="">All workflows</option>
        {options.map((w) => (
          <option key={w} value={w}>
            {w}
          </option>
        ))}
      </SelectField>
      <TextField
        label="Version"
        className="w-32"
        value={version}
        placeholder="Any"
        autoComplete="off"
        spellCheck={false}
        onChange={(e) => { setVersion(e.target.value) }}
      />
      <TextField
        label="Subject"
        className="min-w-48"
        value={subject}
        error={subjectError}
        autoComplete="off"
        spellCheck={false}
        onChange={(e) => { setSubject(e.target.value) }}
      />
      <SelectField label="Status" className="min-w-40" value={status} onChange={(e) => { setStatus(e.target.value) }}>
        <option value="">Any status</option>
        {statuses.map((s) => (
          <option key={s} value={s}>
            {runStatusLabels[s]}
          </option>
        ))}
      </SelectField>
      <TextField label="Started from" type="date" value={from} onChange={(e) => { setFrom(e.target.value) }} />
      <TextField label="Started to" type="date" value={to} error={dateError} onChange={(e) => { setTo(e.target.value) }} />
      <div className="flex gap-2">
        <Button type="submit" variant="secondary">
          Apply filters
        </Button>
        {hasFilters(filters) && (
          <Button type="button" variant="ghost" onClick={() => { onApply({}) }}>
            Clear filters
          </Button>
        )}
      </div>
    </form>
  )
}
