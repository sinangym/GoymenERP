import { salesAllocationDetailPath, salesDetailPath } from '../sales/capabilities'

/**
 * YOL-D144: where a report's link cell leads (report id → column id → path builder). The builder gets the cell value and a reader
 * of the same row's other cells; it returns null when the row cannot name the record (no link, the plain cell stays). The target
 * screen measures its own capability: a link grants nothing.
 */
type LinkBuilder = (value: string, cell: (columnId: string) => string | null) => string | null

const LINKS: Readonly<Record<string, Readonly<Record<string, LinkBuilder>>>> = {
  // The sales order an allocation belongs to, opened on its allocation tab with the label searched (KLN-D117 route).
  'ready-stock': {
    salesOrderId: (orderId, cell) => {
      const labelCode = cell('labelCode')
      return labelCode === null ? null : salesAllocationDetailPath(orderId, labelCode)
    },
  },
  // YOL-D143: the sales order of a shipment report line (its detail; the order screen measures its own read).
  shipments: {
    orderId: (orderId) => salesDetailPath(orderId),
  },
}

export function cellLink(reportId: string, columnId: string, value: string, cell: (columnId: string) => string | null): string | null {
  return LINKS[reportId]?.[columnId]?.(value, cell) ?? null
}
