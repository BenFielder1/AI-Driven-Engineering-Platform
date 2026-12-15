import { StatusWord } from '../../components/shared/status-badge'
import { agentRunStatus } from '../../lib/status'
import type { AgentRunStatus } from './runs-api'

/** FR-23: run status as text (colour is decorative). FR-565: the §4.127 agent-run word (a running run pulses). */
export function RunStatusBadge({ status }: { status: AgentRunStatus }) {
  return <StatusWord status={agentRunStatus(status)} />
}
