/**
 * AI-D81 / AI-D82 — `GET /api/v1/ai/agents` (contract `ai-agents.v1`): the first-wave agents ("Dijital Ekip") with their
 * open/closed state for the current user. The server is the only source: the screen invents no queue, success rate or
 * agent. Decoding is strict and fail-closed: an unknown key, status, autonomy level or trigger, an empty autonomy list or
 * a duplicate agent makes the whole answer malformed, and every AI step then falls back to the normal form (AI-D81 (3)).
 */
export const AI_AGENTS_PATH = '/ai/agents'
export const AI_AGENTS_CONTRACT_VERSION = 'ai-agents.v1'

export const AI_AGENT_STATUS = {
  open: 'open',
  aiOff: 'ai_off',
  agentOff: 'agent_off',
  securityTestsMissing: 'security_tests_missing',
} as const
export type AiAgentStatus = (typeof AI_AGENT_STATUS)[keyof typeof AI_AGENT_STATUS]

export const AI_AGENT_AUTONOMY = ['Draft', 'Suggestion', 'Task', 'Notification'] as const
export type AiAgentAutonomy = (typeof AI_AGENT_AUTONOMY)[number]

export const AI_AGENT_TRIGGER = ['UserMessage', 'InboundChannel', 'WorkEvent', 'ScheduledReview'] as const
export type AiAgentTrigger = (typeof AI_AGENT_TRIGGER)[number]

export interface AiAgentView {
  readonly agentId: string
  readonly displayName: string
  readonly cardVersion: string
  readonly responsiblePermission: string
  readonly triggers: readonly AiAgentTrigger[]
  readonly allowedToolIds: readonly string[]
  readonly autonomy: readonly AiAgentAutonomy[]
  readonly status: AiAgentStatus
  readonly useNormalForm: boolean
  readonly heldByCurrentUser: boolean
}

export interface AiAgents {
  readonly aiOn: boolean
  readonly agents: readonly AiAgentView[]
}

type Obj = Record<string, unknown>
const RESPONSE_KEYS = ['contractVersion', 'aiOn', 'agents'] as const
const AGENT_KEYS = ['agentId', 'displayName', 'cardVersion', 'responsiblePermission', 'triggers', 'allowedToolIds',
  'autonomy', 'status', 'useNormalForm', 'heldByCurrentUser'] as const
const STATUSES: readonly string[] = Object.values(AI_AGENT_STATUS)

function exact(value: unknown, keys: readonly string[]): Obj | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) return null
  const actual = Object.keys(value)
  if (actual.length !== keys.length || !keys.every((key) => actual.includes(key))) return null
  return value as Obj
}

const isText = (value: unknown): value is string => typeof value === 'string' && value.trim().length > 0

function textList<T extends string>(value: unknown, allowed?: readonly T[]): T[] | null {
  if (!Array.isArray(value)) return null
  const items = value as unknown[]
  if (!items.every(isText) || new Set(items).size !== items.length) return null
  if (allowed !== undefined && !items.every((item) => (allowed as readonly unknown[]).includes(item))) return null
  return items as T[]
}

function decodeAgent(value: unknown, aiOn: boolean): AiAgentView | null {
  const agent = exact(value, AGENT_KEYS)
  if (agent === null) return null
  const { agentId, displayName, cardVersion, responsiblePermission, status, useNormalForm, heldByCurrentUser } = agent
  if (!isText(agentId) || !isText(displayName) || !isText(cardVersion) || !isText(responsiblePermission)) return null
  if (typeof status !== 'string' || !STATUSES.includes(status)) return null
  if (typeof useNormalForm !== 'boolean' || typeof heldByCurrentUser !== 'boolean') return null
  const triggers = textList(agent.triggers, AI_AGENT_TRIGGER)
  const autonomy = textList(agent.autonomy, AI_AGENT_AUTONOMY)
  const allowedToolIds = textList(agent.allowedToolIds)
  if (triggers === null || autonomy === null || allowedToolIds === null || autonomy.length === 0) return null
  // The server's own rules: with "AI açık" off every agent is ai_off; an agent that is not open, or not held by this
  // user, always uses the normal form. A body that breaks them is not trusted.
  if (!aiOn && status !== AI_AGENT_STATUS.aiOff) return null
  if (aiOn && status === AI_AGENT_STATUS.aiOff) return null
  if (useNormalForm !== (status !== AI_AGENT_STATUS.open || !heldByCurrentUser)) return null
  return {
    agentId, displayName, cardVersion, responsiblePermission, triggers, allowedToolIds, autonomy,
    status: status as AiAgentStatus, useNormalForm, heldByCurrentUser,
  }
}

export function decodeAiAgents(value: unknown): AiAgents | null {
  const body = exact(value, RESPONSE_KEYS)
  if (body === null || body.contractVersion !== AI_AGENTS_CONTRACT_VERSION || typeof body.aiOn !== 'boolean') return null
  if (!Array.isArray(body.agents)) return null
  const agents: AiAgentView[] = []
  const seen = new Set<string>()
  for (const entry of body.agents as unknown[]) {
    const agent = decodeAgent(entry, body.aiOn)
    if (agent === null || seen.has(agent.agentId)) return null
    seen.add(agent.agentId)
    agents.push(agent)
  }
  return { aiOn: body.aiOn, agents }
}
