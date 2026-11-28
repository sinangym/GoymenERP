import { afterEach, expect, it, vi } from 'vitest'
import { closeManagedScheduledTask, decodeManagedScheduledPage } from './scheduledTaskManagementApi'

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const taskId = 'cccccccc-0000-4000-8000-000000000003'
const owner = '99999999-9999-4999-8999-999999999999'
const slot = '2026-11-28T06:00:00.1234567+00:00'
const task = { companyId: company, taskId, ownerActorId: owner, purpose: 'work.morning-summary.v1',
  effect: 2, state: 1, version: '9007199254740993', scheduleVersion: 'settings-1', createdAtUtc: slot, updatedAtUtc: slot }
const item = { task, lastRunSlotUtc: slot, stopReason: null }
const body = { taskId, ownerActorId: owner, expectedVersion: task.version }

afterEach(() => vi.unstubAllGlobals())

it('admits metadata from the actual owner row without converting the native version', () => {
  const decoded = decodeManagedScheduledPage({ items: [item], hasMore: false }, company)
  expect(decoded?.items[0].task.ownerActorId).toBe(owner)
  expect(decoded?.items[0].task.version).toBe('9007199254740993')
  expect(decoded?.items[0].lastRunSlotUtc).toBe(slot)
  const ranAt = '2026-11-28T07:15:00+00:00'
  expect(decodeManagedScheduledPage({items:[{...item,lastRunAtUtc:ranAt}],hasMore:false},company)?.items[0].lastRunAtUtc).toBe(ranAt)
  expect(decodeManagedScheduledPage({items:[{...item,lastRunAtUtc:'2026-11-28T10:15:00+03:00'}],hasMore:false},company)).toBeNull()
})

it.each([
  { ...item, summary: 'private' },
  { ...item, task: { ...task, summary: 'private' } },
  { ...item, task: { ...task, companyId: 'bbbbbbbb-0000-4000-8000-000000000002' } },
  { ...item, task: { ...task, version: 9007199254740992 } },
  { ...item, lastRunSlotUtc: '2026-11-28T09:00:00+03:00' },
  { ...item, stopReason: 'invented-reason' },
])('withholds unsupported or private manager payload %#', malformed => {
  expect(decodeManagedScheduledPage({ items: [malformed], hasMore: false }, company)).toBeNull()
})

it('keeps unknown-close retry bound to exact native owner, version and original key', async () => {
  const fetch = vi.fn().mockRejectedValueOnce(new TypeError('SENTETIK-network'))
    .mockResolvedValueOnce(new Response(JSON.stringify({ task: { ...task, state: 3, version: '9007199254740994' },
      isReplay: true, originalCorrelationId: 'SENTETIK-original' }), { status: 200, headers: {
      'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'SENTETIK-original' } }))
  vi.stubGlobal('fetch', fetch)
  expect((await closeManagedScheduledTask(company, body, 'SENTETIK-key', vi.fn())).type).toBe('unknown')
  expect((await closeManagedScheduledTask(company, body, 'SENTETIK-key', vi.fn())).type).toBe('applied')
  for (const call of fetch.mock.calls) {
    expect(call[0]).toBe(`/api/v1/ai/scheduled-task-management/${taskId}/close`)
    expect(call[1].headers['Idempotency-Key']).toBe('SENTETIK-key')
    expect(JSON.parse(call[1].body)).toEqual({ ownerActorId: owner, expectedVersion: '9007199254740993' })
  }
})

it('keeps post-effect denial unknown and refuses incomplete replay evidence', async () => {
  const denial = vi.fn()
  vi.stubGlobal('fetch', vi.fn().mockResolvedValueOnce(new Response('{}', { status: 403 }))
    .mockResolvedValueOnce(new Response('{}', { status: 409, headers: { 'Idempotency-Replayed': 'true' } })))
  expect((await closeManagedScheduledTask(company, body, 'SENTETIK-key', denial)).type).toBe('unknown')
  expect(denial).toHaveBeenCalledWith(403)
  expect((await closeManagedScheduledTask(company, body, 'SENTETIK-key', denial)).type).toBe('unknown')
})
