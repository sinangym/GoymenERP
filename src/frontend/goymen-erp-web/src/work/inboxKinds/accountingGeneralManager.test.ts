/** WRK-03 (KLN-D124, KLN-D129): the General Manager step kinds in the one inbox. Synthetic data (SENTETIK). */

import { describe, expect, it } from 'vitest'
import { ACCOUNTING_CAPABILITY } from '../../accounting/capabilities'
import { decodeWorkInbox } from '../workInboxContract'
import { WORK_INBOX_CAPABILITIES, WORK_INBOX_KINDS } from '../workInboxKinds'
import { inboxKindText, inboxPermissionText, inboxRuleText } from '../workInboxText'
import { ACCOUNTING_GENERAL_MANAGER_INBOX_KINDS } from './accountingGeneralManager'

const COMPANY = '10000000-0000-4000-8000-000000000001'
const ITEM = 'd1000000-0000-4000-8000-0000000000a1'
const PERMISSION = 'accounting.journal.gm-approve'
const KINDS = [
  ['accounting.journal-reversal-general-manager.v1', 'accounting.journal-reversal-general-manager-approval-required',
    '/muhasebe/genel-mudur-ters-kayit-onaylari'],
  ['accounting.normal-journal-draft-general-manager.v1', 'accounting.normal-journal-draft-general-manager-approval-required',
    `/muhasebe/normal-fisler/${ITEM}`],
] as const

describe('General Manager step inbox kinds', () => {
  it('lists both kinds once, opened by the existing General Manager capability, with Turkish words', () => {
    expect(ACCOUNTING_GENERAL_MANAGER_INBOX_KINDS.map((entry) => entry.kind)).toEqual(KINDS.map(([kind]) => kind))
    for (const [kind, rule] of KINDS) {
      expect(WORK_INBOX_KINDS.filter((entry) => entry.kind === kind))
        .toEqual([{ kind, module: 'accounting', capability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager }])
      expect(inboxKindText(kind)).not.toBe(kind)
      expect(inboxRuleText(rule)).not.toBeNull()
    }
    expect(WORK_INBOX_CAPABILITIES).toContain('accounting.journal-reversals.general-manager')
    expect(inboxPermissionText(PERMISSION)).toBe('Genel Müdür fiş onayı')
  })

  it.each(KINDS)('decodes a waiting %s item with its link and rule, and no amount', (kind, ruleCode, link) => {
    const ruleVersion = `work.approval-rule:${kind}:0`
    const decoded = decodeWorkInbox({
      companyId: COMPANY, view: 'awaiting-my-decision', generatedAtUtc: '2026-12-23T07:00:00Z',
      items: [{
        module: 'accounting', kind, itemId: ITEM, documentLabel: ITEM.slice(0, 8), link,
        waitingSinceUtc: '2026-12-18T07:00:00+00:00', awaitingPermission: PERMISSION,
        duration: { class: 'BusinessDays', state: 'Undefined', limit: null, dueAtUtc: null, isOverdue: null, policyVersion: null, holidayCalendar: null },
        ruleVersion,
        explanation: { rules: [{ ruleCode, threshold: null, actual: null, deviation: null, unit: null }], references: [] },
      }],
      sources: [{ module: 'accounting', kind, awaitingPermission: PERMISSION, durationClass: 'BusinessDays', ruleVersion, state: 'Ready', hasMore: false }],
    }, COMPANY)
    expect(decoded?.items.map((item) => [item.kind, item.link])).toEqual([[kind, link]])
  })
})
