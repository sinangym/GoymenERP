/**
 * AI-D82 — "Dijital Ekip" section of the AI panel: the first-wave agents with their responsible permission, triggers,
 * what they prepare, their allowed tools and their open/closed state (AI-D81). Read-only; the screen offers no way to
 * turn an agent on (production flags are a human gate) and shows no queue, recent work or acceptance rate until the
 * server records them. Only the agents the user holds are listed: Sinan's S14 choice (AI-D87) reads "herkes yalnız kendi
 * işini yaptıran ajanı görür". The server returns the whole catalogue with heldByCurrentUser; the screen filters it.
 */
import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StatusIndicator, type StatusTone } from '../ui/StatusIndicator'
import { fetchAiAgents } from './aiApi'
import { AI_AGENT_STATUS, type AiAgentStatus, type AiAgentView } from './aiAgentsContract'
import {
  DIGITAL_TEAM_AUTONOMY_LABEL,
  DIGITAL_TEAM_STATUS_LABEL,
  DIGITAL_TEAM_TEXT as T,
  DIGITAL_TEAM_TRIGGER_LABEL,
} from './digitalTeamText'
import styles from './DigitalTeamPanel.module.css'

const STATUS_TONE: Readonly<Record<AiAgentStatus, StatusTone>> = {
  [AI_AGENT_STATUS.open]: 'success',
  [AI_AGENT_STATUS.aiOff]: 'neutral',
  [AI_AGENT_STATUS.agentOff]: 'neutral',
  [AI_AGENT_STATUS.securityTestsMissing]: 'warning',
}

export function DigitalTeamPanel({ companyId }: { readonly companyId: string }) {
  const boundary = useAuthBoundary()
  const read = useQuery({
    queryKey: [companyId, 'ai-agents'],
    staleTime: 0,
    gcTime: 0,
    refetchOnMount: 'always',
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchAiAgents(companyId, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })

  const outcome = read.isFetchedAfterMount ? read.data : undefined
  if (outcome === undefined) return <StateBlock state={{ kind: 'initial-loading' }} subject={T.stateSubject} />
  if (outcome.type !== 'ok-single') {
    return <StateBlock state={classifyOutcome(outcome)} subject={T.stateSubject} onRetry={() => void read.refetch()} />
  }
  const { aiOn } = outcome.data
  const agents = outcome.data.agents.filter((agent) => agent.heldByCurrentUser)
  return (
    <section className={styles.team} aria-labelledby="digital-team-heading">
      <h3 id="digital-team-heading" className={styles.heading}>{T.heading}</h3>
      <p className={styles.note}>{T.intro}</p>
      {aiOn ? null : <p className={styles.note} role="status">{T.aiOff}</p>}
      {agents.length === 0 ? <p className={styles.note}>{T.empty}</p> : (
        <ul className={styles.cards} aria-labelledby="digital-team-heading">
          {agents.map((agent) => <AgentCard key={agent.agentId} agent={agent} />)}
        </ul>
      )}
      <p className={styles.note}>{T.notRecordedYet}</p>
    </section>
  )
}

function AgentCard({ agent }: { readonly agent: AiAgentView }) {
  const headingId = `digital-team-${agent.agentId}`
  return (
    <li className={styles.card} aria-labelledby={headingId} data-agent-status={agent.status}>
      <div className={styles.cardHead}>
        <h4 id={headingId} className={styles.name}>{agent.displayName}</h4>
        <StatusIndicator tone={STATUS_TONE[agent.status]}>{DIGITAL_TEAM_STATUS_LABEL[agent.status]}</StatusIndicator>
      </div>
      <dl className={styles.facts}>
        <dt>{T.responsible}</dt><dd><code>{agent.responsiblePermission}</code></dd>
        <dt>{T.triggers}</dt><dd>{agent.triggers.map((trigger) => DIGITAL_TEAM_TRIGGER_LABEL[trigger]).join(', ')}</dd>
        <dt>{T.autonomy}</dt><dd>{agent.autonomy.map((level) => DIGITAL_TEAM_AUTONOMY_LABEL[level]).join(', ')}</dd>
        <dt>{T.tools}</dt>
        <dd>{agent.allowedToolIds.length === 0 ? T.noTools : agent.allowedToolIds.map((tool, index) => (
          <span key={tool}>{index > 0 ? ', ' : null}<code>{tool}</code></span>
        ))}</dd>
        <dt>{T.cardVersion}</dt><dd>{agent.cardVersion}</dd>
      </dl>
    </li>
  )
}
