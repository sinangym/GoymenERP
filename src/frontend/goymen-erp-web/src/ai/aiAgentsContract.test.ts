import { describe, expect, it } from 'vitest'
import { decodeAiAgents } from './aiAgentsContract'

const agent = (over: Record<string, unknown> = {}) => ({
  agentId: 'sales-order-assistant',
  displayName: 'Satış Sipariş Asistanı',
  cardVersion: '1',
  responsiblePermission: 'sales.drafts.create',
  triggers: ['UserMessage', 'InboundChannel'],
  allowedToolIds: ['sales.order-draft.v1'],
  autonomy: ['Draft', 'Suggestion'],
  status: 'agent_off',
  useNormalForm: true,
  heldByCurrentUser: true,
  ...over,
})
const body = (agents: unknown[], aiOn = true) => ({ contractVersion: 'ai-agents.v1', aiOn, agents })

describe('ai-agents.v1 decoder (AI-D81/AI-D82)', () => {
  it('reads the agents with their state', () => {
    const decoded = decodeAiAgents(body([agent(), agent({ agentId: 'purchasing-assistant', status: 'open', useNormalForm: false })]))
    expect(decoded?.aiOn).toBe(true)
    expect(decoded?.agents.map((item) => [item.agentId, item.status, item.useNormalForm])).toEqual([
      ['sales-order-assistant', 'agent_off', true], ['purchasing-assistant', 'open', false],
    ])
  })

  it('accepts AI off with every agent ai_off and on the normal form', () => {
    expect(decodeAiAgents(body([agent({ status: 'ai_off' })], false))?.agents).toHaveLength(1)
  })

  it.each([
    ['an unknown key', body([{ ...agent(), queue: 3 }])],
    ['a missing key', body([(({ heldByCurrentUser: _held, ...rest }) => rest)(agent())])],
    ['an unknown status', body([agent({ status: 'paused' })])],
    ['an unknown autonomy level', body([agent({ autonomy: ['Draft', 'Approve'] })])],
    ['an empty autonomy list', body([agent({ autonomy: [] })])],
    ['an unknown trigger', body([agent({ triggers: ['Cron'] })])],
    ['a duplicate trigger', body([agent({ triggers: ['WorkEvent', 'WorkEvent'] })])],
    ['a duplicate agent', body([agent(), agent()])],
    ['another contract version', { ...body([agent()]), contractVersion: 'ai-agents.v2' }],
    ['AI off but an agent not ai_off', body([agent()], false)],
    ['AI on but an agent ai_off', body([agent({ status: 'ai_off' })])],
    ['an open agent the user holds on the normal form', body([agent({ status: 'open', useNormalForm: true })])],
    ['an open agent the user does not hold off the normal form', body([agent({ status: 'open', heldByCurrentUser: false, useNormalForm: false })])],
    ['a closed agent off the normal form', body([agent({ status: 'security_tests_missing', useNormalForm: false })])],
    ['a blank name', body([agent({ displayName: ' ' })])],
    ['a non-array agents', { ...body([]), agents: {} }],
  ])('treats %s as malformed (fail-closed → normal form)', (_name, value) => {
    expect(decodeAiAgents(value)).toBeNull()
  })
})
