import { useShellState } from '../shell/shellContext'
import { ExportButton } from '../ui/ExportButton'

/** Each list's export route and the name its server read gives to the one filter the screen offers. */
const LISTS = {
  orders: { path: '/sales/drafts/export', filter: 'approvalState' },
  quotes: { path: '/sales/quotes/export', filter: 'state' },
  requests: { path: '/sales/requests/export', filter: 'state' },
  invoices: { path: '/sales/invoices/list-export', filter: null },
  returns: { path: '/sales/customer-returns/export', filter: 'invoiceId' },
  dispatches: { path: '/sales/dispatches/export', filter: 'state' },
} as const

/** AG-039: a Sales list as a file, with the filter the list is showing. */
export function SalesListExport({ list, filter }: { readonly list: keyof typeof LISTS; readonly filter: string | null }) {
  const context = useShellState().activeContext
  if (context?.scopeMode !== 'single' || context.companyId === null) return null
  const target = LISTS[list]
  const filters = new URLSearchParams()
  if (target.filter !== null && filter !== null) filters.set(target.filter, filter)
  return <ExportButton companyId={context.companyId} path={target.path} filters={filters} />
}
