import { describe, expect, it } from 'vitest'
import { decodeWorkCommandResult, workCommandArguments, WORK_COMMAND_TOOLS } from './workCommandApi'
const company = '11111111-1111-4111-8111-111111111111', task = '22222222-2222-4222-8222-222222222222'
const previewId = '33333333-3333-4333-8333-333333333333'
const response = () => ({ companyId: company, status: 'Previewed', reasonCode: null, approvalId: null, resultVersion: null, isReplay: false,
  preview: { previewId, previewHash: 'a'.repeat(64), toolId: WORK_COMMAND_TOOLS.complete, toolVersion: '1', targetKind: 'work.personal-task',
    targetId: task, targetVersion: '9007199254740993', canonicalCommandJson: JSON.stringify({ taskId: task, expectedVersion: '9007199254740993' }),
    differenceJson: '{}', expiresAtUtc: '2026-12-01T08:00:00Z', requiresSecondApproval: false, requiresStepUp: false } })
describe('strict human Work command transport', () => {
  it('retains an actual task version beyond JavaScript integer precision', () => {
    expect(decodeWorkCommandResult(response(), company)?.preview?.targetVersion).toBe('9007199254740993')
    expect(workCommandArguments(WORK_COMMAND_TOOLS.complete, response().preview.canonicalCommandJson)?.expectedVersion).toBe('9007199254740993')
  })
  it.each([
    { companyId: task }, { approved: true }, { status: 'Succeeded' }, { status: 'Executed', resultVersion: null },
    { status: 'Approved', approvalId: null }, { preview: null },
  ])('refuses foreign, widened or unproven command states', patch => expect(decodeWorkCommandResult({ ...response(), ...patch }, company)).toBeNull())
  it.each([
    { toolId: 'email.send.v1' }, { toolVersion: '2' }, { targetId: previewId }, { targetVersion: '2' }, { targetKind: 'commercial-approval' },
    { canonicalCommandJson: JSON.stringify({ taskId: task, expectedVersion: 9007199254740992 }) },
    { canonicalCommandJson: JSON.stringify({ taskId: task, expectedVersion: '01' }) },
    { canonicalCommandJson: JSON.stringify({ taskId: task, expectedVersion: '1', companyId: company }) },
  ])('refuses a redirected, lossy or changed native target', patch => expect(decodeWorkCommandResult({ ...response(), preview: { ...response().preview, ...patch } }, company)).toBeNull())
  it('admits only actual supported parent types and explicit UTC create fields', () => {
    const create = { title: 'SENTETIK', details: null, assigneeUserId: task, dueAtUtc: '2026-12-01T08:00:00.000Z', recordType: null, recordId: null }
    expect(workCommandArguments(WORK_COMMAND_TOOLS.create, JSON.stringify(create))).not.toBeNull()
    expect(workCommandArguments(WORK_COMMAND_TOOLS.create, JSON.stringify({ ...create, dueAtUtc: '2026-12-01T08:00:00' }))).toBeNull()
    expect(workCommandArguments(WORK_COMMAND_TOOLS.note, JSON.stringify({ recordType: 'unknown', recordId: task, body: 'SENTETIK' }))).toBeNull()
  })
})
