import { useShellState } from '../shell/shellContext'
import { ExportButton } from '../ui/ExportButton'
import { CUSTOMER_RETURN_TEXT } from './customerReturnText'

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
  // The return export is one server page (D list finding): its refusal names that limit and how to narrow the list.
  const tooLarge = list === 'returns' ? CUSTOMER_RETURN_TEXT.list.exportTooLarge : undefined
  return <ExportButton companyId={context.companyId} path={target.path} filters={filters} tooLargeMessage={tooLarge} />
}
