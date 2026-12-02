import { SALES_CUSTOMER_RETURN_WORK_KIND, SALES_CUSTOMER_RETURN_WORK_CAPABILITY } from './workSalesCustomerReturnDecision'
import { IDENTITY_ACCESS_GRANT_WORK_KIND, IDENTITY_ACCESS_GRANT_WORK_CAPABILITY } from './workIdentityAccessGrantDecision'
import { JOURNAL_REVERSAL_WORK_KIND, JOURNAL_REVERSAL_WORK_CAPABILITY } from './workJournalReversalDecision'
import { ACCOUNTING_PERIOD_WORK_CAPABILITY, isAccountingPeriodWorkKind } from './workAccountingPeriodDecision'
import { NORMAL_JOURNAL_WORK_CAPABILITY } from './workNormalJournalDecision'
import { isNativeFinanceDecisionKind, NATIVE_FINANCE_WORK_CAPABILITY } from './workNativeFinanceDecision'
import { EXPENSE_PAYMENT_WORK_DECISION_CAPABILITY, isWorkReversalKind, REVERSAL_WORK_DECISION_CAPABILITY, PRODUCT_PRICE_LIST_WORK_DECISION_CAPABILITY, PRODUCT_PACKAGE_WORK_DECISION_CAPABILITY, BANK_IBAN_WORK_DECISION_CAPABILITY, MANUAL_BANK_PAYMENT_WORK_DECISION_CAPABILITY, COUNTERPARTY_WORK_DECISION_CAPABILITY, isCounterpartyWorkDecisionKind, DISPATCH_NOTE_WORK_DECISION_CAPABILITY, CUSTOMER_RETURN_WORK_DECISION_CAPABILITY } from './workDecisionApi'
import type { WorkDecisionKind } from './workDecisionApi'

/** Same native decision capability as the mounted Work route; never an AI grant. */
export function workDecisionCapability(kind: WorkDecisionKind): string {
  return kind === SALES_CUSTOMER_RETURN_WORK_KIND ? SALES_CUSTOMER_RETURN_WORK_CAPABILITY
    : kind === IDENTITY_ACCESS_GRANT_WORK_KIND ? IDENTITY_ACCESS_GRANT_WORK_CAPABILITY
    : kind === JOURNAL_REVERSAL_WORK_KIND ? JOURNAL_REVERSAL_WORK_CAPABILITY
    : isAccountingPeriodWorkKind(kind) ? ACCOUNTING_PERIOD_WORK_CAPABILITY[kind]
    : kind === 'accounting.normal-journal-draft.v1' ? NORMAL_JOURNAL_WORK_CAPABILITY
    : isNativeFinanceDecisionKind(kind) ? NATIVE_FINANCE_WORK_CAPABILITY[kind]
    : kind === 'finance.expense-payment.v1' ? EXPENSE_PAYMENT_WORK_DECISION_CAPABILITY
    : isWorkReversalKind(kind) ? REVERSAL_WORK_DECISION_CAPABILITY[kind]
    : kind === 'product.price-list-version.v1' ? PRODUCT_PRICE_LIST_WORK_DECISION_CAPABILITY
    : kind === 'product.package-standard-version.v1' ? PRODUCT_PACKAGE_WORK_DECISION_CAPABILITY
    : kind === 'finance.bank-account-iban-change.v1' ? BANK_IBAN_WORK_DECISION_CAPABILITY
    : kind === 'finance.manual-bank-payment.v1' ? MANUAL_BANK_PAYMENT_WORK_DECISION_CAPABILITY
    : kind === 'logistics.customer-return.v1' ? CUSTOMER_RETURN_WORK_DECISION_CAPABILITY
    : kind === 'logistics.dispatch-note.v1' ? DISPATCH_NOTE_WORK_DECISION_CAPABILITY
    : isCounterpartyWorkDecisionKind(kind) ? COUNTERPARTY_WORK_DECISION_CAPABILITY[kind]
    : kind === 'inventory.transfer-loss.v1' ? 'inventory.transfer-loss.work-decision'
    : kind === 'manufacturing.plan.v1' ? 'manufacturing.plans.work-decision'
    : kind === 'purchasing.incoming-invoice-variance.v1' ? 'purchasing.invoice-variance.work-decision'
    : kind.replace('.v1', '.work-decision')
}
