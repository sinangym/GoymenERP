import type { WorkInboxKind } from './types'

export const FINANCE_INBOX_KINDS: readonly WorkInboxKind[] = [
  { kind: 'finance.party-credit-limit.v1', module: 'finance', capability: 'finance.party-credit-limit.work-decision' },
  { kind: 'finance.manual-bank-payment.v1', module: 'finance', capability: 'finance.manual-bank-payment.work-decision' },
  // WP1 D5: the native D-05 official invoice import is in the one inbox too.
  { kind: 'finance.official-invoice-import.v1', module: 'finance', capability: 'finance.official-invoice-import.work-decision' },
  // WP5: the remaining Finance approvals, each with the owner's existing approve control or route.
  { kind: 'finance.official-sales-invoice.v1', module: 'finance', capability: 'finance.official-sales-invoice.work-decision' },
  { kind: 'finance.manual-bank-payment-reversal.v1', module: 'finance', capability: 'finance.manual-bank-payment-reversal.work-decision' },
  { kind: 'finance.manual-receipt-reversal.v1', module: 'finance', capability: 'finance.manual-receipt-reversal.work-decision' },
  // E-35 (FNS-D207/D210): a recorded cash receipt waits for a second person; approve or reject in Onaylarım.
  { kind: 'finance.cash-receipt.v1', module: 'finance', capability: 'finance.cash-receipt.work-decision' },
  { kind: 'finance.expense-claim.v1', module: 'finance', capability: 'finance.expense-claim.work-decision' },
  // FNS-D208/D210: a record-first expense payment waits, after its record, for a second person; approve or reject in Onaylarım.
  { kind: 'finance.recorded-expense-payment.v1', module: 'finance', capability: 'finance.recorded-expense-payment.work-decision' },
  // FNS-D208/D210: a recorded virman waits for a second person; approve or reject (reversal on the rejection day) in Onaylarım.
  { kind: 'finance.cash-transfer.v1', module: 'finance', capability: 'finance.cash-transfer.work-decision' },
  { kind: 'finance.expense-payment.v1', module: 'finance', capability: 'finance.expense-payment.work-decision' },
  { kind: 'finance.bank-account.v1', module: 'finance', capability: 'finance.bank-account.work-decision' },
  { kind: 'finance.bank-account-iban-change.v1', module: 'finance', capability: 'finance.bank-account-iban-change.work-decision' },
  { kind: 'finance.credit-account.v1', module: 'finance', capability: 'finance.credit-account.work-decision' },
  { kind: 'finance.bank-credit-limit.v1', module: 'finance', capability: 'finance.bank-credit-limit.work-decision' },
  { kind: 'finance.credit-movement.v1', module: 'finance', capability: 'finance.credit-movement.work-decision' },
  { kind: 'finance.opening-balance.v1', module: 'finance', capability: 'finance.opening-balance.work-decision' },
  { kind: 'finance.opening-balance-reversal.v1', module: 'finance', capability: 'finance.opening-balance-reversal.work-decision' },
  { kind: 'finance.cash-exchange-book-value.v1', module: 'finance', capability: 'finance.cash-exchange-book-value.work-decision' },
  // YOL-D41 / WP8: owner-authorized decision routes live in Work; no separate Finance page.
  { kind: 'finance.cash-account.v1', module: 'finance', capability: 'finance.cash-account.work-decision' },
  { kind: 'finance.cash-account-passivation.v1', module: 'finance', capability: 'finance.cash-account-passivation.work-decision' },
  { kind: 'finance.cash-account-reactivation.v1', module: 'finance', capability: 'finance.cash-account-reactivation.work-decision' },
  // AG-043 (FNS-D144/D157): shown and followed in Onaylarım; decided only on the supplier advances screen (its approve control).
  { kind: 'finance.supplier-advance-offset.v1', module: 'finance', capability: 'finance.supplier-advance-offsets.approve' },
]
