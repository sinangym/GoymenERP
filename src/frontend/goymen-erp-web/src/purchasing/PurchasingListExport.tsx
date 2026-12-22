import { ExportButton } from '../ui/ExportButton'

/** AG-039: the purchase requests or orders as a file, with the filters the list is showing. */
export function PurchasingListExport({ companyId, list, status, supplierPartyId = null }: {
  readonly companyId: string
  readonly list: 'requests' | 'orders'
  readonly status: string | null
  readonly supplierPartyId?: string | null
}) {
  const filters = new URLSearchParams()
  if (status !== null) filters.set('status', status)
  if (supplierPartyId !== null) filters.set('supplierPartyId', supplierPartyId)
  return <ExportButton companyId={companyId} path={`/purchasing/${list}/export`} filters={filters} />
}
