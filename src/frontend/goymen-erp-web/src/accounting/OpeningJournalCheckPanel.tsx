import { useQuery } from '@tanstack/react-query'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import type { NormalJournalDraft } from './contract'
import { fetchOpeningJournalCheck } from './openingJournalApi'
import { notEnteredWarnings, type OpeningCheck, type OpeningRefusal } from './openingJournalContract'
import { OPENING_JOURNAL_TEXT as T, openingItemStatusText, openingRefusalText, openingStockCodeStatusText,
  openingStockPurposeText } from './openingJournalText'
import { KIND_LABEL, RECONCILIATION_TEXT as R, REASON_LABEL, STATUS_LABEL } from './reconciliationText'
import { normalSourceRefText } from './accountingText'
import styles from './Accounting.module.css'


const quantityText = (kilograms: string | null, others: number) =>
  `${kilograms ?? '—'}${others === 0 ? '' : ` ${T.stockOtherUnits(others)}`}`

/**
 * Q-19 Şekil B: the difference report of one opening draft (trial balance through its accounting date + the draft ↔ the
 * sub-ledger, per control-account scope of its currency). It only shows the server's figures and refusals; the approval
 * itself is decided again by the server.
 */
export function OpeningJournalCheckPanel({ namespace, companyId, draft }: {
  readonly namespace: string
  readonly companyId: string
  readonly draft: NormalJournalDraft
}) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const query = useQuery({
    queryKey: [namespace, shell.routeEntryGeneration, 'accounting', 'opening-journal-check', draft.draftId, draft.version],
    retry: false,
    queryFn: async ({ signal }) => {
      const captured = boundary.capture()
      const answer = await fetchOpeningJournalCheck(companyId, draft.draftId, signal)
      if (answer.type === 'http' && (answer.status === 401 || answer.status === 403)) boundary.report(answer.status, captured)
      return answer
    },
  })
  const state = (query.isPending ? { kind: 'initial-loading' } : classifyOutcome(query.data ?? { type: 'malformed' })) as RemoteViewState<OpeningCheck>
  return <section aria-label={T.checkTitle}>
    <h2>{T.checkTitle}</h2>
    <p className={styles.help}>{T.checkHelp}</p>
    {state.kind !== 'ready' ? <StateBlock state={state} subject={T.checkSubject} onRetry={() => void query.refetch()} /> : <>
      {state.data.canApprove
        ? <p role="status" className={styles.noticeOk}>{T.canApprove}</p>
        : <div role="alert" className={styles.noticeWarn}>{T.cannotApprove}<ul>{state.data.refusals.map(code => <li key={code}>{openingRefusalText(code)}</li>)}</ul></div>}
      {state.data.stockMovement.status === 'Exists' ? <p className={styles.help}>{T.stockMovement(state.data.stockMovement.movementCount)}</p> : null}
      {state.data.postedOpeningJournalId !== null ? <p className={styles.help}>{T.postedJournal}</p> : null}
      {state.data.lines.length === 0 ? <p className={styles.help}>{T.noLines}</p> : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.checkTitle}</caption>
        <thead><tr><th scope="col">{R.kind}</th><th scope="col">{R.accounts}</th><th scope="col" className={styles.amount}>{R.trialBalance}</th><th scope="col" className={styles.amount}>{R.subledger}</th><th scope="col" className={styles.amount}>{R.difference}</th><th scope="col">{R.status}</th><th scope="col">{R.reason}</th></tr></thead>
        <tbody>{state.data.lines.map((line, index) => <tr key={`${line.subledgerKind}:${line.scopeId ?? '-'}:${index}`}>
          <td>{KIND_LABEL[line.subledgerKind]}</td><td>{line.accountCodes.join(', ')}</td>
          <td className={styles.amount}>{line.trialBalance ?? R.noValue}</td><td className={styles.amount}>{line.subledger ?? R.noValue}</td>
          <td className={styles.amount}>{line.difference ?? R.noValue}</td><td>{STATUS_LABEL[line.status]}</td>
          <td>{line.unavailableReason === null ? '' : REASON_LABEL[line.unavailableReason] ?? line.unavailableReason}</td>
        </tr>)}</tbody>
      </table></div>}
      {(state.data.pendingBatchLines?.length ?? 0) === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.pendingTitle}</caption>
        <thead><tr><th scope="col">{T.pendingBatch}</th><th scope="col">{T.pendingLine}</th><th scope="col">{T.pendingDocument}</th>
          <th scope="col">{T.notComparedCurrency}</th><th scope="col" className={styles.amount}>{T.pendingAmount}</th><th scope="col">{T.pendingReason}</th></tr></thead>
        <tbody>{state.data.pendingBatchLines!.map(line => <tr key={`${line.batchId}:${line.lineNumber}`}>
          <td>{T.pendingKinds[line.batchKind] ?? line.batchKind}</td><td>{line.lineNumber}</td><td>{line.documentNumber}</td>
          <td>{normalSourceRefText(line.currencyId)}</td><td className={styles.amount}>{line.amount}</td><td>{T.pendingReasonText(line.reasonCode)}</td>
        </tr>)}</tbody>
      </table></div>}
      {state.data.partySides === undefined ? null : <div role="note"><div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.partySidesTitle}</caption>
        <thead><tr><th scope="col">{T.partySide}</th><th scope="col" className={styles.amount}>{T.partyFinance}</th>
          <th scope="col" className={styles.amount}>{T.partyDraft}</th><th scope="col" className={styles.amount}>{T.partyDifference}</th></tr></thead>
        <tbody>
          <tr><td>{T.partyReceivable}</td><td className={styles.amount}>{state.data.partySides.receivable}</td>
            <td className={styles.amount}>{state.data.partySides.draftReceivable}</td><td className={styles.amount}>{state.data.partySides.receivableDifference}</td></tr>
          <tr><td>{T.partyPayable}</td><td className={styles.amount}>{state.data.partySides.payable}</td>
            <td className={styles.amount}>{state.data.partySides.draftPayable}</td><td className={styles.amount}>{state.data.partySides.payableDifference}</td></tr>
        </tbody>
      </table></div><p>{T.partySidesNote}</p></div>}
      {(state.data.foreignItems?.length ?? 0) === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.foreignCheckTitle}</caption>
        <thead><tr><th scope="col">{T.notComparedCurrency}</th><th scope="col">{T.foreignSide}</th><th scope="col" className={styles.amount}>{T.foreignRateHead}</th>
          <th scope="col" className={styles.amount}>{T.foreignAmount}</th><th scope="col" className={styles.amount}>{T.foreignDraftAmount}</th>
          <th scope="col" className={styles.amount}>{T.foreignTl}</th><th scope="col" className={styles.amount}>{T.foreignDraftTl}</th></tr></thead>
        <tbody>{state.data.foreignItems!.map(item => <tr key={`${item.currencyId}:${item.exchangeRate}:${item.side}`}>
          <td>{normalSourceRefText(item.currencyId)}</td><td>{T.foreignSides[item.side]}</td><td className={styles.amount}>{item.exchangeRate}</td>
          <td className={styles.amount}>{item.amount}</td><td className={styles.amount}>{item.draftAmount}</td>
          <td className={styles.amount}>{item.localAmount}</td><td className={styles.amount}>{item.draftLocalAmount}</td>
        </tr>)}</tbody>
      </table></div>}
      {state.data.gaps.length === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.gapsTitle}</caption>
        <thead><tr><th scope="col">{T.gapKind}</th><th scope="col">{T.gapScope}</th><th scope="col" className={styles.amount}>{T.gapBalance}</th><th scope="col">{T.gapStatus}</th><th scope="col">{R.reason}</th></tr></thead>
        <tbody>{state.data.gaps.map((gap, index) => <tr key={`${gap.subledgerKind}:${gap.scopeId ?? '-'}:${index}`}>
          <td>{KIND_LABEL[gap.subledgerKind]}</td><td>{gap.scopeName ?? gap.scopeId ?? ''}</td>
          <td className={styles.amount}>{gap.subledger ?? R.noValue}</td><td>{openingItemStatusText(gap.status)}</td>
          <td>{gap.unavailableReason === null ? '' : REASON_LABEL[gap.unavailableReason] ?? gap.unavailableReason}
            {gap.unavailableProductId !== null || gap.unavailableLocationId !== null
              ? ` · ${T.unvalued(gap.unavailableProductId, gap.unavailableLocationId)}` : null}</td>
        </tr>)}</tbody>
      </table></div>}
      {state.data.stockAccounts.length === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.stockSplitTitle}</caption>
        <thead><tr><th scope="col">{T.stockSplitAccount}</th><th scope="col" className={styles.amount}>{T.stockSplitAmount}</th>
          <th scope="col" className={styles.amount}>{T.stockQuantity}</th><th scope="col" className={styles.amount}>{T.stockSplitExpected}</th><th scope="col" className={styles.amount}>{T.stockSplitDifference}</th>
          <th scope="col">{T.stockSplitStatus}</th><th scope="col">{T.stockSplitRemoval}</th></tr></thead>
        <tbody>{state.data.stockAccounts.map(account => <tr key={account.accountId}>
          <td>{account.accountCode || account.accountId}</td><td className={styles.amount}>{account.trialBalance}</td>
          <td className={styles.amount}>{quantityText(account.quantityKg, account.otherUnitPositions ?? 0)}</td>
          <td className={styles.amount}>{account.expected ?? '—'}</td><td className={styles.amount}>{account.difference ?? '—'}</td>
          <td>{openingItemStatusText(account.status)}</td>
          <td>{account.removedAtUtc === null ? '—'
            : T.stockRemoval(account.removedByUserId ?? '—', account.removalApprovedByUserId ?? '—', account.removedAtUtc)}</td>
        </tr>)}</tbody>
      </table><p className={styles.help}>{T.stockSplitNote}</p></div>}
      {state.data.stockCodes.length === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.stockCodesTitle}</caption>
        <thead><tr><th scope="col">{T.stockCode}</th><th scope="col" className={styles.amount}>{T.stockQuantity}</th><th scope="col" className={styles.amount}>{T.stockCodeAmount}</th><th scope="col">{T.stockCodePurpose}</th>
          <th scope="col">{T.stockCodeAccount}</th><th scope="col">{T.stockCodeStatus}</th></tr></thead>
        <tbody>{state.data.stockCodes.map(code => <tr key={code.mikroCode}>
          <td>{code.mikroCode}</td><td className={styles.amount}>{quantityText(code.quantityKg, code.otherUnitPositions)}</td>
          <td className={styles.amount}>{code.amount}</td><td>{openingStockPurposeText(code.purpose)}</td>
          <td>{code.accountCode ?? '—'}</td><td>{openingStockCodeStatusText(code.status)}</td>
        </tr>)}</tbody>
      </table>{state.data.stockPurposeChooserIds.length === 0 ? null : <p className={styles.help}>{T.stockChoosers}</p>}</div>}
      {state.data.stockCodes.every(code => code.unvalued.length === 0) ? null : <div role="status" className={styles.noticeWarn}><ul>
        {state.data.stockCodes.flatMap(code => code.unvalued.map(position =>
          <li key={`${code.mikroCode}:${position.locationId}:${position.productId}`}>
            {T.stockUnvalued(code.mikroCode, position.productId, position.locationId, position.quantity, position.isKilogram)}</li>))}</ul></div>}
      {state.data.stockUnattributed.length === 0 ? null : <div role="status" className={styles.noticeWarn}><ul>
        {state.data.stockUnattributed.map(position => <li key={`${position.locationId}:${position.productId}`}>
          {T.stockUnattributed(position.productId, position.locationId)}</li>)}</ul></div>}
      {notEnteredWarnings(state.data.notCompared).length === 0 ? null : <div role="status" className={styles.noticeWarn}>
        <ul>{notEnteredWarnings(state.data.notCompared).map((other, index) => <li key={`not-entered:${other.subledgerKind}:${other.scopeId ?? '-'}:${other.currencyId}:${index}`}>
          {T.notEntered(normalSourceRefText(other.currencyId), other.subledger)}</li>)}</ul>
        <p>{T.notEnteredNote}</p>
      </div>}
      {state.data.notCompared.length === 0 ? null : <div className={styles.tableWrap}><table className={styles.table}>
        <caption>{T.notComparedTitle}</caption>
        <thead><tr><th scope="col">{T.gapKind}</th><th scope="col">{T.gapScope}</th><th scope="col">{T.notComparedCurrency}</th><th scope="col" className={styles.amount}>{T.gapBalance}</th><th scope="col">{T.gapStatus}</th></tr></thead>
        <tbody>{state.data.notCompared.map((other, index) => <tr key={`${other.subledgerKind}:${other.scopeId ?? '-'}:${other.currencyId}:${index}`}>
          <td>{KIND_LABEL[other.subledgerKind]}</td><td>{other.scopeName ?? other.scopeId ?? ''}</td><td>{normalSourceRefText(other.currencyId)}</td>
          <td className={styles.amount}>{other.subledger ?? R.noValue}</td><td>{openingItemStatusText(other.status)}</td>
        </tr>)}</tbody>
      </table><p className={styles.help}>{T.notComparedNote}</p></div>}
      <button type="button" onClick={() => void query.refetch()}>{T.refresh}</button>
    </>}
  </section>
}

/**
 * Q-19 v2: what stopped an opening approval, as its 409 told it. Without the reconciliation read name the server gives only
 * each item's kind and status, and the screen says so; it never fills in a figure.
 */
export function OpeningRefusalDetail({ detail }: { readonly detail: OpeningRefusal }) {
  return <div className={styles.help}>
    <p>{T.refusalTitle}</p>
    <ul>{detail.items.map((item, index) => <li key={`${item.subledgerKind}:${item.scopeId ?? '-'}:${index}`}>
      {T.refusalItem(KIND_LABEL[item.subledgerKind], openingItemStatusText(item.status))}
      {detail.figuresVisible && item.scopeName !== null ? ` · ${item.scopeName}` : null}
      {detail.figuresVisible && item.subledger !== null ? ` · ${R.subledger}: ${item.subledger}` : null}
      {detail.figuresVisible && item.trialBalance !== null ? ` · ${R.trialBalance}: ${item.trialBalance}` : null}
      {detail.figuresVisible && item.difference !== null ? ` · ${R.difference}: ${item.difference}` : null}
      {detail.figuresVisible && (item.unavailableProductId !== null || item.unavailableLocationId !== null)
        ? ` · ${T.unvalued(item.unavailableProductId, item.unavailableLocationId)}` : null}
    </li>)}</ul>
    {detail.figuresVisible ? null : <p>{T.refusalHidden}</p>}
  </div>
}
