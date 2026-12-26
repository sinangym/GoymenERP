import { describe, expect, it } from 'vitest'
import { decodeOrderLineApprovals } from './orderLineApprovalContract'
import { ORDER_LINE_APPROVAL_PROBLEM_TEXT, ORDER_LINE_APPROVAL_TEXT, orderLineBlockText, orderLineProblemText } from './orderLineApprovalText'

// SENTETIK: synthetic identities and texts only.
const LINE = '77777777-7777-4777-8777-777777777777'
const DEPARTMENT = '66666666-6666-4666-8666-666666666666'
const approval = {
  orderVersion: '3', step: 'Owner', approved: true, decidedBy: 'SENTETIK-onayci', decidedAtUtc: '2026-12-23T09:00:00+00:00', reason: null, current: true,
}
const refusal = { ...approval, approved: false, reason: 'SENTETIK gerekçe' }
const line = { lineId: LINE, kind: 'Department', departmentId: DEPARTMENT, status: 'Waiting', nextStep: 'Owner', blockedBy: null, decisions: [approval] }
const view = {
  companyId: '22222222-2222-4222-8222-222222222222', orderId: '11111111-1111-4111-8111-111111111111', orderVersion: '4', enabled: true, lines: [line],
}
const withLine = (over: object) => ({ ...view, lines: [{ ...line, ...over }] })
const withDecision = (over: object) => withLine({ decisions: [{ ...approval, ...over }] })
const without = (source: object, key: string) => Object.fromEntries(Object.entries(source).filter(([name]) => name !== key))

describe('AG-031 line approvals decoder', () => {
  it('reads the body with every optional key absent', () => {
    expect(decodeOrderLineApprovals(view)).toEqual(view)
    expect(decodeOrderLineApprovals({ ...view, enabled: false, lines: [] })).not.toBeNull()
  })

  it('reads the body with every optional key present', () => {
    const full = {
      ...view, readyToComplete: true, departments: [{ departmentId: DEPARTMENT, name: 'SENTETIK Bakım' }],
      lines: [{ ...line, serviceOrderId: '55555555-5555-4555-8555-555555555555', decisions: [{ ...refusal, droppedWholeDocument: true }] }],
    }
    expect(decodeOrderLineApprovals(full)).toEqual(full)
  })

  it.each(Object.keys(view))('refuses a body without %s', (key) => expect(decodeOrderLineApprovals(without(view, key))).toBeNull())
  it.each(Object.keys(line))('refuses a line without %s', (key) => expect(decodeOrderLineApprovals({ ...view, lines: [without(line, key)] })).toBeNull())
  it.each(Object.keys(approval))('refuses a decision without %s', (key) =>
    expect(decodeOrderLineApprovals(withLine({ decisions: [without(approval, key)] }))).toBeNull())

  it('refuses an unknown key at every level', () => {
    for (const body of [{ ...view, extra: 1 }, withLine({ extra: 1 }), withDecision({ extra: 1 }),
      { ...view, departments: [{ departmentId: DEPARTMENT, name: 'SENTETIK', responsible: 'x' }] }]) expect(decodeOrderLineApprovals(body)).toBeNull()
  })

  it.each([
    ['null body', null], ['array body', []], ['company', { ...view, companyId: 'x' }], ['number version', { ...view, orderVersion: 4 }],
    ['text flag', { ...view, enabled: 'true' }], ['null optional flag', { ...view, readyToComplete: null }], ['null departments', { ...view, departments: null }],
    ['blank department name', { ...view, departments: [{ departmentId: DEPARTMENT, name: ' ' }] }],
    ['repeated department', { ...view, departments: [{ departmentId: DEPARTMENT, name: 'A' }, { departmentId: DEPARTMENT, name: 'B' }] }],
    ['repeated line', { ...view, lines: [line, line] }], ['unknown kind', withLine({ kind: 'Service' })], ['unknown status', withLine({ status: 'Done' })],
    ['unknown step', withLine({ nextStep: 'owner' })], ['null service order', withLine({ serviceOrderId: null })],
    ['waiting without a step', withLine({ nextStep: null })], ['waiting without a kind', withLine({ kind: null })],
    ['stopped without a reason', withLine({ status: 'Blocked' })], ['null decisions', withLine({ decisions: null })],
    ['instant without an offset', withDecision({ decidedAtUtc: '2026-12-23T09:00:00' })], ['refusal without a reason', withDecision({ approved: false })],
    ['approval with a reason', withDecision({ reason: 'x' })], ['null dropped flag', withDecision({ droppedWholeDocument: null })],
  ])('refuses %s', (_name, body) => expect(decodeOrderLineApprovals(body)).toBeNull())
})

describe('AG-031 problem texts', () => {
  const nodeProcess = (globalThis as unknown as {
    readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
  }).process
  const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
  const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
  const backend = (file: string) => fs.readFileSync(path.resolve(nodeProcess.cwd(), '../../backend', file), 'utf8')
  const constants = (source: string) => new Map([...source.matchAll(/public const string (\w+) = ([^;]+);/g)].map((match) => [match[1], match[2]] as const))
  const module = 'Modules/Purchasing/GoymenERP.Modules.Purchasing'
  const contracts = backend(`${module}.Application/Contracts/PurchasingContractsV1.cs`)
  const problems = constants(contracts.slice(contracts.indexOf('class PurchasingProblemCodesV1')))
  const rules = constants(backend(`${module}.Domain/Identity.cs`))
  const valueOf = (name: string) => {
    const text = problems.get(name) ?? ''
    return (text.startsWith('PurchasingRuleCodes.') ? rules.get(text.slice('PurchasingRuleCodes.'.length)) ?? '' : text).replaceAll('"', '')
  }
  const declared = [...new Set([...backend('GoymenERP.Api/Endpoints/PurchasingEndpoints.OrderLineApprovals.cs')
    .matchAll(/PurchasingProblemCodesV1\.(\w+)/g)].map((match) => valueOf(match[1])))]

  it('has a text for every code the endpoints declare', () => {
    expect(declared.length).toBeGreaterThan(20)
    expect(declared.filter((code) => !Object.hasOwn(ORDER_LINE_APPROVAL_PROBLEM_TEXT, code))).toEqual([])
  })

  it('never puts a code into a text, and answers an unknown code generically', () => {
    for (const [code, text] of Object.entries(ORDER_LINE_APPROVAL_PROBLEM_TEXT)) {
      expect(text, code).not.toMatch(/_/)
      expect(orderLineProblemText(409, code)).toBe(text)
    }
    expect(orderLineProblemText(409, 'purchasing_new_code')).toBe(ORDER_LINE_APPROVAL_TEXT.unknownProblem)
    expect(orderLineProblemText(409, 'toString')).toBe(ORDER_LINE_APPROVAL_TEXT.unknownProblem)
    expect(orderLineBlockText('purchasing_new_code')).toBe(ORDER_LINE_APPROVAL_TEXT.unknownBlock)
  })
})
