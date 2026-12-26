/**
 * S-04 Sipariş 360 — the draft as `GET /api/v1/sales/drafts/{id}` describes it (#257), with the
 * SALES-A1 internal approval axis (DEC-SAL-001/002; Business 5737989917).
 *
 * Only what the detail carries:
 *  - the lifecycle state (Draft), the internal approval state, the commercial revision
 *    (`Rev.0`) and the concurrency version are FOUR separate facts, never merged;
 *  - the approval facts (who submitted / decided, when, the reason) are shown as stored,
 *    "not yet" when null — never derived, never defaulted;
 *  - a null is shown as unknown, never as zero, cash, today or "none";
 *  - "unplanned" is the quantity not yet placed on a dated slice;
 *  - the linked effects are read from their owners, never assumed (`SalesDraftLinkedEffects`): the
 *    active physical allocations per line from Inventory's server truth when the shell publishes that
 *    capability, and the loading effect named as not yet readable from Sales — never a default 0.
 *
 * Commands: "Onaya gönder" follows the create capability (whoever may create may submit);
 * "Onayla" / "Reddet" follow the `sales.orders.approve` control the shell publishes only to an
 * actor holding the approve permission beside the read. The shell decides the buttons; the API
 * measures the grant afresh on every send. Each command is one idempotent attempt (the same rules
 * as the create: one key per snapshot, an unknown outcome keeps its key, a retry resends the same
 * snapshot). After a recorded transition the detail is re-read — the answer is the server's.
 *
 * SALES-A2a — the "Teslimat" block: the stored delivery address / contact references (ids + the owner's
 * versions) are shown with the Cari owner's CURRENT texts, read afresh through the contact-information
 * reference; the currency id with its code from the currencies reference for the business date. A
 * reference the owner no longer lists says so beside the id; a read that fails names its reason; nothing
 * is guessed and no read hides the draft. The reference reads are bound to `sales.drafts.create` on the
 * server, so an actor without that grant is told the names cannot be read, and nothing is asked.
 *
 * AT-024 — "Teslimat durumu": per line the shipped / delivered / remaining quantity as the server reads it from
 * Logistics' recorded deliveries, afresh on every open (a delivery recorded there shows on the next open). Mounted for
 * an order that is or was approved (approved now, or a revision above Rev.0): Logistics serves only approved lines, so
 * a never-approved draft has nothing delivered. Facts only — no tolerance, completion or warning (OPEN-004 is open).
 *
 * SAT-D8 / UI-70a — "Müşteri iadeleri" in the same "Gerçekleşme / İrsaliye" tab: per line the APPROVED customer-return total
 * the server reads from Logistics (API-10). A physical return is the reverse leg of the shipment, and returns have no menu
 * of their own (DEC-SAL-007); the return INVOICE (API-40 / UI-70b) belongs to "Faturalar". Mounted like the delivery
 * status (an order that is or was approved); an unreadable answer shows no quantity, never a zero.
 *
 * An approved order may consume Inventory's existing physical-allocation surface when the shell
 * publishes its write capability. Inventory remains the owner: create/release and every reopen are
 * read from its server truth; this page creates no stock movement or local allocation projection.
 *
 * DEC-SAL-005 / AT-007 — "Sipariş iptali": behind the `sales.orders.cancel` control, an approved order's impact preview is
 * read from the owners and the order is cancelled with a reason only when nothing blocks it (`SalesDraftCancellation`). A
 * cancelled order reads "İptal edildi" beside its unchanged approval facts, shows its recorded cancellation, and offers no
 * other command (no schedule, price, allocation or approval action).
 *
 * SALES-CARI-OPTIN — the "Cari" fact is the record-bound party display of the opt-in read contract (#626): the Cari code
 * and name published for THIS draft's party, linked to the Cari card only with that card's own capability.
 */

import { CertificateRequestText } from '../ui/CertificateRequest'
import { CERTIFICATE_REQUEST_LABEL } from '../ui/certificateRequest'
import { useContext, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useParams, useSearchParams } from 'react-router'
import { RecordNotesSection } from '../work/RecordNotesSection'
import { fetchDraftDetail, sendDraftCommand } from './api'
import { orderUnitCodes } from './unitNames'
import { UnitName } from './UnitName'
import {
  APPROVAL_STATE,
  CANCELLED_STATE,
  CLOSED_STATE,
  isTerminalState,
  OWNER_REFERENCE_FIELDS,
  REV_0,
  type ContactInformationOptions,
  type DraftDetail,
  type DraftDetailWithParty,
  type DraftLine,
  type DraftMutation,
  type DraftStateCommand,
  type DraftStateCommandRequest,
  type OwnerReference,
  type UserDisplay,
  userDisplayFor,
} from './contract'
import { unplannedQuantity } from './deliveryPlan'
import { contactLabel, formatBusinessDate, formatInstant } from './format'
import {
  SalesContactInformationSourceContext,
  SalesCurrencySourceContext,
  type ContactInformationReadState,
} from './referenceSource'
import {
  abandon,
  applyOutcome,
  beginSend,
  decideSubmit,
  generateOrderAttemptKey,
  isOutcomeStillUnknown,
  liveSnapshot,
  orderAttemptBinding,
  type OrderAttemptSnapshot,
  type OrderAttemptState,
} from './orderAttempt'
import {
  SALES_CAPABILITY,
  SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY,
  SALES_INVOICE_WRITE_CAPABILITY,
  SALES_QUANTITY_WRITE_CAPABILITY,
  SALES_ROUTE,
  salesPriceControlPath,
  ORDER_LABEL_PARAM,
  carriedLabelCode,
} from './capabilities'
import { PRICE_CONTROL_TEXT } from './priceControlText'
import { APPROVAL_STATE_TEXT, COMMERCIAL_STAGE_TEXT, KILOGRAM_PRICE_TEXT, ORDER_DETAIL_TEXT as T, ORDER_DRAFT_TEXT, ORDER_TABS_TEXT, problemCodeText } from './salesText'
import { SALES_PROBLEM_CODE, currentRevisionRejection } from './contract'
import { classifyOutcome } from '../shell/uiState'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability, type ShellState } from '../shell/shellState'
import { StateBlock } from '../shell/StateBlock'
import { INVENTORY_FUTURE_ALLOCATION_READ_CAPABILITY, inventoryFutureAllocationPath } from '../inventory/capabilities'
import { FUTURE_ALLOCATION_TEXT } from '../inventory/futureAllocationText'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { SalesDraftCommercialRevisionForm } from './SalesDraftCommercialRevisionForm'
import { SalesDraftLinePricing } from './SalesDraftLinePricing'
import { SalesOrderKilogramPrices } from './SalesKilogramPrices'
import { SalesDraftPriceFloorApproval } from './SalesDraftPriceFloorApproval'
import { SalesDraftRevisionHistory } from './SalesDraftRevisionHistory'
import { SalesDraftQuantityRevisionForm } from './SalesDraftQuantityRevisionForm'
import { SalesDraftLineRevisionForm } from './SalesDraftLineRevisionForm'
import { SalesDraftHeaderRevisionForm } from './SalesDraftHeaderRevisionForm'
import { SalesDraftAllocationPanel } from './SalesDraftAllocationPanel'
import { SalesDraftSourcePlan } from './SalesDraftSourcePlan'
import { SalesDraftDeliveryScheduleForm } from './SalesDraftDeliveryScheduleForm'
import { SalesDraftDeliveryScheduleHistory } from './SalesDraftDeliveryScheduleHistory'
import { SalesDraftDeliveryProgress } from './SalesDraftDeliveryProgress'
import { SalesShipmentRequestsPanel } from './SalesShipmentRequestsPanel'
import { showsShipmentRequests } from './salesShipmentRequest'
import { SalesDraftCustomerReturns } from './SalesDraftCustomerReturns'
import { SalesOrderStatusAxes } from './SalesOrderStatusAxes'
import { customerAcceptedFallback, previousRevision } from './orderStatus'
import { SalesOrderTotalsCard } from './SalesOrderTotalsCard'
import { LineUnitColumns } from './LineUnitColumns'
import { SalesOrderTaxCard } from './SalesOrderTaxCard'
import { SalesSubcontractTaxRevision } from './SalesSubcontractTaxRevision'
import { SalesOrderRiskCard } from './SalesOrderRiskCard'
import { SalesOrderRiskExceptions } from './SalesOrderRiskExceptions'
import { SalesOrderHeaderSummary } from './SalesOrderHeaderSummary'
import { SalesDraftRemainderChangePanel } from './SalesDraftRemainderChangePanel'
import { SalesDraftCancellation } from './SalesDraftCancellation'
import { SalesDraftForceClose } from './SalesDraftForceClose'
import { SalesDraftUserClose } from './SalesDraftUserClose'
import { SalesDraftCashConversion } from './SalesDraftCashConversion'
import { SalesDraftLinkedEffects, SalesDraftLinkedEffectsUnbound } from './SalesDraftLinkedEffects'
import { INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY } from '../inventory/capabilities'
import { SalesPartyDisplay } from './SalesDraftListPage'
import { CAPABILITY } from '../shell/capabilities'
import { Button } from '../ui/Button'
import { StatusIndicator, type StatusTone } from '../ui/StatusIndicator'
import { ORDER_TAB, parseOrderTab, type OrderTab } from './orderTabs'
import { SalesOrderTabs } from './SalesOrderTabs'
import { SalesOrderDocumentsWorkspace } from './SalesOrderDocumentsWorkspace'
import { SalesOrderInvoices } from './SalesInvoiceFinalization'
import { SubcontractInvoiceCreate } from './SubcontractInvoiceCreate'
import { SubcontractInvoiceLifecycle } from './SubcontractInvoiceLifecycle'
import { SalesOrderSignedApprovals } from './SalesOrderSignedApprovals'
import { SalesOrderPdfAction } from './SalesOrderPdfAction'
import { CopyDocumentNumber } from './CopyDocumentNumber'
import styles from './SalesDraftDetailPage.module.css'
import { KilogramsPerUnitConflictWarning } from './KilogramsPerUnitConflictWarning'

const orUnknown = (value: string | null) => value ?? T.unknown

/**
 * MOD-08: a person the record names by id, shown by the Identity directory's name when the read carries one (a former
 * member is marked as such); otherwise the raw id as before. Never a name invented on the screen.
 */
function ActorName({ displays, actorId }: { readonly displays: readonly UserDisplay[]; readonly actorId: string | null }) {
  if (actorId === null) return <>{T.approval.notYet}</>
  const person = userDisplayFor(displays, actorId)
  if (person === null) return <>{actorId}</>
  return (
    <span title={actorId}>
      {person.displayName}
      {person.isActiveInCompany ? null : ` (${T.approval.formerMember})`}
    </span>
  )
}

/** The search parameter that keeps the open S-04 tab (Master §7.2 locked tabs). */
const TAB_PARAM = 'sekme'

function approvalTone(state: DraftDetail['draft']['approvalState'], cancelled: boolean): StatusTone {
  if (cancelled) return 'neutral'
  if (state === APPROVAL_STATE.approved) return 'success'
  if (state === APPROVAL_STATE.pendingApproval) return 'warning'
  if (state === APPROVAL_STATE.rejected) return 'danger'
  return 'neutral'
}

export function SalesDraftDetailPage() {
  const shell = useShellState()
  const { draftId } = useParams()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  const companyId = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const boundary = useAuthBoundary()
  const queryClient = useQueryClient()
  const [searchParams, setSearchParams] = useSearchParams()
  const activeTab = parseOrderTab(searchParams.get(TAB_PARAM))
  // KLN-D117: a label code carried from a stock row ("Satışa tahsis et") prefills the allocation label search.
  const carriedLabel = carriedLabelCode(searchParams.get(ORDER_LABEL_PARAM))
  const changeTab = (tab: OrderTab) =>
    setSearchParams(
      (current) => {
        const next = new URLSearchParams(current)
        if (tab === ORDER_TAB.lines) next.delete(TAB_PARAM)
        else next.set(TAB_PARAM, tab)
        return next
      },
      { replace: true },
    )

  const queryKey = [namespace ?? 'no-context', shell.routeEntryGeneration, 'sales-draft', draftId ?? '']
  const query = useQuery({
    queryKey,
    enabled: namespace !== null && companyId !== null && (draftId ?? '').length > 0,
    queryFn: async ({ signal }) => {
      const snapshot = boundary.capture()
      const outcome = await fetchDraftDetail(draftId as string, companyId as string, signal)
      if (outcome.type === 'http') boundary.report(outcome.status, snapshot)
      return outcome
    },
  })

  const backLink = hasCapability(shell, SALES_CAPABILITY.draftsList) ? (
    <Link className={styles.backLink} to={SALES_ROUTE.list}>
      ← {T.backToList}
    </Link>
  ) : null

  const outcome = query.data
  if (outcome === undefined || outcome.type !== 'ok-single') {
    return (
      <section className={styles.page} aria-label={T.pageLabel}>
        {backLink}
        <StateBlock
          state={outcome === undefined ? { kind: 'initial-loading' } : classifyOutcome(outcome)}
          subject={T.stateSubject}
          onRetry={() => void query.refetch()}
        />
      </section>
    )
  }
  return (
    <>
    <DraftView
      detail={outcome.data}
      canOpenParty={hasCapability(shell, CAPABILITY.cariPartiesDetail)}
      canOpenFutureAllocations={hasCapability(shell, INVENTORY_FUTURE_ALLOCATION_READ_CAPABILITY)}
      backLink={
        <>
          {backLink}
          {/* UI-50 S-05: the read-only price/discount/margin/risk comparison of this draft, under this screen's own id. */}
          <Link className={styles.backLink} to={salesPriceControlPath(outcome.data.draft.id)} data-testid="sales-open-price-control">
            {PRICE_CONTROL_TEXT.openControl}
          </Link>
        </>
      }
      activeTab={activeTab}
      onTabChange={changeTab}
      pdfAction={
        companyId !== null && outcome.data.draft.companyId === companyId ? (
          <><SalesOrderPdfAction
            securityBinding={JSON.stringify(boundary.capture())}
            key={`pdf:${namespace ?? ''}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            draftId={outcome.data.draft.id}
            companyId={companyId}
            documentNo={outcome.data.draft.documentNo}
          /><SalesOrderPdfAction variant="contract"
            securityBinding={JSON.stringify(boundary.capture())}
            draftId={outcome.data.draft.id} companyId={companyId} documentNo={outcome.data.draft.documentNo}
          /></>
        ) : null
      }
      invoices={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <>
            <SalesOrderInvoices
              key={`invoices:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              draftId={outcome.data.draft.id}
              companyId={companyId}
              namespace={namespace}
              entryGeneration={shell.routeEntryGeneration}
            />
            {/* F2: a subcontract service order is invoiced from its delivery weighing (the server decides readiness). */}
            {outcome.data.draft.subcontractService === true && hasCapability(shell, SALES_INVOICE_WRITE_CAPABILITY) ? (
              <SubcontractInvoiceCreate
                key={`subcontract-invoice:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
                salesOrderId={outcome.data.draft.id}
              />
            ) : null}
            {outcome.data.draft.subcontractService === true && !hasCapability(shell, SALES_INVOICE_WRITE_CAPABILITY)
              && hasCapability(shell, SALES_CAPABILITY.invoiceCandidatesList) ? (
                <SubcontractInvoiceLifecycle
                  key={`subcontract-read:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
                  salesOrderId={outcome.data.draft.id}
                />
              ) : null}
          </>
        ) : null
      }
      documents={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <><SalesOrderSignedApprovals orderId={outcome.data.draft.id} companyId={companyId} namespace={namespace}
            entryGeneration={shell.routeEntryGeneration} onRecorded={() => void queryClient.invalidateQueries({ queryKey })} />
          <SalesOrderDocumentsWorkspace
            key={`documents:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            orderId={outcome.data.draft.id}
            orderDocumentNo={outcome.data.draft.documentNo}
            party={outcome.data.partyDisplay}
            canReadCustomer={hasCapability(shell, CAPABILITY.cariPartiesDetail)}
            companyId={companyId}
            namespace={namespace}
            entryGeneration={shell.routeEntryGeneration}
          /></>
        ) : null
      }
      statusAxes={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <SalesOrderStatusAxes
            key={`status:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            detail={outcome.data}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
          />
        ) : null
      }
      totals={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <>
            <SalesOrderTotalsCard
              key={`totals:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              detail={outcome.data}
            />
            {/* MOD-03 → Sales: the buyer tax and the lines' tax snapshots, beside the totals they feed. */}
            <SalesOrderTaxCard
              key={`tax:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              detail={outcome.data}
            />
            <SalesSubcontractTaxRevision detail={outcome.data} onRecorded={() => void queryClient.invalidateQueries({ queryKey })} />
          </>
        ) : null
      }
      risk={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <>
            <SalesOrderRiskCard
              key={`risk:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              detail={outcome.data}
            />
            <SalesOrderRiskExceptions
              key={`risk-exceptions:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              detail={outcome.data}
            />
          </>
        ) : null
      }
      headerSummary={
        companyId !== null && outcome.data.draft.companyId === companyId ? (
          <SalesOrderHeaderSummary detail={outcome.data} companyId={companyId} />
        ) : null
      }
      delivery={companyId === null ? null : <DeliveryBlock shell={shell} detail={outcome.data} companyId={companyId} />}
      revisionHistory={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <SalesDraftRevisionHistory
            key={`history:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            draftId={outcome.data.draft.id}
            draftVersion={outcome.data.draft.version}
            currentLines={outcome.data.lines}
          />
        ) : null
      }
      quantityRevision={
        companyId === null ? null : (
          <>
            <SalesDraftQuantityRevisionForm
              key={`quantity:${namespace ?? ''}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
            {/* SAT-D167 (EK24): the line revision (add / remove / product change) beside the quantity revision. */}
            <SalesDraftLineRevisionForm
              key={`lines:${namespace ?? ''}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
            {/* API-04: the header revision beside the quantity revision (its own control). */}
            <SalesDraftHeaderRevisionForm
              key={`header:${namespace ?? ''}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
          </>
        )
      }
      deliverySchedule={
        companyId === null ? null : (
          <SalesDraftDeliveryScheduleForm
            key={`schedule:${namespace ?? ''}:${outcome.data.draft.id}`}
            shell={shell}
            detail={outcome.data}
            companyId={companyId}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
          />
        )
      }
      deliveryScheduleHistory={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <SalesDraftDeliveryScheduleHistory
            key={`schedule-history:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            draftId={outcome.data.draft.id}
            draftVersion={outcome.data.draft.version}
          />
        ) : null
      }
      deliveryProgress={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId
          && (outcome.data.draft.approvalState === APPROVAL_STATE.approved || outcome.data.draft.revision !== REV_0) ? (
          <>
            <SalesDraftDeliveryProgress
              key={`delivery-progress:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              detail={outcome.data}
            />
            {/* AG-109 (DEC-SAL-003): the versioned shipment requests of the approved order's lines; a request never moves stock. */}
            {showsShipmentRequests(outcome.data.draft) ? (
              <SalesShipmentRequestsPanel
                key={`shipment-requests:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
                detail={outcome.data}
              />
            ) : null}
          </>
        ) : null
      }
      customerReturns={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId
          && (outcome.data.draft.approvalState === APPROVAL_STATE.approved || outcome.data.draft.revision !== REV_0) ? (
          <SalesDraftCustomerReturns
            key={`customer-returns:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            detail={outcome.data}
          />
        ) : null
      }
      remainderChanges={
        namespace === null || companyId === null || shell.activeContext === null ? null : (
          <SalesDraftRemainderChangePanel
            key={`remainder:${namespace ?? ''}:${outcome.data.draft.id}`}
            detail={outcome.data}
            companyId={companyId}
            namespace={namespace}
            actorId={shell.activeContext.userId}
            routeEntryGeneration={shell.routeEntryGeneration}
            attemptBinding={orderAttemptBinding(shell, `sales-order-remainder:${outcome.data.draft.id}`)!}
            canRequest={hasCapability(shell, SALES_QUANTITY_WRITE_CAPABILITY)}
            canDecide={hasCapability(shell, SALES_CAPABILITY.ordersApprove)}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            userDisplays={outcome.data.userDisplays}
          />
        )
      }
      linkedEffects={
        namespace !== null && companyId !== null && outcome.data.draft.companyId === companyId ? (
          <SalesDraftLinkedEffects
            key={`effects:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            allocationReadable={hasCapability(shell, INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY)}
            companyId={companyId}
            namespace={namespace}
            routeEntryGeneration={shell.routeEntryGeneration}
            salesOrderId={outcome.data.draft.id}
            draftVersion={outcome.data.draft.version}
            lines={outcome.data.lines}
            revised={outcome.data.draft.revision !== REV_0}
          />
        ) : null
      }
      allocations={
        namespace !== null && companyId !== null ? (
          <SalesDraftAllocationPanel
            actorId={shell.activeContext?.userId ?? null}
            enabled={outcome.data.draft.approvalState === APPROVAL_STATE.approved
              && !isTerminalState(outcome.data.draft.state)
              && hasCapability(shell, INVENTORY_PHYSICAL_ALLOCATION_WRITE_CAPABILITY)}
            canOpenLabelHistory={hasCapability(shell, CAPABILITY.inventoryStockPositionsList)}
            companyId={companyId}
            namespace={namespace}
            routeEntryGeneration={shell.routeEntryGeneration}
            salesOrderId={outcome.data.draft.id}
            lines={outcome.data.lines}
            initialLabelQuery={carriedLabel ?? undefined}
          />
        ) : null
      }
      sourcePlan={
        namespace !== null && companyId !== null && shell.activeContext !== null && outcome.data.draft.companyId === companyId ? (
          <SalesDraftSourcePlan
            key={`source-plan:${namespace}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            shell={shell}
            detail={outcome.data}
            companyId={companyId}
            namespace={namespace}
            routeEntryGeneration={shell.routeEntryGeneration}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            userDisplays={outcome.data.userDisplays}
          />
        ) : null
      }
      commands={
        companyId === null ? null : (
          <ApprovalCommands
            key={`${namespace ?? ''}:${outcome.data.draft.id}`}
            shell={shell}
            detail={outcome.data}
            companyId={companyId}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
          />
        )
      }
      cancellation={
        companyId === null ? null : (
          <SalesDraftCancellation
            key={`cancellation:${namespace ?? ''}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            shell={shell}
            detail={outcome.data}
            companyId={companyId}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
          />
        )
      }
      userClose={
        companyId === null ? null : (
          <>
            <SalesDraftUserClose
              key={`user-close:${namespace ?? ''}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
            {/* SAT-D538: the conversion to cash, beside the user closure (its own control and record). */}
            <SalesDraftCashConversion
              key={`cash-conversion:${namespace ?? ''}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
          </>
        )
      }
      forceClose={
        companyId === null ? null : (
          <SalesDraftForceClose
            key={`force-close:${namespace ?? ''}:${shell.routeEntryGeneration}:${outcome.data.draft.id}`}
            shell={shell}
            detail={outcome.data}
            companyId={companyId}
            onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
          />
        )
      }
      commercialActions={
        companyId === null ? null : (
          <>
            {/* AT-018 / AT-021: the reference list price, the adjustments and the server's net, for a caller who may see prices. */}
            <SalesDraftLinePricing shell={shell} detail={outcome.data} companyId={companyId} />
            {/* SAT-D436 (AK-5): the kg prices and the realization, for a caller who may see prices. */}
            <SalesOrderKilogramPrices shell={shell} detail={outcome.data} companyId={companyId} />
            <SalesDraftPriceFloorApproval
              key={`floor:${namespace ?? ''}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
            <SalesDraftCommercialRevisionForm
              key={`price:${namespace ?? ''}:${outcome.data.draft.id}`}
              shell={shell}
              detail={outcome.data}
              companyId={companyId}
              onRecorded={() => void queryClient.invalidateQueries({ queryKey })}
            />
          </>
        )
      }
    />
      {/* W1-C: notes on this draft; the server answers readability, write permission and mentions. */}
      {companyId !== null && outcome.data.draft.companyId === companyId ? (
        <RecordNotesSection recordType="sales-order-draft" recordId={outcome.data.draft.id} />
      ) : null}
    </>
  )
}

export function DraftView({
  detail,
  canOpenParty,
  canOpenFutureAllocations = false,
  backLink,
  commands = null,
  statusAxes = null,
  totals = null,
  risk = null,
  headerSummary = null,
  delivery = null,
  commercialActions = null,
  revisionHistory = null,
  quantityRevision = null,
  allocations = null,
  sourcePlan = null,
  deliverySchedule = null,
  deliveryScheduleHistory = null,
  deliveryProgress = null,
  customerReturns = null,
  remainderChanges = null,
  linkedEffects = null,
  cancellation = null,
  forceClose = null,
  userClose = null,
  documents = null,
  invoices = null,
  pdfAction = null,
  activeTab,
  onTabChange,
}: {
  readonly detail: DraftDetailWithParty
  /** The shell publishes the Cari card's own detail capability: only then is the party a link. */
  readonly canOpenParty: boolean
  /** Inventory owns this route and publishes its read capability independently of Sales write rights. */
  readonly canOpenFutureAllocations?: boolean
  readonly backLink: React.ReactNode
  readonly commands?: React.ReactNode
  /**
   * DEC-SAL-001 / API-08 / UI-15: the seven status axes card (null: not mounted — no single company bound). The UI-15 totals
   * card (API-03) is mounted beside it (`totals`), then the customer risk card (API-06, `risk`).
   */
  readonly statusAxes?: React.ReactNode
  /** API-03 / UI-15: the order totals card (null: not mounted — no single company bound). Every amount is the server's. */
  readonly totals?: React.ReactNode
  /** MOD-01 / API-06 / UI-15: the customer risk card (null: not mounted — no single company bound). Every figure is the server's. */
  readonly risk?: React.ReactNode
  /** API-04: the read-only due terms and sales owner facts (`dt`/`dd` pairs); null when no single company is bound. */
  readonly headerSummary?: React.ReactNode
  /** SALES-A2a: the "Teslimat" block (the owner's texts for the stored references); null when no company is bound. */
  readonly delivery?: React.ReactNode
  readonly commercialActions?: React.ReactNode
  readonly revisionHistory?: React.ReactNode
  /** DEC-SAL-002: "Revizyon oluştur" — the quantity revision control, under the lines. */
  readonly quantityRevision?: React.ReactNode
  readonly allocations?: React.ReactNode
  /** API-11 (SAT-D251..SAT-D255): the order's source plan, under the allocations (null: not mounted). */
  readonly sourcePlan?: React.ReactNode
  /** DEC-SAL-003: the planner's delivery-date control (shell-gated) and the schedule history. */
  readonly deliverySchedule?: React.ReactNode
  readonly deliveryScheduleHistory?: React.ReactNode
  /** AT-024: delivered / remaining per line from Logistics' recorded deliveries (null: not mounted). */
  readonly deliveryProgress?: React.ReactNode
  /**
   * SAT-D8 / UI-70a: the approved customer returns per line (API-10, Logistics-owned), on the order — no separate menu
   * (null: not mounted).
   */
  readonly customerReturns?: React.ReactNode
  /** AT-024: approved cancel/revise requests for a partly delivered line and their immutable decisions. */
  readonly remainderChanges?: React.ReactNode
  /** The owners' linked effects; without a bound company nothing is read and no number is shown. */
  readonly linkedEffects?: React.ReactNode
  /** DEC-SAL-005 / AT-007: the impact preview and cancel control, or the recorded cancellation of a cancelled order. */
  readonly cancellation?: React.ReactNode
  /** No 30 / SAT-D12: the force-close preview and command, or the recorded closure of a closed order. */
  readonly forceClose?: React.ReactNode
  /** SAT-D32 / E-12: "Siparişi kapat" — usable only when the server says the order is ready, otherwise passive with what is missing. */
  readonly userClose?: React.ReactNode
  /**
   * UI-11 / UI-71 (S-11): the "Sözleşme / Belgeler" workspace — the order's and the customer's Document Vault panels and
   * their timeline; null when no single company is bound.
   */
  readonly documents?: React.ReactNode
  /** API-09 / API-36: the order's sales invoices and their finalization state; null when no single company is bound. */
  readonly invoices?: React.ReactNode
  /** MOD-07: "PDF indir" — the server-rendered order PDF; null when no single company is bound. */
  readonly pdfAction?: React.ReactNode
  /** The open tab; when omitted the view keeps its own (an isolated render has no router). */
  readonly activeTab?: OrderTab
  readonly onTabChange?: (tab: OrderTab) => void
}) {
  const { draft, approval, customerAcceptance } = detail
  // SAT-D115: the customer's rejection of the current revision, and the revision the order continues on.
  const currentRejection = currentRevisionRejection(detail)
  const acceptedFallback = customerAcceptedFallback(detail)
  const unitCodes = useMemo(() => orderUnitCodes(detail), [detail])
  const [ownTab, setOwnTab] = useState<OrderTab>(ORDER_TAB.lines)
  const tab = activeTab ?? ownTab
  const setTab = onTabChange ?? setOwnTab
  // The vault is asked only once its tab has been opened; afterwards the panel stays mounted like the others.
  const [documentsOpened, setDocumentsOpened] = useState(tab === ORDER_TAB.documents)
  if (tab === ORDER_TAB.documents && !documentsOpened) setDocumentsOpened(true)
  const [invoicesOpened, setInvoicesOpened] = useState(tab === ORDER_TAB.invoices)
  if (tab === ORDER_TAB.invoices && !invoicesOpened) setInvoicesOpened(true)
  const everApproved = draft.approvalState === APPROVAL_STATE.approved || draft.revision !== REV_0
  const withdrawn = draft.approvalState === APPROVAL_STATE.withdrawn
  const cancelled = draft.state === CANCELLED_STATE
  const closed = draft.state === CLOSED_STATE
  // SAT-D103: above Rev.0 the previous revision is the last approved one (a revision is archived only from Approved).
  const lastApproved = previousRevision(draft.revision)
  const lifecycleText = cancelled ? T.stateCancelled : closed ? T.stateClosed : T.stateDraft
  return (
    <article className={styles.page} aria-labelledby="sales-detail-heading">
      {backLink}
      <header className={styles.header} data-testid="sales-order-summary">
        <div>
          <div className={styles.titleRow}>
            <h1 id="sales-detail-heading" className={styles.title}>
              {draft.documentNo}
            </h1>
            <CopyDocumentNumber documentNo={draft.documentNo} />
          </div>
          <p className={styles.muted}>{T.referenceNote}</p>
        </div>
        <div className={styles.headerAside}>
          <StatusIndicator tone={approvalTone(draft.approvalState, cancelled || closed)} className={styles.badge}>
            <span data-testid="sales-draft-state">
              {lifecycleText} · {APPROVAL_STATE_TEXT[draft.approvalState]}
            </span>
          </StatusIndicator>
          {draft.subcontractService === true ? (
            // SAT-D175 (EK25): an incoming subcontract service ("fason hizmet") order — a normal order otherwise, so neutral.
            <StatusIndicator tone="neutral" className={styles.badge}>
              <span data-testid="sales-draft-subcontract">{ORDER_DRAFT_TEXT.subcontract.summary}</span>
            </StatusIndicator>
          ) : null}
          {draft.legacyOrderNo === undefined ? null : (
            // YOL-D259 (A8): an order carried over from the old system shows its old order number.
            <StatusIndicator tone="neutral" className={styles.badge}>
              <span data-testid="sales-draft-legacy-order-no">{ORDER_DRAFT_TEXT.field.legacyOrderNoShown}: {draft.legacyOrderNo}</span>
            </StatusIndicator>
          )}
          {pdfAction}
        </div>
      </header>

      <dl className={`${styles.facts} ${styles.summaryFacts}`} data-testid="sales-order-status-facts">
        <div>
          <dt>{T.commercialStage}</dt>
          <dd data-testid="sales-draft-commercial-stage">{COMMERCIAL_STAGE_TEXT[draft.commercialStage]}</dd>
        </div>
        <div>
          <dt>{T.state}</dt>
          <dd data-testid="sales-draft-lifecycle-state">{lifecycleText}</dd>
        </div>
        <div>
          <dt>{T.approval.state}</dt>
          <dd data-testid="sales-draft-approval-state">{APPROVAL_STATE_TEXT[draft.approvalState]}</dd>
        </div>
        <div>
          <dt>{T.revision}</dt>
          <dd data-testid="sales-draft-revision">{draft.revision}</dd>
        </div>
        <div>
          <dt>{T.version}</dt>
          <dd data-testid="sales-draft-version">{draft.version}</dd>
        </div>
        <div>
          <dt>{T.businessDate}</dt>
          <dd>{formatBusinessDate(draft.businessDate)}</dd>
        </div>
        <div>
          <dt>{T.createdAt}</dt>
          <dd>{formatInstant(draft.createdAtUtc)}</dd>
        </div>
        <div className={styles.partyFact}>
          <dt>{T.party}</dt>
          <dd data-testid="sales-draft-party"><SalesPartyDisplay party={detail.partyDisplay} canOpen={canOpenParty} /></dd>
        </div>
        <div>
          <dt>{T.requestedDeliveryDate}</dt>
          <dd data-testid="sales-draft-header-due">
            {detail.requestedDeliveryDate === null ? T.unknown : formatBusinessDate(detail.requestedDeliveryDate)}
          </dd>
        </div>
        <div className={styles.noteFact}>
          <dt>{T.note}</dt>
          <dd>{orUnknown(detail.note)}</dd>
        </div>
      </dl>
      {/*
        E-06: the main action bar (submit / approve / reject / withdraw / customer acceptance) and the tabs sit right under the
        header; the order-level cards follow the tab panel in a fold that starts open. Layout only: every command, capability
        and server rule is the same as before.
      */}
      {commands}

      <SalesOrderTabs
        active={tab}
        onChange={setTab}
        panels={{
          [ORDER_TAB.lines]: (
            <>
              <section className={styles.section} aria-labelledby="sales-commercial-heading">
                <h2 id="sales-commercial-heading">{T.commercialHeading}</h2>
                {/* API-04: the due terms and the sales owner as the header read answers them (read-only for every viewer). */}
                {headerSummary === null ? null : <dl className={styles.facts} data-testid="sales-header-summary">{headerSummary}</dl>}
                {commercialActions}
              </section>

              <section className={styles.section} aria-labelledby="sales-lines-heading">
                <h2 id="sales-lines-heading">{T.linesHeading}</h2>
                {/* H-9 (hubvogal, S-3): each quantity under its own unit's column; nothing converted or added. */}
                <LineUnitColumns lines={detail.lines} unitCodes={unitCodes} totals={detail.quantityTotals} />
                {detail.lines.map((line) => (
                  <LineView key={line.lineId} line={line} unitCodes={unitCodes}
                    futureAllocationLink={canOpenFutureAllocations ? (
                      <Link to={inventoryFutureAllocationPath(draft.id, line.lineId)}>{FUTURE_ALLOCATION_TEXT.title}</Link>
                    ) : null} />
                ))}
                {detail.removedLines === undefined ? null : <RemovedLinesView detail={detail} />}
                {quantityRevision}
                {deliverySchedule}
              </section>
            </>
          ),
          [ORDER_TAB.allocation]: (
            <>
              <p className={styles.muted}>{ORDER_TABS_TEXT.allocationNote}</p>
              {allocations}
              {sourcePlan}
            </>
          ),
          [ORDER_TAB.realization]: (
            <>
              {everApproved ? null : <p className={styles.muted} data-testid="sales-realization-not-approved">{ORDER_TABS_TEXT.realizationNotApproved}</p>}
              {deliveryProgress}
              {customerReturns}
              {remainderChanges}
            </>
          ),
          [ORDER_TAB.invoices]: invoices === null
            ? (
              <p className={styles.muted} data-testid="sales-invoices-empty">
                {ORDER_TABS_TEXT.invoicesEmpty}
              </p>
            )
            : invoicesOpened ? invoices : null,
          [ORDER_TAB.documents]: documents === null
            ? <p className={styles.muted}>{ORDER_TABS_TEXT.documentsUnavailable}</p>
            : documentsOpened ? documents : null,
          [ORDER_TAB.history]: (
            <>
              {revisionHistory}
              {deliveryScheduleHistory}
            </>
          ),
        }}
      />

      <details open className={styles.orderCards} data-testid="sales-order-cards">
        <summary>{T.orderCards}</summary>
        <details className={styles.technicalIds} data-testid="sales-draft-technical-ids">
          <summary>{T.technicalIds}</summary>
          <dl className={styles.facts}>
            <div>
              <dt>{T.account}</dt>
              <dd className={styles.identifier}>{draft.companyAccountId}</dd>
            </div>
            <div>
              <dt>{T.currency}</dt>
              <dd className={styles.identifier}>{draft.currencyId}</dd>
            </div>
            {/*
              The stored owner references by id and owner version. The delivery address and contact are shown by the Cari owner's
              texts in the "Teslimat" block; the other four have no display source yet (create sends them null), so only their ids
              exist and they stay here, never in the reading view.
            */}
            {OWNER_REFERENCE_FIELDS.map((field) => {
              const reference = detail[field]
              return (
                <div key={field}>
                  <dt>{T.ownerReference[field]}</dt>
                  <dd data-testid={`sales-draft-${field}`} className={reference === null ? undefined : styles.identifier}>
                    {reference === null ? T.unknown : `${reference.id} (${reference.expectedVersion})`}
                  </dd>
                </div>
              )
            })}
          </dl>
        </details>

        {statusAxes}

        {totals}

        {risk}

        {delivery}

        <section className={styles.section} aria-labelledby="sales-approval-heading" data-testid="sales-approval">
          <h2 id="sales-approval-heading">{T.approval.heading}</h2>
          <dl className={styles.facts}>
            <div>
              <dt>{T.approval.submittedBy}</dt>
              <dd data-testid="sales-approval-submitted-by">
                <ActorName displays={detail.userDisplays} actorId={approval.submittedBy} />
              </dd>
            </div>
            <div>
              <dt>{T.approval.submittedAt}</dt>
              <dd>{approval.submittedAtUtc === null ? T.approval.notYet : formatInstant(approval.submittedAtUtc)}</dd>
            </div>
            <div>
              <dt>{withdrawn ? T.approval.withdrawnBy : T.approval.decidedBy}</dt>
              <dd data-testid="sales-approval-decided-by">
                <ActorName displays={detail.userDisplays} actorId={approval.decidedBy} />
              </dd>
            </div>
            <div>
              <dt>{withdrawn ? T.approval.withdrawnAt : T.approval.decidedAt}</dt>
              <dd>{approval.decidedAtUtc === null ? T.approval.notYet : formatInstant(approval.decidedAtUtc)}</dd>
            </div>
            {draft.approvalState === APPROVAL_STATE.rejected || withdrawn ? (
              <div>
                <dt>{withdrawn ? T.approval.withdrawalReason : T.approval.rejectionReason}</dt>
                <dd data-testid="sales-approval-reason">{approval.rejectionReason ?? T.approval.noReason}</dd>
              </div>
            ) : null}
            <div>
              <dt>{T.approval.customerAcceptance}</dt>
              <dd data-testid="sales-customer-acceptance-state">
                {!customerAcceptance.required
                  ? T.approval.customerAcceptanceLegacy
                  : customerAcceptance.isCurrentRevisionAccepted
                    ? T.approval.customerAcceptanceRecorded
                    : currentRejection !== null
                      ? T.approval.customerRejected
                      : T.approval.customerAcceptancePending}
              </dd>
            </div>
            {currentRejection === null ? null : (
              <>
                <div>
                  <dt>{T.approval.customerRejectedBy}</dt>
                  <dd data-testid="sales-customer-rejected-by">
                    <ActorName displays={detail.userDisplays} actorId={currentRejection.rejectedBy} />
                  </dd>
                </div>
                <div>
                  <dt>{T.approval.customerRejectedAt}</dt>
                  <dd>{formatInstant(currentRejection.rejectedAtUtc)} ({currentRejection.revision})</dd>
                </div>
                <div>
                  <dt>{T.approval.customerRejectionReason}</dt>
                  <dd data-testid="sales-customer-rejection-reason">{currentRejection.reason}</dd>
                </div>
              </>
            )}
            {customerAcceptance.acceptedBy === null ? null : (
              <div>
                <dt>{T.approval.customerAcceptedBy}</dt>
                <dd data-testid="sales-customer-accepted-by">
                  <ActorName displays={detail.userDisplays} actorId={customerAcceptance.acceptedBy} />
                </dd>
              </div>
            )}
            {customerAcceptance.acceptedAtUtc === null ? null : (
              <div>
                <dt>{T.approval.customerAcceptedAt}</dt>
                <dd>{formatInstant(customerAcceptance.acceptedAtUtc)} ({customerAcceptance.acceptedRevision})</dd>
              </div>
            )}
          </dl>
          {linkedEffects ?? <SalesDraftLinkedEffectsUnbound />}
          {draft.approvalState === APPROVAL_STATE.approved && !cancelled && !closed ? <p className={styles.muted}>{T.approval.approvedNote}</p> : null}
          {acceptedFallback !== null && currentRejection !== null && !cancelled && !closed ? (
            <p className={styles.muted} data-testid="sales-customer-rejection-note">{T.approval.customerRejectionNote(acceptedFallback)}</p>
          ) : null}
          {draft.approvalState === APPROVAL_STATE.rejected && lastApproved === null ? <p className={styles.muted}>{T.approval.rejectedNote}</p> : null}
          {/* SAT-D103 / SAT-D104 / SAT-D111 (EK13): a newer revision of an approved order waits for, or was refused, its approval. */}
          {lastApproved !== null && !cancelled && !closed && (draft.approvalState === APPROVAL_STATE.preparing || draft.approvalState === APPROVAL_STATE.pendingApproval)
            ? <p className={styles.notice} role="note" data-testid="sales-reapproval-note">{T.approval.reapprovalNote(lastApproved)}</p> : null}
          {lastApproved !== null && !cancelled && !closed && draft.approvalState === APPROVAL_STATE.rejected
            ? <p className={styles.notice} role="note" data-testid="sales-reapproval-rejected-note">{T.approval.reapprovalRejectedNote(lastApproved)}</p> : null}
          {withdrawn ? <p className={styles.muted}>{T.approval.withdrawnNote}</p> : null}
        </section>

        {cancellation}
        {userClose}
        {forceClose}
      </details>
    </article>
  )
}

/* ── SALES-A2a: the delivery block ─────────────────────────────────────────── */

function DeliveryBlock({
  shell,
  detail,
  companyId,
}: {
  readonly shell: ShellState
  readonly detail: DraftDetail
  readonly companyId: string
}) {
  const { draft } = detail
  const D = T.delivery
  // The reference reads are the create form's (bound to sales.drafts.create): without that grant the
  // ids are shown with the reason, and no read is attempted.
  const canRead = hasCapability(shell, SALES_CAPABILITY.draftsCreate)
  const wanted = detail.deliveryAddress !== null || detail.contact !== null
  const useCurrencies = useContext(SalesCurrencySourceContext)
  const useContactInformation = useContext(SalesContactInformationSourceContext)
  const currencies = useCurrencies(canRead ? companyId : '', draft.businessDate)
  const contactInformation = useContactInformation(canRead && wanted ? companyId : '', draft.partyId, draft.companyAccountId)
  const currency = currencies.status === 'ready' ? (currencies.data.find((c) => c.currencyId === draft.currencyId) ?? null) : null

  return (
    <section className={styles.section} aria-labelledby="sales-delivery-heading" data-testid="sales-delivery-block">
      <h2 id="sales-delivery-heading">{D.heading}</h2>
      <dl className={styles.facts}>
        <div>
          <dt>{D.currency}</dt>
          <dd data-testid="sales-currency-code">
            {!canRead ? (
              <IdWithNote id={draft.currencyId} note={D.noGrant} />
            ) : currency !== null ? (
              currency.code
            ) : currencies.status === 'unavailable' ? (
              <IdWithNote id={draft.currencyId} note={D.unreadable(currencies.reason)} retry={currencies.retry} />
            ) : currencies.status === 'ready' ? (
              <IdWithNote id={draft.currencyId} note={D.currencyNotListed} />
            ) : (
              D.reading
            )}
          </dd>
        </div>
        <ReferenceCell
          testId="sales-delivery-address-text"
          label={D.address}
          reference={detail.deliveryAddress}
          notChosen={D.addressNotChosen}
          canRead={canRead}
          read={contactInformation}
          pick={(options, id) => {
            const address = options.addresses.find((a) => a.id === id)
            return address === undefined ? null : { version: address.version, text: address.text }
          }}
        />
        <ReferenceCell
          testId="sales-delivery-contact-text"
          label={D.contact}
          reference={detail.contact}
          notChosen={D.contactNotChosen}
          canRead={canRead}
          read={contactInformation}
          pick={(options, id) => {
            const contact = options.contacts.find((c) => c.id === id)
            return contact === undefined ? null : { version: contact.version, text: contactLabel(contact) }
          }}
        />
      </dl>
      {wanted ? null : (
        <p className={styles.muted} data-testid="sales-delivery-none">
          {D.notChosen}
        </p>
      )}
    </section>
  )
}

/** The stored id in mono beside the reason it cannot be shown as a name — never a guessed name. */
function IdWithNote({ id, note, retry }: { readonly id: string; readonly note: string; readonly retry?: () => void }) {
  return (
    <>
      <span className={styles.identifier}>{id}</span> — {note}
      {retry === undefined ? null : (
        <>
          {' '}
          <Button type="button" variant="ghost" size="sm" className={styles.linkButton} onClick={retry}>
            {ORDER_DRAFT_TEXT.references.retry}
          </Button>
        </>
      )}
    </>
  )
}

function ReferenceCell({
  testId,
  label,
  reference,
  notChosen,
  canRead,
  read,
  pick,
}: {
  readonly testId: string
  readonly label: string
  readonly reference: OwnerReference | null
  readonly notChosen: string
  readonly canRead: boolean
  readonly read: ContactInformationReadState
  readonly pick: (options: ContactInformationOptions, id: string) => { readonly version: string; readonly text: string } | null
}) {
  const D = T.delivery
  let content: React.ReactNode
  if (reference === null) content = notChosen
  else if (!canRead) content = <IdWithNote id={reference.id} note={D.noGrant} />
  else if (read.status === 'unavailable') content = <IdWithNote id={reference.id} note={D.unreadable(read.reason)} retry={read.retry} />
  else if (read.status !== 'ready') content = D.reading
  else {
    const found = pick(read.data, reference.id)
    content =
      found === null ? (
        <IdWithNote id={reference.id} note={D.notListed} />
      ) : (
        <>
          {found.text}
          {found.version === reference.expectedVersion ? null : <span className={styles.muted}> — {D.versionChanged}</span>}
        </>
      )
  }
  return (
    <div>
      <dt>{label}</dt>
      <dd data-testid={testId}>{content}</dd>
    </div>
  )
}

/* ── SALES-A1: the commands ────────────────────────────────────────────────── */

type CommandAttempt = OrderAttemptState<DraftStateCommandRequest, DraftMutation>

/** The attempt binding scope of the detail's commands: one per draft, so a key never crosses drafts. */
const commandScope = (draftId: string, command: DraftStateCommand) => `sales.draft.${command}:${draftId}`

function ApprovalCommands({
  shell,
  detail,
  companyId,
  onRecorded,
}: {
  readonly shell: ShellState
  readonly detail: DraftDetail
  readonly companyId: string
  readonly onRecorded: () => void
}) {
  const { draft } = detail
  const canSubmit = hasCapability(shell, SALES_CAPABILITY.draftsCreate)
  const canDecide = hasCapability(shell, SALES_CAPABILITY.ordersApprove)
  const canAcceptCustomer = hasCapability(shell, SALES_CUSTOMER_ACCEPTANCE_RECORD_CAPABILITY)
  const [attempt, setAttempt] = useState<CommandAttempt>({ phase: 'idle' })
  const [command, setCommand] = useState<DraftStateCommand | null>(null)
  const [reason, setReason] = useState('')
  const [withdrawReason, setWithdrawReason] = useState('')
  const [customerRejectionReason, setCustomerRejectionReason] = useState('')
  const [customerRejectionMissing, setCustomerRejectionMissing] = useState(false)
  const attemptRef = useRef(attempt)
  attemptRef.current = attempt

  // D2 (Sinan 5749046401, 5750987986): the persona fences are the SERVER's (403 at the API); both are measured against
  // ONE server fact — the stored creator, the order this actor PREPARED (not the submitter). The server computes both
  // the ownership relationship and the persona-specific decision restriction; the screen never infers a persona.
  const ownDraft = detail.isOwnDraft
  const ownDecisionRestricted = detail.isOwnDecisionRestricted
  const unapproved =
    draft.approvalState === APPROVAL_STATE.preparing ||
    draft.approvalState === APPROVAL_STATE.pendingApproval ||
    draft.approvalState === APPROVAL_STATE.rejected
  const offerSubmit =
    canSubmit && (draft.approvalState === APPROVAL_STATE.preparing || draft.approvalState === APPROVAL_STATE.rejected)
  const pending = draft.approvalState === APPROVAL_STATE.pendingApproval
  const offerDecision = canDecide && pending && !ownDecisionRestricted
  const ownDecisionWithheld = canDecide && pending && ownDecisionRestricted
  // A commercial revision can return an approved order to Preparing. D2's easy withdrawal
  // must not be offered once approved history exists; the server remains the authority.
  const offerWithdraw = canSubmit && ownDraft && unapproved && draft.revision === 'Rev.0'
  const offerCustomerAcceptance = canAcceptCustomer && !isTerminalState(draft.state)
    && draft.approvalState === APPROVAL_STATE.approved && detail.customerAcceptance.required
    && !detail.customerAcceptance.isCurrentRevisionAccepted && currentRevisionRejection(detail) === null
  // SAT-D115 (EK14): a rejection is offered only beside the acceptance of a NEW revision (an earlier one was accepted); the server
  // remains the authority (409 when it does not fit).
  const offerCustomerRejection = offerCustomerAcceptance && detail.customerAcceptance.acceptedRevision !== null
    && detail.customerAcceptance.acceptedRevision !== draft.revision
  if (!offerSubmit && !offerDecision && !offerWithdraw && !offerCustomerAcceptance && !ownDecisionWithheld && attempt.phase === 'idle') return null

  async function send(kind: DraftStateCommand, snapshot: OrderAttemptSnapshot<DraftStateCommandRequest>) {
    const previous = attemptRef.current
    const inFlight = beginSend<DraftStateCommandRequest, DraftMutation>(snapshot)
    attemptRef.current = inFlight
    setAttempt(inFlight)
    setCommand(kind)
    const outcome = await sendDraftCommand(kind, snapshot.payload, {
      idempotencyKey: snapshot.key,
      companyId: snapshot.companyId,
      draftId: draft.id,
    })
    const next = applyOutcome(inFlight, snapshot, orderAttemptBinding(shell, commandScope(draft.id, kind)), outcome, previous)
    attemptRef.current = next
    setAttempt(next)
    if (next.phase === 'completed' || (next.phase === 'failed' && next.failure === 'conflict')) onRecorded()
  }

  function start(kind: DraftStateCommand) {
    const binding = orderAttemptBinding(shell, commandScope(draft.id, kind))
    if (binding === null) return
    const typed = kind === 'rejection' ? reason.trim() : kind === 'withdrawal' ? withdrawReason.trim()
      : kind === 'customer-rejection' ? customerRejectionReason.trim() : ''
    // SAT-D115: the reason is required; the screen says so before sending (the server refuses it too, 422).
    if (kind === 'customer-rejection' && typed === '') {
      setCustomerRejectionMissing(true)
      return
    }
    setCustomerRejectionMissing(false)
    const payload: DraftStateCommandRequest =
      typed !== '' ? { expectedVersion: draft.version, reason: typed } : { expectedVersion: draft.version }
    const decision = decideSubmit(
      attemptRef.current,
      { path: `${draft.id}/${kind}`, binding, companyId, payload },
      generateOrderAttemptKey,
    )
    if (decision.type !== 'send') return
    void send(kind, decision.snapshot)
  }

  function retry() {
    const live = liveSnapshot(attemptRef.current)
    if (live === null || command === null || attemptRef.current.phase === 'submitting') return
    void send(command, live)
  }

  function leave() {
    const next = abandon(attemptRef.current)
    attemptRef.current = next
    setAttempt(next)
  }

  const frozen = attempt.phase === 'submitting' || isOutcomeStillUnknown(attempt)
  const notice = commandNotice(attempt)

  return (
    <div className={styles.actions} data-testid="sales-approval-commands">
      {notice === null ? null : (
        <p role={attempt.phase === 'failed' ? 'alert' : 'status'} className={styles.notice} data-testid="sales-approval-notice">
          {notice}
        </p>
      )}
      {isOutcomeStillUnknown(attempt) && attempt.phase !== 'submitting' ? (
        <>
          <Button type="button" variant="secondary" onClick={retry}>
            {T.approval.retry}
          </Button>
          <Button type="button" variant="ghost" className={styles.linkButton} onClick={leave}>
            {T.approval.abandon}
          </Button>
        </>
      ) : null}
      {offerSubmit ? (
        <Button type="button" variant="primary" disabled={frozen} onClick={() => start('submission')}>
          {T.approval.submit}
        </Button>
      ) : null}
      {offerDecision ? (
        <>
          <Button type="button" variant="primary" disabled={frozen} onClick={() => start('approval')}>
            {T.approval.approve}
          </Button>
          <label htmlFor="sales-rejection-reason">{T.approval.reasonLabel}</label>
          <textarea
            id="sales-rejection-reason"
            maxLength={4000}
            value={reason}
            disabled={frozen}
            onChange={(event) => setReason(event.target.value)}
          />
          <Button type="button" variant="secondary" disabled={frozen} onClick={() => start('rejection')}>
            {T.approval.reject}
          </Button>
        </>
      ) : null}
      {ownDecisionWithheld ? (
        <p className={styles.muted} data-testid="sales-own-decision-note">
          {T.approval.ownDecisionNote}
        </p>
      ) : null}
      {offerWithdraw ? (
        <>
          <label htmlFor="sales-withdrawal-reason">{T.approval.withdrawReasonLabel}</label>
          <textarea
            id="sales-withdrawal-reason"
            maxLength={4000}
            value={withdrawReason}
            disabled={frozen}
            onChange={(event) => setWithdrawReason(event.target.value)}
          />
          <Button type="button" variant="secondary" disabled={frozen} onClick={() => start('withdrawal')}>
            {T.approval.withdraw}
          </Button>
        </>
      ) : null}
      {offerCustomerAcceptance ? (
        <Button type="button" variant="primary" disabled={frozen} onClick={() => start('customer-acceptance')}>
          {T.approval.recordCustomerAcceptance}
        </Button>
      ) : null}
      {offerCustomerRejection ? (
        <>
          <p className={styles.muted}>{T.approval.customerRejectionHint}</p>
          <label htmlFor="sales-customer-rejection-reason">{T.approval.customerRejectionReasonLabel}</label>
          <textarea
            id="sales-customer-rejection-reason"
            maxLength={4000}
            required
            aria-invalid={customerRejectionMissing}
            aria-describedby={customerRejectionMissing ? 'sales-customer-rejection-missing' : undefined}
            value={customerRejectionReason}
            disabled={frozen}
            onChange={(event) => setCustomerRejectionReason(event.target.value)}
          />
          {customerRejectionMissing ? (
            <p id="sales-customer-rejection-missing" role="alert" className={styles.notice}>
              {T.approval.customerRejectionReasonRequired}
            </p>
          ) : null}
          <Button type="button" variant="secondary" disabled={frozen} onClick={() => start('customer-rejection')}>
            {T.approval.recordCustomerRejection}
          </Button>
        </>
      ) : null}
    </div>
  )
}

/** The notice of one command attempt, in the approval's own words. */
/** `lines[i].unitPrice` → the 1-based position of that line on the order; anything else → null (the text then says "bir satır"). */
function linePosition(field: string): number | null {
  const match = /^lines\[(\d{1,4})\]\.unitPrice$/.exec(field)
  return match === null ? null : Number(match[1]) + 1
}

function commandNotice(attempt: CommandAttempt): string | null {
  switch (attempt.phase) {
    case 'idle':
      return null
    case 'submitting':
      return T.approval.submitting
    case 'unknown':
      return T.approval.unknown
    case 'abandoned':
      return T.approval.unknown
    case 'completed':
      return attempt.result.isReplay ? T.approval.replayed : T.approval.completed
    case 'failed': {
      // `version_conflict` on a state command means the draft moved after this screen read it (the
      // approval's own sentence); the shared code text is the S-03 product-version sentence and would
      // mislead here (browser run 35447380891, S04-03). Every other code keeps its shared text.
      const code = attempt.problem?.code ?? null
      const codeText = code === SALES_PROBLEM_CODE.versionConflict ? T.approval.versionConflict : problemCodeText(code)
      const base =
        attempt.failure === 'unauthenticated'
          ? T.approval.unauthenticated
          : attempt.failure === 'forbidden'
            ? T.approval.forbidden
            : attempt.failure === 'not-found'
              ? T.approval.notFound
              : attempt.failure === 'conflict'
                ? T.approval.conflict
                : attempt.failure === 'validation'
                  ? T.approval.validation
                  : T.approval.unexpected
      // SAT-D111 / SAT-D112: a submission or approval of a revised order refused below the shipped or loaded total.
      const floor = (attempt.problem?.errors ?? []).map((error) =>
        error.code === 'sales_line_revision_line_shipped' ? T.approval.lineShipped
          : error.code === 'sales_line_revision_line_linked' ? T.approval.lineLinked
          : error.code === 'sales_revision_below_shipped' ? T.approval.belowShipped
          : error.code === 'sales_revision_below_loaded' ? T.approval.belowLoaded
          : error.code === 'sales_revision_below_invoiced' ? T.approval.belowInvoiced
            // SAT-D123 (EK18): no approval without due terms.
            : error.code === 'sales_due_terms_required' ? T.approval.dueTermsRequired
              // SAT-D201 (EK31): a fason order is not sent for approval while a service line has no per-kg price.
              : error.code === 'sales_subcontract_price_required' ? T.approval.subcontractPriceRequired
              // Soru 11: a line without a unit price is never sent for approval; the field names its position.
              : error.code === 'sales_line_price_required' ? T.approval.linePriceRequired(linePosition(error.field))
              // SAT-D115: the customer rejection's required reason (422).
              : error.code === 'sales_revision_reason_required' ? T.approval.customerRejectionReasonRequired : null)
        .filter((part) => part !== null)
      const withCode = codeText === null ? base : `${base} ${codeText}`
      const text = floor.length === 0 ? withCode : `${withCode} ${floor.join(' ')}`
      return attempt.unresolvedSince === undefined ? text : `${text} ${T.approval.refusedAfterUnknown}`
    }
    default:
      return null
  }
}

/** SAT-D167 (EK24): the passive lines a line revision removed — history only, out of every order total. */
function RemovedLinesView({ detail }: { readonly detail: DraftDetail }) {
  const R = T.removedLines
  const lineNoOf = (lineId: string | null) => (lineId === null ? null : detail.lines.find((line) => line.lineId === lineId)?.lineNo ?? null)
  return (
    <section className={styles.line} aria-labelledby="sales-removed-lines-heading" data-testid="sales-removed-lines">
      <h3 id="sales-removed-lines-heading" className={styles.lineTitle}>{R.heading}</h3>
      <p className={styles.muted}>{R.description}</p>
      <ul>
        {(detail.removedLines ?? []).map((line) => (
          <li key={line.lineId} data-testid={`sales-removed-line-${line.lineNo}`}>
            {line.lineNo}. {line.productCode} — {line.productName} · {line.quantity}{line.orderUnitCode === null ? '' : ` ${line.orderUnitCode}`}
            {' · '}{R.removedIn(line.removedInRevision)}
            {line.replacedByLineId === null ? null : <>{' · '}{R.replacedBy(lineNoOf(line.replacedByLineId))}</>}
          </li>
        ))}
      </ul>
    </section>
  )
}

function LineView({ line, unitCodes, futureAllocationLink }: {
  readonly line: DraftLine
  readonly unitCodes: ReadonlyMap<string, string>
  readonly futureAllocationLink: React.ReactNode
}) {
  const plan = unplannedQuantity(line, line.requestedDeliverySlices)
  const headingId = `sales-line-${line.lineId}`
  return (
    <section className={styles.line} aria-labelledby={headingId} data-testid={`sales-line-${line.lineNo}`}>
      <h3 id={headingId} className={styles.lineTitle}>
        {line.lineNo}. {line.productCode} — {line.productName}
      </h3>
      {futureAllocationLink === null ? null : <p>{futureAllocationLink}</p>}
      {line.legacyLineNo === undefined ? null : (
        <p className={styles.muted} data-testid={`sales-line-${line.lineNo}-legacy-line-no`}>
          {ORDER_DRAFT_TEXT.field.legacyLineNo}: {line.legacyLineNo}
        </p>
      )}
      {line.addedInRevision === undefined ? null : (
        <p className={styles.muted} data-testid={`sales-line-${line.lineNo}-added-in`}>{T.addedInRevision(line.addedInRevision)}</p>
      )}
      {line.theoreticalKilogramsPerUnit === undefined ? null : (
        <p className={styles.muted} data-testid={`sales-line-${line.lineNo}-kg-per-unit`}>
          {`${KILOGRAM_PRICE_TEXT.kilogramsPerUnit}: ${line.theoreticalKilogramsPerUnit}`}
        </p>
      )}
      {line.theoreticalKilogramsPerUnitConflict === undefined ? null : (
        <KilogramsPerUnitConflictWarning lineNo={line.lineNo} conflict={line.theoreticalKilogramsPerUnitConflict} />
      )}
      <dl className={`${styles.facts} ${styles.lineFacts}`} data-testid={`sales-line-${line.lineNo}-facts`}>
        <div>
          <dt>{T.productVersion}</dt>
          <dd>{line.productVersion}</dd>
        </div>
        <div>
          <dt>{T.quantity}</dt>
          <dd className={styles.numericValue}>{line.quantity}</dd>
        </div>
        <div>
          <dt>{T.orderUnit}</dt>
          <dd data-testid={`sales-line-${line.lineNo}-order-unit`}>
            <UnitName id={line.orderUnitId} unitCodes={unitCodes} />
          </dd>
        </div>
        <div className={styles.lineDueFact} data-layout-field="delivery-date">
          <dt>{T.lineDeliveryDate}</dt>
          <dd data-testid={`sales-line-${line.lineNo}-delivery-date`}>
            {line.requestedDeliveryDate === null ? T.unknown : formatBusinessDate(line.requestedDeliveryDate)}
          </dd>
        </div>
        <div className={styles.linePriceFact} data-layout-field="price">
          <dt>{T.price}</dt>
          <dd data-testid={`sales-line-${line.lineNo}-price`}>
            {line.priceDisclosure === 'Withheld' ? (
              T.priceWithheld
            ) : line.unitPrice === null ? (
              T.notPriced
            ) : (
              <>
                {line.unitPrice}
                {line.priceUnitId === null ? null : (
                  <>
                    {' / '}
                    <UnitName id={line.priceUnitId} unitCodes={unitCodes} />
                  </>
                )}
              </>
            )}
          </dd>
        </div>
        <div>
          <dt>{T.discount}</dt>
          <dd data-testid={`sales-line-${line.lineNo}-discount`}>{line.priceDisclosure === 'Withheld' ? T.priceWithheld : orUnknown(line.discountPercent)}</dd>
        </div>
        <div>
          <dt>{T.note}</dt>
          <dd>{orUnknown(line.note)}</dd>
        </div>
        <div>
          {/* SAT-D556: read-only here; it changes only by a revision with its reason. */}
          <dt>{CERTIFICATE_REQUEST_LABEL}</dt>
          <dd data-testid={`sales-line-${line.lineNo}-certificate`}><CertificateRequestText value={line.certificateRequest} /></dd>
        </div>
      </dl>

      {line.requestedDeliverySlices === null ? (
        <p className={styles.muted} data-testid={`sales-line-${line.lineNo}-plan`}>
          {T.planUnknown}
        </p>
      ) : line.requestedDeliverySlices.length === 0 ? (
        <p className={styles.muted} data-testid={`sales-line-${line.lineNo}-plan`}>
          {T.planEmpty}
        </p>
      ) : (
        <table className={styles.table}>
          <caption className={styles.caption}>
            {T.slicesHeading} — {line.lineNo}. satır
          </caption>
          <thead>
            <tr>
              <th scope="col">{T.sliceDate}</th>
              <th scope="col" className={styles.numeric}>
                {T.sliceQuantity}
              </th>
            </tr>
          </thead>
          <tbody>
            {line.requestedDeliverySlices.map((slice) => (
              <tr key={slice.sliceId}>
                <td>{formatBusinessDate(slice.requestedDeliveryDate)}</td>
                <td className={styles.numeric}>{slice.quantity}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {plan.ok ? (
        <p data-testid={`sales-line-${line.lineNo}-unplanned`}>
          {T.unplanned}: <span className={styles.numericValue}>{plan.unplanned}</span>
        </p>
      ) : null}
    </section>
  )
}
