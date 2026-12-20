/**
 * İP-15 (Sinan, 20 December 15.15): the approver sees the lines of the claim they will decide, read-only, inside
 * Onaylarım. The owner answers only under the approve name, only for a claim waiting for a decision and never to a person
 * who may not decide it; nothing here writes.
 */
import { DocumentsPanel } from '../documents/DocumentsPanel'
import { OWNER_KIND } from '../documents/contract'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString } from '../shell/shellState'
import { stateOf, useBoundaryRead } from '../settings/SalesPolicyParts'
import styles from '../settings/settings.module.css'
import { fetchExpenseClaimDecisionView } from './expenseClaimApi'
import type { ExpenseClaimChoice, ExpenseClaimDecisionView } from './expenseClaimContract'
import { EXPENSE_CLAIM_TEXT as T } from './expenseClaimText'

const nameOf = (choices: readonly ExpenseClaimChoice[], id: string): string =>
  choices.find((choice) => choice.id === id.toLowerCase())?.name ?? id

export function ExpenseClaimDecisionLines({ companyId, claimId }: { readonly companyId: string; readonly claimId: string }) {
  const read = useBoundaryRead(['finance-expense-claim-decision-view', companyId, claimId], true, (signal) =>
    fetchExpenseClaimDecisionView(companyId, claimId, signal),
  )
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const state = stateOf<ExpenseClaimDecisionView>(read.isPending, read.data)
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.decisionViewSubject} onRetry={() => void read.refetch()} />
  const { claim, expenseItems, costCenters } = state.data
  return (
    <section aria-label={T.decisionLinesHeading}>
      <h3>{T.decisionLinesHeading}</h3>
      <p>{claim.description}</p>
      <table className={styles.table}>
        <caption>{T.linesLegend}</caption>
        <thead>
          <tr>
            <th scope="col">{T.itemLabel}</th>
            <th scope="col">{T.costCenterLabel}</th>
            <th scope="col">{T.dateLabel}</th>
            <th scope="col">{T.amountLabel}</th>
            <th scope="col">{T.lineDescriptionLabel}</th>
            <th scope="col">{T.receiptLabel}</th>
          </tr>
        </thead>
        <tbody>
          {claim.lines.map((line) => (
            <tr key={line.lineNo}>
              <td>{nameOf(expenseItems, line.expenseItemId)}</td>
              <td>{nameOf(costCenters, line.costCenterId)}</td>
              <td>{line.spentOn}</td>
              <td>{line.amount}</td>
              <td>{line.description}</td>
              <td>{line.receipt === null ? T.receiptNone : T.receiptPinned}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className={styles.muted}>{T.decisionReceiptNote}</p>
      {namespace === null ? null : (
        <DocumentsPanel
          ownerKind={OWNER_KIND.financeExpenseClaim}
          ownerId={claim.id}
          companyId={companyId}
          namespace={namespace}
          entryGeneration={shell.routeEntryGeneration}
          heading={T.decisionReceiptsHeading}
        />
      )}
    </section>
  )
}
