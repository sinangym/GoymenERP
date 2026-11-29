import { describe, expect, it } from 'vitest'
import { decodeExceptionHome, type ExceptionHomeSection } from './exceptionHomeContract'
const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const known: ExceptionHomeSection = { state: 'Ready', knownCount: 0, hasMore: false, timingUnknownCount: 0, items: [] }
const page = () => ({ companyId: company, state: 'Ready', generatedAtUtc: '2026-11-29T09:00:00Z',
  overdueApprovals: known, orphanedApprovals: known, overdueTasks: known })
describe('WP10 native source contract', () => {
  it('preserves unknown, forbidden and lower-bound states without a fabricated zero', () => {
    const raw = { ...page(), overdueApprovals: { ...known, state: 'Partial', timingUnknownCount: 3, hasMore: true },
      orphanedApprovals: { state: 'Forbidden', knownCount: null, hasMore: false, timingUnknownCount: null, items: [] } }
    expect(decodeExceptionHome(raw, company)).toEqual(raw)
  })
  it('requires exact company, fields, count/source agreement and disabled closure', () => {
    for (const raw of [
      { ...page(), companyId: 'bbbbbbbb-0000-4000-8000-000000000001' },
      { ...page(), inventedTotal: 0 },
      { ...page(), state: ['Ready'] },
      { ...page(), state: 'Disabled' },
      { ...page(), overdueTasks: { ...known, knownCount: 1 } },
      { ...page(), orphanedApprovals: { ...known, state: 'Forbidden' } },
      { ...page(), overdueApprovals: { ...known, timingUnknownCount: 1 } },
    ]) expect(decodeExceptionHome(raw, company)).toBeNull()
  })
  it('preserves lossless owner versions and rejects foreign navigation or duplicate source identities', () => {
    const item = { kind: 'work.task', itemId: 'cccccccc-0000-4000-8000-000000000001', title: 'SENTETIK görev', link: '/gorevlerim',
      dueAtUtc: '2026-11-28T09:00:00Z', ruleVersion: null, awaitingPermission: null, sourceVersion: '9007199254740993' }
    const raw = { ...page(), overdueTasks: { ...known, knownCount: 1, items: [item] } }
    expect(decodeExceptionHome(raw, company)?.overdueTasks.items[0]?.sourceVersion).toBe(item.sourceVersion)
    expect(decodeExceptionHome({ ...raw, overdueTasks: { ...raw.overdueTasks, items: [{ ...item, link: '//outside.invalid' }] } }, company)).toBeNull()
    expect(decodeExceptionHome({ ...raw, overdueTasks: { ...raw.overdueTasks, knownCount: 2, items: [item, item] } }, company)).toBeNull()
  })
})
