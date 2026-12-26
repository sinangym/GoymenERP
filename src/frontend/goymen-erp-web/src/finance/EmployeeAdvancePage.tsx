/**
 * İP-15 3b-2 (proje kuralı decision (a), 22 Aralık 2026; S28.1) — Finans > İş avansları. One page on three routes, because
 * a shell route needs all of its names: `/finans/is-avanslari` (finance.expense-claims.manage: drafts, offset, cash),
 * `/finans/is-avanslari/onay` (finance.expense-claims.approve: the independent approver) and
 * `/finans/is-avanslari/odeme-onayi` (finance.expense-payment.draft.read + .approve: decides recorded cash movements and claim
 * payments). The menu draws one entry; the buttons follow the capabilities the server granted, and the server refuses
 * everything else (an approve-only user never prepares a draft or a payment).
 */
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { Frame, stateOf, useBoundaryRead } from '../settings/SalesPolicyParts'
import { FINANCE_CAPABILITY } from './capabilities'
import { fetchExpenseClaimChoices } from './expenseClaimApi'
import type { ExpenseClaimChoices } from './expenseClaimContract'
import { EmployeeAdvancePanel, PendingDecisions, type AdvanceAuthority } from './EmployeeAdvancePanel'
import { ADVANCE_TEXT as T } from './employeeAdvanceText'

export function EmployeeAdvancePage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <EmployeeAdvanceScreen key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function EmployeeAdvanceScreen({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const can: AdvanceAuthority = {
    manage: hasCapability(shell, FINANCE_CAPABILITY.employeeAdvances),
    approve: hasCapability(shell, FINANCE_CAPABILITY.employeeAdvanceApproval),
    payApprove: hasCapability(shell, FINANCE_CAPABILITY.employeeAdvancePaymentApproval),
  }
  const scope = [namespace ?? 'no-context', shell.routeEntryGeneration, 'employee-advance-page'] as const
  const choices = useBoundaryRead([...scope, 'choices'], namespace !== null && singleCompany && can.manage, (signal) =>
    fetchExpenseClaimChoices(companyId ?? '', signal))
  const intro = can.manage ? T.pageIntro : can.approve ? T.approverIntro : T.paymentApproverIntro

  if (!singleCompany || companyId === null) {
    return <Frame title={T.title} intro={intro}><StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} /></Frame>
  }
  if (namespace === null || (!can.manage && !can.approve && !can.payApprove)) {
    return <Frame title={T.title} intro={intro}><StateBlock state={{ kind: 'not-found' }} subject={T.subject} /></Frame>
  }
  const choiceState = stateOf<ExpenseClaimChoices>(choices.isPending, choices.data)
  return <Frame title={T.title} intro={intro}>
    {can.manage && choiceState.kind !== 'ready'
      ? <StateBlock state={choiceState} subject={T.subject} onRetry={() => void choices.refetch()} />
      : (can.manage || can.approve) && <EmployeeAdvancePanel companyId={companyId} scope={[...scope, 'panel']} can={can}
          employees={choiceState.kind === 'ready' ? choiceState.data.employees : []}
          currencies={choiceState.kind === 'ready' ? choiceState.data.currencies : []} />}
    {can.payApprove && <PendingDecisions companyId={companyId} scope={[...scope, 'decisions']} />}
  </Frame>
}
