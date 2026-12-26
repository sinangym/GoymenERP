/**
 * The Sales route table, owned by the Sales lane, for the shell router's single
 * writer to spread in — never written into `src/shell/**` from here.
 *
 * Each route reuses the shared `CapabilityRoute` entry gate. The backend shell provider
 * (`SalesShellCapabilityProvider`) publishes the three route ids; an actor without the
 * grant gets the neutral not-found block and no request is sent.
 */

import type { ReactNode } from 'react'
import type { RouteObject } from 'react-router'
import { CapabilityRoute } from '../shell/CapabilityRoute'
import { RecordVisibilityScope } from '../shell/RecordVisibilityScope'
import type { CapabilityId } from '../shell/capabilities'
import { SALES_CAPABILITY, SALES_ROUTE } from './capabilities'
import { SalesDraftListPage } from './SalesDraftListPage'
import { SalesDraftCreatePage } from './SalesDraftCreatePage'
import { SalesDraftDetailPage } from './SalesDraftDetailPage'
import { SalesPoolRoute } from './SalesPoolRoute'
import { SALES_POOL_ROUTE } from './poolCapabilities'
import { SalesRequestListPage } from './SalesRequestListPage'
import { SalesRequestCreatePage } from './SalesRequestCreatePage'
import { SalesRequestDetailPage } from './SalesRequestDetailPage'
import { SalesQuoteListPage } from './SalesQuoteListPage'
import { SalesQuoteCreatePage } from './SalesQuoteCreatePage'
import { SalesQuoteDetailPage } from './SalesQuoteDetailPage'
import { SalesDispatchListPage } from './SalesDispatchListPage'
import { SalesInvoiceCandidatesPage } from './SalesInvoiceCandidatesPage'
import { SalesReportsPage } from './SalesReportsPage'
import { SalesInvoiceListPage } from './SalesInvoiceListPage'
import { SalesOfficialInvoiceCancellationPage } from './SalesOfficialInvoiceCancellationPage'
import { SalesCustomerReturnListPage } from './SalesCustomerReturnListPage'
import { SalesCustomerReturnCreatePage } from './SalesCustomerReturnCreatePage'
import { SalesCustomerReturnDetailPage } from './SalesCustomerReturnDetailPage'
import { SalesPriceControlPage } from './SalesPriceControlPage'
import { SalesApprovalsPage } from './SalesApprovalsPage'
import { SalesControlCenterPage } from './SalesControlCenterPage'
import { SalesContractsPage } from './SalesContracts'

/** The shell's `CapabilityId` union carries the three Sales route ids, so no cast is needed. */
function gate(capability: CapabilityId, children: ReactNode) {
  return <CapabilityRoute capability={capability}>{children}</CapabilityRoute>
}

const APPROVALS_GATE: readonly string[] = [SALES_CAPABILITY.ordersApprove]

export const salesRoutes: RouteObject[] = [
  { path: SALES_ROUTE.list.slice(1), element: gate(SALES_CAPABILITY.draftsList, <RecordVisibilityScope module="sales" subject="salesOrders"><SalesDraftListPage /></RecordVisibilityScope>) },
  // Static `yeni` before `:draftId`, so it is never read as a record id.
  // The create form reads its options from the real Sales reference routes (S03): the context's
  // default source is the real one; a test or an isolated screen provides its own.
  { path: SALES_ROUTE.create.slice(1), element: gate(SALES_CAPABILITY.draftsCreate, <SalesDraftCreatePage />) },
  { path: SALES_ROUTE.detail.slice(1), element: gate(SALES_CAPABILITY.draftsDetail, <SalesDraftDetailPage />) },
  // S-01 Talep/Teklif Havuzu (UI-20). Each gate holds the id the backend publishes for its screen (Sales shell 1.8,
  // ./poolCapabilities.ts); an actor the shell does not grant it meets the neutral not-found block.
  // Static `yeni` before the parameter routes.
  { path: SALES_POOL_ROUTE.requests.slice(1), element: <SalesPoolRoute capability="requestsList"><RecordVisibilityScope module="sales" subject="salesRequests"><SalesRequestListPage /></RecordVisibilityScope></SalesPoolRoute> },
  { path: SALES_POOL_ROUTE.requestCreate.slice(1), element: <SalesPoolRoute capability="requestsCreate"><SalesRequestCreatePage /></SalesPoolRoute> },
  { path: SALES_POOL_ROUTE.requestDetail.slice(1), element: <SalesPoolRoute capability="requestsDetail"><SalesRequestDetailPage /></SalesPoolRoute> },
  { path: SALES_POOL_ROUTE.quotes.slice(1), element: <SalesPoolRoute capability="quotesList"><RecordVisibilityScope module="sales" subject="quotes"><SalesQuoteListPage /></RecordVisibilityScope></SalesPoolRoute> },
  { path: SALES_POOL_ROUTE.quoteCreate.slice(1), element: <SalesPoolRoute capability="quotesCreate"><SalesQuoteCreatePage /></SalesPoolRoute> },
  { path: SALES_POOL_ROUTE.quoteDetail.slice(1), element: <SalesPoolRoute capability="quotesDetail"><SalesQuoteDetailPage /></SalesPoolRoute> },
  // UI-60 / UI-61 (Sales shell 1.9): S-07 Sevkiyat / İrsaliyeler and S-08 Faturaya Hazır, each on its own published id.
  { path: SALES_ROUTE.dispatches.slice(1), element: gate(SALES_CAPABILITY.dispatchesList, <RecordVisibilityScope module="sales" subject="dispatches"><SalesDispatchListPage /></RecordVisibilityScope>) },
  { path: SALES_ROUTE.invoiceCandidates.slice(1), element: gate(SALES_CAPABILITY.invoiceCandidatesList, <RecordVisibilityScope module="sales" subject="invoiceCandidates"><SalesInvoiceCandidatesPage /></RecordVisibilityScope>) },
  // UI-63 (Sales shell 1.19; SAT-D238 1.20 drops the price-read requirement): S-09 Satış faturaları on its own published id.
  { path: SALES_ROUTE.invoices.slice(1), element: gate(SALES_CAPABILITY.invoicesList, <RecordVisibilityScope module="sales" subject="salesInvoices"><SalesInvoiceListPage /></RecordVisibilityScope>) },
  { path: SALES_ROUTE.officialCancellation.slice(1), element: gate(SALES_CAPABILITY.officialCancellation, <RecordVisibilityScope module="sales" subject="cancellations"><SalesOfficialInvoiceCancellationPage /></RecordVisibilityScope>) },
  // UI-70b S-10 (API-40, SAT-D288): Müşteri iade faturaları on their own published ids. Static `yeni` before `:returnId`.
  { path: SALES_ROUTE.customerReturns.slice(1), element: gate(SALES_CAPABILITY.customerReturnsList, <RecordVisibilityScope module="sales" subject="customerReturns"><SalesCustomerReturnListPage /></RecordVisibilityScope>) },
  { path: SALES_ROUTE.customerReturnCreate.slice(1), element: gate(SALES_CAPABILITY.customerReturnsCreate, <SalesCustomerReturnCreatePage />) },
  { path: SALES_ROUTE.customerReturnDetail.slice(1), element: gate(SALES_CAPABILITY.customerReturnsDetail, <SalesCustomerReturnDetailPage />) },
  // AG-079 / AG-108 S-11 (Sales shell 1.39): Satış bağlantıları on its own published id; create and decisions are its controls.
  { path: SALES_ROUTE.contracts.slice(1), element: gate(SALES_CAPABILITY.contractsList, <SalesContractsPage />) },
  // UI-80 (Sales shell 1.11): the Sales reports screen on its own published id.
  { path: SALES_ROUTE.reports.slice(1), element: gate(SALES_CAPABILITY.reportsView, <RecordVisibilityScope module="sales" subject="salesReports"><SalesReportsPage /></RecordVisibilityScope>) },
  // UI-50 S-05: a read-only comparison of one draft, under the detail's own published id (no new capability).
  { path: SALES_ROUTE.priceControl.slice(1), element: gate(SALES_CAPABILITY.draftsDetail, <SalesPriceControlPage />) },
  // UI-51 S-06: the Sales approval queue, under the existing approve control's id (no new capability, no nav entry). The
  // control id is no registry route id, so it is passed as the one-entry list form the D-05 inbox uses.
  { path: SALES_ROUTE.approvals.slice(1), element: <CapabilityRoute capability={APPROVALS_GATE}><RecordVisibilityScope module="sales" subject="approvals"><SalesApprovalsPage /></RecordVisibilityScope></CapabilityRoute> },
  // UI-65 Kontrol Merkezi (API-37): no own published id yet, so it stands on the S-08 id, which the shell publishes only beside the
  // same `sales.invoices.read` API-37 measures. No new capability or permission; the API re-measures every call.
  { path: SALES_ROUTE.controlCenter.slice(1), element: gate(SALES_CAPABILITY.invoiceCandidatesList, <RecordVisibilityScope module="sales" subject="controlCenter"><SalesControlCenterPage /></RecordVisibilityScope>) },
]
