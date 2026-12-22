import { ExportButton } from '../ui/ExportButton'
import { buildProductQuery } from './api'
import type { ProductListView } from './listViewState'

/** AG-039: the product list as a file, with the filters and the sort the list is showing. The page size is not part of it: every row goes. */
export function ProductListExport({ companyId, view }: { readonly companyId: string; readonly view: ProductListView }) {
  const filters = new URLSearchParams(buildProductQuery({
    q: view.q,
    lifecycle: view.lifecycle,
    roles: view.roles.length > 0 ? view.roles : undefined,
    roleMatch: view.roles.length > 0 ? view.roleMatch : undefined,
    completeness: view.completeness,
    sort: view.sort,
    direction: view.direction,
  }))
  return <ExportButton companyId={companyId} path="/products/export" filters={filters} />
}
