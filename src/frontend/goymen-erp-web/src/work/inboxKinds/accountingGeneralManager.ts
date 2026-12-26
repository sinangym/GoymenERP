import { ACCOUNTING_CAPABILITY } from '../../accounting/capabilities'
import type { WorkInboxModuleText } from './textTypes'
import type { WorkInboxKind } from './types'

/**
 * WRK-03 (KLN-D124, KLN-D129): the approvals waiting at the General Manager step — journal reversals and normal journal
 * drafts (virman included) — in the one inbox. One record, two views: the separate General Manager screen stays. The kinds
 * open the inbox with the existing General Manager capability (accounting.journal.gm-approve); no new capability.
 */
export const ACCOUNTING_GENERAL_MANAGER_INBOX_KINDS: readonly WorkInboxKind[] = [
  { kind: 'accounting.journal-reversal-general-manager.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager },
  { kind: 'accounting.normal-journal-draft-general-manager.v1', module: 'accounting', capability: ACCOUNTING_CAPABILITY.journalReversalGeneralManager },
]

export const ACCOUNTING_GENERAL_MANAGER_INBOX_TEXT: WorkInboxModuleText = {
  kinds: {
    'accounting.journal-reversal-general-manager.v1': 'Fiş ters kaydı (Genel Müdür onayı)',
    'accounting.normal-journal-draft-general-manager.v1': 'Normal fiş / virman (Genel Müdür onayı)',
  },
  rules: {
    'accounting.journal-reversal-general-manager-approval-required':
      'Muhasebe müdürü onayladı; fiş ters kaydı Genel Müdür onayını bekliyor',
    'accounting.normal-journal-draft-general-manager-approval-required':
      'Muhasebe müdürü onayladı; fiş Genel Müdür onayını bekliyor',
  },
  permissions: {
    'accounting.journal.gm-approve': 'Genel Müdür fiş onayı',
  },
}
