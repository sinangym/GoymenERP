import type { ReactNode } from 'react'
import type { RouteObject } from 'react-router'
import { CapabilityRoute } from '../shell/CapabilityRoute'
import type { CapabilityId } from '../shell/capabilities'
import {
  CUSTOMER_RECEIPT_ROUTE,
  CUSTOMER_RECEIPTS_CAPABILITY,
  INVENTORY_LABEL_TRACE_ROUTE,
  INVENTORY_SUBCONTRACT_RELEASE_CAPABILITY,
  INVENTORY_SUBCONTRACT_RELEASE_ROUTE,
  INVENTORY_OPENING_CAPABILITY,
  INVENTORY_OPENING_BATCH_APPROVE_CAPABILITY,
  INVENTORY_OPENING_COST_FILE_CAPABILITY,
  INVENTORY_MOVEMENT_TIMELINE_ROUTE,
  INVENTORY_OPENING_ROUTE,
  INVENTORY_SHORTAGE_WARNINGS_ROUTE,
  INVENTORY_NEGATIVE_STOCK_ATTEMPTS_ROUTE,
  INVENTORY_STOCK_POSITIONS_CAPABILITY,
  INVENTORY_STOCK_POSITIONS_ROUTE,
  INVENTORY_TRANSFERS_ROUTE,
  INVENTORY_TRANSFER_PLANNING_ROUTE,
  INVENTORY_TRANSFER_PLANNING_CAPABILITY,
  INVENTORY_TRANSFER_ACTION_ROUTE,
  INVENTORY_FUTURE_ALLOCATION_ROUTE,
  INVENTORY_FUTURE_ALLOCATION_READ_CAPABILITY,
} from './capabilities'
import { CustomerGoodsArrivalPage } from './CustomerGoodsArrivalPage'
import { CustomerGoodsReceiptCreatePage } from './CustomerGoodsReceiptCreatePage'
import { CustomerGoodsReceiptDetailPage } from './CustomerGoodsReceiptDetailPage'
import { CustomerGoodsReceiptListPage } from './CustomerGoodsReceiptListPage'
import { SubcontractAllocationReleasePage } from './SubcontractAllocationReleasePage'
import { InventoryLabelTracePage } from './InventoryLabelTracePage'
import { InventoryMovementTimelinePage } from './InventoryMovementTimelinePage'
import { InventoryOpeningCreatePage } from './InventoryOpeningCreatePage'
import { InventoryOpeningDetailPage } from './InventoryOpeningDetailPage'
import { InventoryOpeningHomePage } from './InventoryOpeningHomePage'
import { InventoryOpeningBatchPage } from './InventoryOpeningBatchPage'
import { InventoryOpeningBatchStatusPage } from './InventoryOpeningBatchStatusPage'
import { InventoryOpeningBatchApprovalPage } from './InventoryOpeningBatchApprovalPage'
import { InventoryOpeningCostFilePage } from './InventoryOpeningCostFilePage'
import { InventoryShortageWarningPage } from './InventoryShortageWarningPage'
import { NegativeStockAttemptPage } from './NegativeStockAttemptPage'
import { InventoryLabelDetailPage } from './InventoryLabelDetailPage'
import { InventoryStockPositionPage } from './InventoryStockPositionPage'
import { InventoryTransferPage } from './InventoryTransferPage'
import { InventoryFutureAllocationPage } from './InventoryFutureAllocationPage'
import { INVENTORY_LABEL_DETAIL_ROUTE } from './labelDetailRoute'

function gate(children: ReactNode) {
  return <CapabilityRoute capability={INVENTORY_OPENING_CAPABILITY as CapabilityId}>{children}</CapabilityRoute>
}

export const inventoryRoutes: RouteObject[] = [
  { path: CUSTOMER_RECEIPT_ROUTE.list.slice(1), element: <CapabilityRoute capability={CUSTOMER_RECEIPTS_CAPABILITY}>
    <CustomerGoodsReceiptListPage /></CapabilityRoute> },
  { path: CUSTOMER_RECEIPT_ROUTE.create.slice(1), element: <CapabilityRoute capability={CUSTOMER_RECEIPTS_CAPABILITY}>
    <CustomerGoodsReceiptCreatePage /></CapabilityRoute> },
  { path: CUSTOMER_RECEIPT_ROUTE.arrival.slice(1), element: <CapabilityRoute capability={CUSTOMER_RECEIPTS_CAPABILITY}>
    <CustomerGoodsArrivalPage /></CapabilityRoute> },
  { path: CUSTOMER_RECEIPT_ROUTE.detail.slice(1), element: <CapabilityRoute capability={CUSTOMER_RECEIPTS_CAPABILITY}>
    <CustomerGoodsReceiptDetailPage /></CapabilityRoute> },
  { path: INVENTORY_SUBCONTRACT_RELEASE_ROUTE.slice(1), element: <CapabilityRoute capability={INVENTORY_SUBCONTRACT_RELEASE_CAPABILITY}>
    <SubcontractAllocationReleasePage /></CapabilityRoute> },
  ...Object.entries(INVENTORY_TRANSFER_ACTION_ROUTE).map(([capability, path]) => ({
    path: path.slice(1), element: <CapabilityRoute capability={capability as CapabilityId}><InventoryTransferPage /></CapabilityRoute>,
  })),
  { path: INVENTORY_TRANSFER_PLANNING_ROUTE.slice(1), element: <CapabilityRoute capability={INVENTORY_TRANSFER_PLANNING_CAPABILITY as CapabilityId}>
    <InventoryTransferPage /></CapabilityRoute> },
  { path: INVENTORY_NEGATIVE_STOCK_ATTEMPTS_ROUTE.slice(1), element: <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
    <NegativeStockAttemptPage /></CapabilityRoute> },
  { path: INVENTORY_FUTURE_ALLOCATION_ROUTE.slice(1), element: <CapabilityRoute capability={INVENTORY_FUTURE_ALLOCATION_READ_CAPABILITY as CapabilityId}>
    <InventoryFutureAllocationPage /></CapabilityRoute> },
  { path: INVENTORY_TRANSFERS_ROUTE.slice(1), element: <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
    <InventoryTransferPage /></CapabilityRoute> },
  {
    path: INVENTORY_STOCK_POSITIONS_ROUTE.slice(1),
    element: (
      <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
        <InventoryStockPositionPage />
      </CapabilityRoute>
    ),
  },
  {
    path: INVENTORY_LABEL_DETAIL_ROUTE.slice(1),
    element: (
      <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
        <InventoryLabelDetailPage />
      </CapabilityRoute>
    ),
  },
  {
    path: INVENTORY_MOVEMENT_TIMELINE_ROUTE.slice(1),
    element: (
      <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
        <InventoryMovementTimelinePage />
      </CapabilityRoute>
    ),
  },
  {
    path: INVENTORY_SHORTAGE_WARNINGS_ROUTE.slice(1),
    element: (
      <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
        <InventoryShortageWarningPage />
      </CapabilityRoute>
    ),
  },
  {
    path: INVENTORY_LABEL_TRACE_ROUTE.slice(1),
    element: (
      <CapabilityRoute capability={INVENTORY_STOCK_POSITIONS_CAPABILITY as CapabilityId}>
        <InventoryLabelTracePage />
      </CapabilityRoute>
    ),
  },
  // Z-05: static, declared before the count detail; its own capability (the existing opening cost submit permission).
  { path: INVENTORY_OPENING_ROUTE.costFile.slice(1), element: <CapabilityRoute capability={INVENTORY_OPENING_COST_FILE_CAPABILITY as CapabilityId}>
    <InventoryOpeningCostFilePage /></CapabilityRoute> },
  { path: INVENTORY_OPENING_ROUTE.create.slice(1), element: gate(<InventoryOpeningCreatePage />) },
  { path: INVENTORY_OPENING_ROUTE.home.slice(1), element: gate(<InventoryOpeningHomePage />) },
  { path: INVENTORY_OPENING_ROUTE.detail.slice(1), element: gate(<InventoryOpeningDetailPage />) },
  { path: INVENTORY_OPENING_ROUTE.batch.slice(1), element: gate(<InventoryOpeningBatchPage />) },
  { path: INVENTORY_OPENING_ROUTE.batchStatus.slice(1), element: gate(<InventoryOpeningBatchStatusPage />) },
  { path: INVENTORY_OPENING_ROUTE.batchApprovals.slice(1), element: <CapabilityRoute capability={INVENTORY_OPENING_BATCH_APPROVE_CAPABILITY as CapabilityId}>
    <InventoryOpeningBatchApprovalPage /></CapabilityRoute> },
]
