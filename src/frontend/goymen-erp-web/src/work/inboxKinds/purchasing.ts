import type { WorkInboxKind } from './types'

export const PURCHASING_INBOX_KINDS: readonly WorkInboxKind[] = [
  { kind: 'purchasing.order.v1', module: 'purchasing', capability: 'purchasing.order.work-decision' },
  // AG-031: one purpose per line approval step.
  { kind: 'purchasing.order-line-stock.v1', module: 'purchasing', capability: 'purchasing.order-line-stock.work-decision' },
  { kind: 'purchasing.order-line-department.v1', module: 'purchasing', capability: 'purchasing.order-line-department.work-decision' },
  { kind: 'purchasing.order-line-general-manager.v1', module: 'purchasing', capability: 'purchasing.order-line-general-manager.work-decision' },
  { kind: 'purchasing.order-line-second-manager.v1', module: 'purchasing', capability: 'purchasing.order-line-second-manager.work-decision' },
  { kind: 'purchasing.incoming-invoice-variance.v1', module: 'purchasing', capability: 'purchasing.invoice-variance.work-decision' },
  { kind: 'purchasing.goods-receipt-batch.v1', module: 'purchasing', capability: 'purchasing.goods-receipt-batch.work-decision' },
  // WP7
  { kind: 'purchasing.request.v1', module: 'purchasing', capability: 'purchasing.request.work-decision' },
  // SAT-D396: the supplier return cost exception is decided under the order approval permission.
  { kind: 'purchasing.supplier-return-cost-exception.v1', module: 'purchasing', capability: 'purchasing.supplier-return-cost-exception.work-decision' },
  { kind: 'purchasing.service-order.v1', module: 'purchasing', capability: 'purchasing.service-order.work-decision' },
]
