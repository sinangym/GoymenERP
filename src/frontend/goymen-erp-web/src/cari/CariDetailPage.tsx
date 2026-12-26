/**
 * C-03 Cari 360 — authorized core summary.
 *
 * Scope is the accepted spec §5.1 and nothing beyond it. Deliberately absent from the
 * card's own read, and forbidden by `mockTruthForbidden`: balance, risk, credit limit,
 * open items, orders, stock, bank/tax/registry, timeline, CRM, AI. A tab or a card whose
 * owner API does not exist is not rendered empty — it is not rendered.
 *
 * ALC-S13: the Cari 360 tabs (Satış, Alış, Finans) below are NOT the card's read. Each is
 * its owner module's own port (Sales' open-order report, Purchasing's supplier-filtered
 * order list, Finance's party-account view), offered only under that owner's capability
 * and read only when the user opens the tab. Cari computes nothing in them.
 *
 * Documents are no longer on that list: AT-065 gave them an owner API (the document
 * vault). The panel below is the vault's, answered by the server under the vault's
 * own names AND this card's read; without them it is not rendered at all.
 *
 * There is no zero, no dash and no placeholder standing in for a number nobody
 * has computed yet. An empty card reads as "this counterparty has none", which is
 * a claim, and we are not entitled to make it.
 */

import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams } from 'react-router'
import { fetchCounterpartyDetail } from './detailApi'
import { PARTY_KIND, PROBLEM_CODE, problemCodeOf } from './contract'
import { API_BASE, isCommandContractReady } from './clientContract'
import { LEGACY_ROLE_HEADING, NO_COMMERCIAL_ROLE_DETAIL, rolesText } from './roleText'
import {
  CARI_ACCOUNT_STATUS_TEXT as STATUS,
  CARI_CARD_TEXT as CARD,
  CARI_CONTRACT_REFUSAL_TEXT as CONTRACT_REFUSAL,
} from './cariCommandText'
import { CARI_CONTROL_CAPABILITY, targetIsActive } from './accountStatusContract'
import { AccountStatusControl, AccountStatusRecoveryNotice } from './AccountStatusControl'
import { CariCompanyRelationships } from './CariCompanyRelationships'
import { CariTaxIdentityPanel } from './CariTaxIdentityPanel'
import { CariTradeNamePanel } from './CariTradeNamePanel'
import { CariGroupCompanyLinkPanel } from './CariGroupCompanyLinkPanel'
import { CariLegalNamePanel } from './CariLegalNamePanel'
import { CariMergePanel } from './CariMergePanel'
import { CariIdentityHistoryPanel, IDENTITY_HISTORY_QUERY_KIND } from './CariIdentityHistoryPanel'
import { CariCustomerGroupPanel } from './CariCustomerGroupPanel'
import { CariResponsiblePanel } from './CariResponsiblePanel'
import { CariEDocumentPanel } from './CariEDocumentPanel'
import { CariPartyIbanPanel } from './CariPartyIbanPanel'
import { PARTY_IBAN_CAPABILITY } from './partyIban'
import { CariIntegrationCodeEditor } from './CariIntegrationCodeEditor'
import { CariDraftActivationPanel } from './CariDraftActivationPanel'
import { DRAFT_ACTIVATE_CAPABILITY } from './draftActivation'
import { INTEGRATION_CODE_CAPABILITY } from './integrationCode'
import {
  armTaxIdentityDiscard,
  forgetTaxIdentityAttempt,
  reconcileTaxIdentityDiscards,
  taxIdentityBindingForShell,
} from './pendingTaxIdentityAttempt'
import { DocumentsPanel } from '../documents/DocumentsPanel'
import { OWNER_KIND } from '../documents/contract'
import { FINANCE_CAPABILITY, FINANCE_ROUTE, partyLedgerPath } from '../finance/capabilities'
import { CreditPanel } from '../finance/CreditPanel'
import { PartyFinanceActions } from '../finance/PartyFinanceActions'
import { Cari360Tabs } from './Cari360Tabs'
import { useAccountStatusFlow, type AccountStatusApplied } from './useAccountStatusFlow'
import type { CounterpartyDetail } from './detailContract'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { CAPABILITY } from '../shell/capabilities'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useCompanyDirectory } from '../shell/useShellOrchestrator'
import { StateBlock } from '../shell/StateBlock'
import styles from './CariDetailPage.module.css'
import { RecordNotesSection } from '../work/RecordNotesSection'

/** See CariListPage: a contract refusal is about this client, never about the record. */
const CONTRACT_PROBLEM_CODES = new Set<string>([
  PROBLEM_CODE.clientContractRequired,
  PROBLEM_CODE.clientContractUnsupported,
])

const KIND_LABEL: Record<number, string> = {
  [PARTY_KIND.LegalEntity]: 'Tüzel kişi',
  [PARTY_KIND.NaturalPerson]: 'Gerçek kişi',
}

/** The side reads that show the party's names (the legal name panel and the trade name panel). */
// The identity history shows the dated legal name too, so a names change refreshes it as well (KLN-D38).
const NAMES_QUERY_KINDS = new Set<string>([
  'counterparty-legal-name',
  'counterparty-trade-name',
  IDENTITY_HISTORY_QUERY_KIND,
])

/**
 * Remounted on every context change, exactly like the list (#147 P1-2). A detail
 * screen is worse than a list here: the Cari's NAME is in the heading and the
 * breadcrumb, so a stale render would put one company's counterparty under
 * another company's label.
 */
export function CariDetailPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const { partyId } = useParams()
  const scopePartyId = partyId ?? ''
  const last = useRef<typeof shell | null>(null)

  useEffect(() => {
    const before = last.current
    last.current = shell
    reconcileTaxIdentityDiscards(shell, scopePartyId, API_BASE)
    if (
      before !== null &&
      before.phase === 'confirming-switch' &&
      shell.phase !== 'confirming-switch' &&
      shell.phase !== 'idle'
    ) {
      forgetTaxIdentityAttempt(taxIdentityBindingForShell(before, scopePartyId, API_BASE))
    }
  }, [scopePartyId, shell])

  useEffect(
    () => () => {
      const before = last.current
      if (before !== null && before.phase === 'confirming-switch') {
        armTaxIdentityDiscard(
          taxIdentityBindingForShell(before, scopePartyId, API_BASE),
          before.committedContextRevision,
        )
      }
    },
    [scopePartyId],
  )

  return <CariDetail key={`${namespace ?? 'no-context'}::${scopePartyId}`} namespace={namespace} />
}

function CariDetail({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const entryGeneration = shell.routeEntryGeneration
  const { partyId } = useParams()
  const boundary = useAuthBoundary()
  const directory = useCompanyDirectory()

  const activeCompanyId = shell.activeContext?.companyId ?? null
  const scopeMode = shell.activeContext?.scopeMode ?? 'single'
  const singleCompanyContext = scopeMode === 'single' && activeCompanyId !== null

  const activeCompany = useMemo(
    () => directory.find((c) => c.id === activeCompanyId) ?? null,
    [directory, activeCompanyId],
  )
  const canEditContact = hasCapability(shell, CAPABILITY.cariAccountsContactUpdate)
  const canOpenLedger = hasCapability(shell, CAPABILITY.financePartyLedgerCari)
  /**
   * The status action's own control capability — read straight from the server snapshot,
   * exactly like the route capabilities, and never derived from the detail grant: reading
   * a record and changing its company account's state are different authorities. The
   * server publishes no such id today, so this is false and the action is absent.
   */
  const canChangeStatus = hasCapability(shell, CARI_CONTROL_CAPABILITY.accountStatusUpdate)
  const queryClient = useQueryClient()

  /**
   * A status change the server APPLIED (204), waiting for the fresh read it owes.
   *
   * The 204 has no body, so nothing about the record's new state is known until that
   * read LANDS — `baseline` is the detail query's own READ COUNT at the moment of the
   * 204, and only a higher count counts. A read that is paused (offline) or that fails
   * leaves the cached data exactly where it was, and that data is NOT the fresh read,
   * however settled the query looks (Dirac #250 P2-2). While it is pending the action
   * is closed and the screen says so; the retry it offers is the read's, never the write.
   */
  const [pendingAdopt, setPendingAdopt] = useState<{
    readonly applied: AccountStatusApplied
    readonly baseline: number
  } | null>(null)
  /** The last adopted result, shown until the next window opens. */
  const [saved, setSaved] = useState<AccountStatusApplied | null>(null)

  const detailQueryKey = useMemo(
    () => [
      namespace ?? 'no-context',
      // Entry-scoped for the same reason as C-01: a Back within the stale window
      // must not paint the previous entry's record while its authorization is
      // still being revalidated (#148).
      entryGeneration,
      'counterparty-detail',
      partyId ?? '',
    ],
    [namespace, entryGeneration, partyId],
  )
  const query = useQuery({
    queryKey: detailQueryKey,
    enabled: namespace !== null && singleCompanyContext && (partyId ?? '').length > 0,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchCounterpartyDetail(
        partyId ?? '',
        activeCompanyId ?? '',
        signal,
        namespace === null ? null : { origin: API_BASE, namespace },
      )
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        boundary.report(outcome.status, snapshot)
      }
      return outcome
    },
  })

  const state = (
    query.isPending
      ? { kind: 'initial-loading' }
      : classifyOutcome(query.data ?? { type: 'malformed' })
  ) as RemoteViewState<CounterpartyDetail>

  /**
   * Adopting the fresh read a 204 owes. The cached reads in this context — the detail
   * AND the list, which shows the account's state in its rows — are dropped when the
   * control reports the success; this effect closes the pending state once the detail
   * read has actually landed, and leaves it open (read recovery) while it has not.
   */
  /**
   * How many results THIS query has taken — the query's own monotonic counter, never a
   * clock. `dataUpdatedAt` is `Date.now()`, so two reads that land inside the same
   * millisecond carry the same stamp and a stamp comparison then reads as "no read
   * landed at all": the 204 above stayed pending forever and the screen waited for a
   * read that had already arrived. A count cannot collide with itself.
   *
   * It lives on the query's STATE, not on the observer's result, so it is read from the
   * client rather than off `query`. The render that reads it is guaranteed: a read that
   * lands moves `fetchStatus` below through fetching -> idle, and that one IS part of
   * the result this component tracks.
   */
  const readCount = queryClient.getQueryState(detailQueryKey)?.dataUpdateCount ?? 0
  const onApplied = useCallback(
    (applied: AccountStatusApplied) => {
      setSaved(null)
      setPendingAdopt({ applied, baseline: readCount })
      if (namespace !== null) {
        void queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] === namespace })
      }
    },
    [namespace, queryClient, readCount],
  )
  const onBeginNewAttempt = useCallback(() => setSaved(null), [])
  // Both names panels show the legal name and fence on the same PARTY version, so a change in either one refreshes the
  // card's own read and the other panel's read (F-027, ALS-D111/ALS-D97).
  const onNamesChanged = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: detailQueryKey })
    void queryClient.invalidateQueries({
      predicate: (q) =>
        q.queryKey[0] === namespace && typeof q.queryKey[1] === 'string' && NAMES_QUERY_KINDS.has(q.queryKey[1]),
    })
  }, [detailQueryKey, namespace, queryClient])
  // KIM-D72: an applied (or refused-as-stale) Mikro code change re-reads the card, whose account block carries the code
  // and the account version the next change is fenced on.
  const onAccountChanged = useCallback(() => {
    void queryClient.invalidateQueries({ queryKey: detailQueryKey })
  }, [detailQueryKey, queryClient])
  // A recorded succession makes THIS cari's account passive in the selected company (KLN-D38), so every cached read of
  // this context (the detail, its account facts and the list rows) is dropped and read again.
  const onSucceeded = useCallback(() => {
    if (namespace !== null) {
      void queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] === namespace })
    }
  }, [namespace, queryClient])
  const readOutcomeType = query.data?.type ?? null
  const fetchStatus = query.fetchStatus
  useEffect(() => {
    if (pendingAdopt === null || fetchStatus !== 'idle') return
    // Settled, but on the SAME data the 204 was issued against: not the fresh read.
    if (readCount <= pendingAdopt.baseline || readOutcomeType !== 'ok-single') return
    // oxlint-disable-next-line react/set-state-in-effect -- adopts the fresh read a definite 204 owes, once
    setSaved(pendingAdopt.applied)
    setPendingAdopt(null)
  }, [pendingAdopt, fetchStatus, readCount, readOutcomeType])

  /**
   * The action's whole state — attempt, window, reason, dirty scope — lives HERE, above
   * the branches below, so a read that fails during a same-key retry cannot unmount it.
   */
  const contractContext = useMemo(
    () => (namespace === null ? null : { origin: API_BASE, namespace }),
    [namespace],
  )
  const readyDetail = state.kind === 'ready' ? state.data : null
  const statusTriggerRef = useRef<HTMLButtonElement | null>(null)
  const statusSummaryRef = useRef<HTMLParagraphElement | null>(null)
  const statusUnresolvedRef = useRef<HTMLDivElement | null>(null)
  const flow = useAccountStatusFlow({
    triggerRef: statusTriggerRef,
    summaryRef: statusSummaryRef,
    unresolvedRef: statusUnresolvedRef,
    partyId: partyId ?? '',
    companyId: activeCompanyId,
    namespace,
    detail: readyDetail,
    readCount,
    refetch: query.refetch,
    // Computed each render: the slot moves when the detail read records itself, and
    // that read is what re-renders this card.
    contractReady: isCommandContractReady(contractContext),
    disabled: pendingAdopt !== null,
    onApplied,
    onBeginNewAttempt,
  })

  // C-03A is single-company, like C-01A. Group scope has no accepted per-company
  // representation, and a detail screen cannot honestly show "the" account when
  // there could be several.
  if (!singleCompanyContext) {
    return (
      <section aria-labelledby="cari-detail-heading" className={styles.page}>
        <h1 id="cari-detail-heading">Cari 360</h1>
        <StateBlock
          state={{ kind: 'no-authorized-company' }}
          subject="Cari 360 için tek şirket bağlamı"
        />
      </section>
    )
  }

  const contractRefusal =
    query.data?.type === 'http' &&
    query.data.status === 409 &&
    CONTRACT_PROBLEM_CODES.has(problemCodeOf(query.data.body) ?? '')

  if (contractRefusal) {
    return (
      <section aria-labelledby="cari-detail-heading" className={styles.page}>
        <h1 id="cari-detail-heading">Cari 360</h1>
        <BackToList />
        <div role="alert" data-state="client-contract">
          <p>
            <strong>{CONTRACT_REFUSAL.title}</strong>
          </p>
          <p>{CONTRACT_REFUSAL.detail}</p>
        </div>
        {/**
          * An unresolved status attempt keeps its recovery HERE too. "Sayfayı yenileyin"
          * above would drop the local key; so the read is offered in place, and the
          * same-key retry stays reachable once compatibility is back in this context
          * (Dirac #250 second round, finding 2).
          */}
        {canChangeStatus && flow.attempt.state.phase !== 'idle' ? (
          <div data-state="contract-refusal-recovery">
            <p className={styles.recovery}>{STATUS.contractRefusalRecovery}</p>
            <p>
              <button type="button" className={styles.action} onClick={() => void query.refetch()}>
                {STATUS.readAgainInPlace}
              </button>
            </p>
            <AccountStatusRecoveryNotice flow={flow} unresolvedRef={statusUnresolvedRef} />
          </div>
        ) : null}
        {pendingAdopt !== null ? (
          <p className={styles.recovery} role="status" data-state="read-recovery">
            {STATUS.readRecovery}
          </p>
        ) : null}
      </section>
    )
  }

  if (state.kind !== 'ready') {
    return (
      <section aria-labelledby="cari-detail-heading" className={styles.page}>
        {/* The heading stays generic until a record is verified. Putting the id or
            a partial name here would confirm a record exists to a caller who may
            not be entitled to know it — the same non-disclosure rule as the
            404 block itself (§6). */}
        <h1 id="cari-detail-heading">Cari 360</h1>
        <BackToList />
        {pendingAdopt !== null ? (
          // A READ recovery: the change was applied, the read after it was not. The retry
          // below is the read's own; no second PUT exists on this path.
          <p className={styles.recovery} role="status" data-state="read-recovery">
            {STATUS.readRecovery}
          </p>
        ) : null}
        <StateBlock state={state} subject="cari" onRetry={() => void query.refetch()} />
        {/* An unresolved attempt keeps its recovery — same key, same body, explicit retry
            or abandon — while the record cannot be read (Dirac #250 P2-1). */}
        {canChangeStatus ? <AccountStatusRecoveryNotice flow={flow} unresolvedRef={statusUnresolvedRef} /> : null}
      </section>
    )
  }

  const detail = state.data
  const account = detail.account

  return (
    <section aria-labelledby="cari-detail-heading" className={styles.page}>
      <h1 id="cari-detail-heading">{detail.legalName}</h1>
      <BackToList />
      <RecordNotesSection recordType="counterparty" recordId={detail.id} />

      {/**
        * TWO SECTIONS, and the split is not cosmetic.
        *
        * One Party is shared by every company the user is authorized in; the account
        * under it belongs to ONE of them. Presented as a single flat list, "Pasif"
        * read as a fact about the counterparty when it was a fact about this
        * company's relationship with it — and once fields here become editable, the
        * same flat list would leave the user unsure whether they are about to change
        * what every other company sees. So each fact now sits under the thing it is
        * actually about, and each section says whose data it is.
        */}
      <section aria-labelledby="cari-identity-heading" className={styles.block} data-section="identity">
        <h2 id="cari-identity-heading" className={styles.blockTitle}>
          {CARD.identityHeading}
        </h2>
        <p className={styles.blockNote}>{CARD.identityNote}</p>
        <dl className={styles.facts}>
          <Fact label="Cari kodu" value={detail.code} />
          <Fact label="Hukuki unvan" value={detail.legalName} />
          {detail.tradeName !== null && detail.tradeName !== detail.legalName ? (
            <Fact label="Ticari unvan" value={detail.tradeName} />
          ) : null}
          <Fact label="Tür" value={KIND_LABEL[detail.kind]} />
          {/* The GLOBAL party state. Its counterpart lives in the other section, and
              the two are never collapsed into one "Durum". */}
          <Fact
            label="Taraf durumu"
            value={detail.isActive ? 'Aktif' : 'Pasif'}
            data-party-state={detail.isActive ? 'active' : 'inactive'}
          />
        </dl>
        {/* AT-009: the party's VKN/TCKN (one per party, like the facts above), its duplicate warning in THIS
            company, and the maker-checker change. Its own read, bound to the selected company. */}
        {/* ALS-D111 + ALS-D113: the official legal name, changed by maker-checker (one person proposes, another
            approves; the name changes only on approval). Its own read, bound to the selected company. */}
        {namespace !== null && activeCompanyId !== null ? (
          <CariLegalNamePanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
            onChanged={onNamesChanged}
          />
        ) : null}
        {/* F-027 / C-02: the trade name edited in place (ALS-D97); the legal name is shown there read-only. Its own
            read, bound to the selected company. */}
        {namespace !== null && activeCompanyId !== null ? (
          <CariTradeNamePanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
            onChanged={onNamesChanged}
          />
        ) : null}
        {/* YOL-D31 (WP14): which Göymen group company this party is — the intercompany report's only definition. */}
        {namespace !== null && activeCompanyId !== null ? (
          <CariGroupCompanyLinkPanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
          />
        ) : null}
        {namespace !== null && activeCompanyId !== null ? (
          <CariTaxIdentityPanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
          />
        ) : null}
        {/* F-027 / EK-18 #76-#77: same-VKN duplicates merged into this card by the group manager's approval (no
            unmerge). Its own read, bound to the selected company. */}
        {namespace !== null && activeCompanyId !== null ? (
          <CariMergePanel
            entryGeneration={entryGeneration}
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
            onChanged={onNamesChanged}
          />
        ) : null}
        {/* F-027 / KLN-D38: the dated VKN/TCKN, legal name and e-belge status, and the succession of a NEW legal person
            (the old cari becomes passive; no balance moves here). Its own read, bound to the selected company. */}
        {namespace !== null && activeCompanyId !== null ? (
          <CariIdentityHistoryPanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
            onSucceeded={onSucceeded}
          />
        ) : null}
      </section>

      <section aria-labelledby="cari-account-heading" className={styles.block} data-section="account">
        <h2 id="cari-account-heading" className={styles.blockTitle}>
          {CARD.accountHeading}
        </h2>
        <p className={styles.blockNote}>{CARD.accountNote}</p>
        <dl className={styles.facts}>
          {/* The company is named from the shell directory, not from the record —
              the response carries an id, and inventing a name from it would be a
              guess. It heads this section because every fact below is scoped to it. */}
          <Fact
            label="Aktif şirket"
            value={activeCompany === null ? '—' : `${activeCompany.legalName} (${activeCompany.code})`}
          />
          <Fact
            label="Şirket hesabı durumu"
            value={account.isActive ? 'Aktif' : 'Pasif'}
            data-account-state={account.isActive ? 'active' : 'inactive'}
          />
          {/* Named as history and STATED when absent (ILK_DILIM §7). The record's own
              screen has room to say the second half out loud: a counterparty with no
              commercial classification is not a record someone forgot to finish. */}
          <Fact
            label={LEGACY_ROLE_HEADING}
            value={rolesText(account.roles, NO_COMMERCIAL_ROLE_DETAIL)}
            data-roles={account.roles === 0 ? 'none' : 'legacy'}
          />
          {/* KIM-D60 (Sinan 2026-12-02): the accounting program's code of this company's account is shown to everyone
              who may read the Cari card. It belongs to the account, not to the shared identity. */}
          <Fact
            label={CARD.integrationCodeLabel}
            value={account.externalIntegrationCode ?? CARD.integrationCodeAbsent}
            data-integration-code={account.externalIntegrationCode === null ? 'absent' : 'present'}
          />
          {/* KIM-D92 (Sinan 2026-12-04): the Mikro purchase (supplier) code of the same account, shown the same way. */}
          <Fact
            label={CARD.purchaseIntegrationCodeLabel}
            value={account.externalPurchaseIntegrationCode ?? CARD.integrationCodeAbsent}
            data-purchase-integration-code={account.externalPurchaseIntegrationCode === null ? 'absent' : 'present'}
          />
        </dl>
        {/* KIM-D63: draft state, the official-document gaps and, under the closed control, the activation. */}
        {activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <CariDraftActivationPanel partyId={detail.id} companyId={activeCompanyId}
            canActivate={hasCapability(shell, DRAFT_ACTIVATE_CAPABILITY)} contractContext={contractContext} />
        ) : null}
        {/* KIM-D72: set, change or clear that code — only under its own control capability, for the selected company's
            own account. */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId &&
        hasCapability(shell, INTEGRATION_CODE_CAPABILITY) ? (
          <>
            <CariIntegrationCodeEditor
              partyId={detail.id}
              companyId={activeCompanyId}
              accountVersion={account.version}
              stored={account.externalIntegrationCode}
              contractContext={contractContext}
              onChanged={onAccountChanged}
            />
            <CariIntegrationCodeEditor
              field="purchase"
              partyId={detail.id}
              companyId={activeCompanyId}
              accountVersion={account.version}
              stored={account.externalPurchaseIntegrationCode}
              contractContext={contractContext}
              onChanged={onAccountChanged}
            />
          </>
        ) : null}
        {/**
          * Offered only where the server granted the editor's own capability.
          *
          * Not decoration: without the gate the card would advertise an editor whose
          * Save the user may not be permitted to use, and a button that exists in order
          * to fail is worse than no button. The API re-authorizes the read and the basic
          * update on every request regardless — this only decides what is offered.
          */}
        {/* SAT-D57: the account's customer (price) group in the selected company. Its own side read. */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <CariCustomerGroupPanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
            canOpenGroupList={hasCapability(shell, CAPABILITY.cariPartiesList)}
          />
        ) : null}
        {/* AG-046: the account's responsible person in the selected company. Its own side read. */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <CariResponsiblePanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
          />
        ) : null}
        {/* SAT-D102: the account's e-belge status and e-Fatura scenario in the selected company. Its own side read. */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <CariEDocumentPanel
            partyId={detail.id}
            companyId={activeCompanyId}
            namespace={namespace}
            contractContext={contractContext}
          />
        ) : null}
        {/* FNS-D121: the cari IBAN list in the selected company (Confidential, its own read and manage names). */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId &&
        hasCapability(shell, PARTY_IBAN_CAPABILITY.read) ? (
          <CariPartyIbanPanel partyId={detail.id} companyId={activeCompanyId} namespace={namespace}
            canManage={hasCapability(shell, PARTY_IBAN_CAPABILITY.manage)}
            canApprove={hasCapability(shell, PARTY_IBAN_CAPABILITY.approve)}
            canSeePayments={hasCapability(shell, CAPABILITY.financeManualBankPaymentsList)} />
        ) : null}
        {/* F018 §L3: Finance's credit limit and collateral figures of this account. Read only; Finance owns them. */}
        {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId &&
        (hasCapability(shell, CAPABILITY.financeCreditLimitsList) || hasCapability(shell, CAPABILITY.financeCollateralsList)) ? (
          <CreditPanel
            partyId={detail.id}
            companyAccountId={account.id}
            companyId={activeCompanyId}
            namespace={namespace}
            canOpenCreditLimits={hasCapability(shell, CAPABILITY.financeCreditLimitsList)}
            canOpenCollaterals={hasCapability(shell, CAPABILITY.financeCollateralsList)}
            canChooseWorkingTerms={hasCapability(shell, CAPABILITY.financeCreditLimitsList)
              && (hasCapability(shell, FINANCE_CAPABILITY.creditLimitsPropose)
                || hasCapability(shell, FINANCE_CAPABILITY.creditLimitsApprove))}
          />
        ) : null}
        {canEditContact ? (
          <Link className={styles.action} to={`/cari/${encodeURIComponent(detail.id)}/bilgiler`}>
            {CARD.editContact}
          </Link>
        ) : null}
        {canOpenLedger && activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <Link className={styles.action} to={partyLedgerPath(detail.id, account.id, undefined, FINANCE_ROUTE.partyLedgerCari)}>
            {CARD.openLedger}
          </Link>
        ) : null}
        {/* Finance's own entries for this account (receipt draft, cheque / note in and out, outgoing payment), each
            offered only under its own Finance route capability and opened with this account chosen. */}
        {activeCompanyId !== null && account.companyId === activeCompanyId ? (
          <PartyFinanceActions partyId={detail.id} companyAccountId={account.id} linkClassName={styles.action} />
        ) : null}

        {/**
          * The result is the FRESH READ's, never the command's. If the read agrees with
          * what was asked, the outcome is named as asked. If it does not — a replay of a
          * deactivation the account has since been reactivated out of — the screen says a
          * past command's result was reported and states the CURRENT state, and it does
          * not claim the account left an active-only list (Dirac #250 P2-4).
          */}
        <div aria-live="polite" className={styles.srOnly} data-testid="cari-account-status-announcement">
          {saved !== null
            ? targetIsActive(saved.intent) === account.isActive
              ? STATUS.announceSaved[saved.intent]
              : STATUS.currentStateNote(account.isActive)
            : ''}
        </div>

        {saved !== null ? (
          <div
            role="status"
            className={styles.saved}
            data-state="account-status-saved"
            data-intent={saved.intent}
            data-agrees={targetIsActive(saved.intent) === account.isActive ? 'yes' : 'no'}
          >
            {targetIsActive(saved.intent) === account.isActive ? (
              <>
                <p className={styles.savedTitle}>{STATUS.savedTitle[saved.intent]}</p>
                <p>{STATUS.savedDetail}</p>
                {saved.replayed ? <p data-state="replayed">{STATUS.savedReplayed}</p> : null}
              </>
            ) : saved.replayed ? (
              // The server SAID it was a replay: a past command's stored result.
              <>
                <p className={styles.savedTitle}>{STATUS.savedSupersededTitle}</p>
                <p>{STATUS.savedSupersededDetail}</p>
                <p data-state="current-state">{STATUS.currentStateNote(account.isActive)}</p>
              </>
            ) : (
              // A normal, applied 204 whose fresh read already shows a different state:
              // the record moved after this command. Not a replay, and not called one.
              <>
                <p className={styles.savedTitle}>{STATUS.savedThenChangedTitle}</p>
                <p>{STATUS.savedThenChangedDetail}</p>
                <p data-state="current-state">{STATUS.currentStateNote(account.isActive)}</p>
              </>
            )}
            {!account.isActive ? <p>{STATUS.savedListNote}</p> : null}
          </div>
        ) : null}

        {pendingAdopt !== null ? (
          // Applied, and the fresh read has not landed: the values above are the OLD read's.
          <div role="status" className={styles.saved} data-state="read-pending">
            <p className={styles.recovery}>{STATUS.readPending}</p>
            <p>
              <button type="button" className={styles.action} onClick={() => void query.refetch()}>
                {STATUS.readAgain}
              </button>
            </p>
          </div>
        ) : null}

        {/**
          * The status action, offered only under its OWN control capability. Not the
          * detail grant and not the contact editor's: the API re-authorizes
          * `counterparty.accounts.status.update` on every request, and a button that
          * exists in order to be refused is worse than no button.
          */}
        {canChangeStatus ? (
          <AccountStatusControl
            flow={flow}
            detail={detail}
            companyLabel={activeCompany === null ? '—' : `${activeCompany.legalName} (${activeCompany.code})`}
            onReadAgain={() => void query.refetch()}
            triggerRef={statusTriggerRef}
            summaryRef={statusSummaryRef}
            unresolvedRef={statusUnresolvedRef}
          />
        ) : null}
      </section>

      {/**
        * ALC-S13: the Cari 360 tabs, each its owner module's answer for this account in the
        * active company. Offered only for the account read for that company, and only with at
        * least one owner capability; no tab reads anything until it is opened.
        */}
      {namespace !== null && activeCompanyId !== null && account.companyId === activeCompanyId &&
      (hasCapability(shell, CAPABILITY.salesReportsView) || hasCapability(shell, CAPABILITY.purchasingOrdersList) ||
        hasCapability(shell, CAPABILITY.financePartyLedgerCari)) ? (
        <Cari360Tabs
          partyId={detail.id}
          companyAccountId={account.id}
          companyId={activeCompanyId}
          namespace={namespace}
          canViewSales={hasCapability(shell, CAPABILITY.salesReportsView)}
          canListPurchaseOrders={hasCapability(shell, CAPABILITY.purchasingOrdersList)}
          canOpenPurchaseOrder={hasCapability(shell, CAPABILITY.purchasingOrdersDetail)}
          canViewFinance={hasCapability(shell, CAPABILITY.financePartyLedgerCari)}
        />
      ) : null}

      {/**
        * AT-065: this card's documents in the active company. The vault answers the list only
        * under its own read name and this card's read; a 403/404 renders nothing. Keyed to the
        * same context and entry as the card, so another company's list is never shown here.
        */}
      {namespace !== null && activeCompanyId !== null ? (
        <DocumentsPanel
          ownerKind={OWNER_KIND.counterpartyParty}
          ownerId={detail.id}
          companyId={activeCompanyId}
          namespace={namespace}
          entryGeneration={entryGeneration}
        />
      ) : null}

      {/**
        * Offered only where the actor can see more than one company: with one, the panel
        * could only ever repeat the section above. Closed until asked for, so opening the
        * card still sends exactly one read, bound to the active company.
        */}
      {directory.length > 1 && namespace !== null && activeCompanyId !== null ? (
        <CariCompanyRelationships
          partyId={detail.id}
          namespace={namespace}
          entryGeneration={entryGeneration}
          activeCompanyId={activeCompanyId}
          directory={directory}
        />
      ) : null}
    </section>
  )
}

function BackToList() {
  // GUARDED for the same reason as CariBackLink, and it is a SECOND site reaching the same route
  // from a different file — which is why the slice enumerated every navigation into a Cari route
  // instead of fixing the one that was noticed. C-03 is published ahead of C-01, so without this
  // the card would offer a return to a route the shell has not mounted.
  const shell = useShellState()
  if (!hasCapability(shell, CAPABILITY.cariPartiesList)) return null
  return (
    // A distinct accessible name on purpose. The nav already has a link called
    // "Cari Kartlar"; two links with the same name on one page are ambiguous to
    // anyone cycling through links rather than looking at where they sit.
    <Link className={styles.back} to="/cari">
      ← Cari Kartlar listesine dön
    </Link>
  )
}

function Fact({
  label,
  value,
  ...rest
}: {
  readonly label: string
  readonly value: string
} & Record<string, unknown>) {
  return (
    <div className={styles.fact}>
      <dt>{label}</dt>
      <dd {...rest}>{value}</dd>
    </div>
  )
}
