import { ExportButton } from '../../ui/ExportButton'

/** AG-039: the price list list as a file. The list has no filter. */
export function PriceListListExport({ companyId }: { readonly companyId: string }) {
  return <ExportButton companyId={companyId} path="/price-lists/export" filters={new URLSearchParams()} />
}
