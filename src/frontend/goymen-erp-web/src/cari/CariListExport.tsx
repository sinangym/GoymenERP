import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { ExportButton } from '../ui/ExportButton'
import { buildCounterpartyQuery } from './api'
import { contractRequestHeader } from './clientContract'
import type { CariListView } from './listViewState'

/** KLN-D158: a control of its own; reading the list does not show it. The server asks both permissions again. */
const CARI_LIST_EXPORT_CAPABILITY = 'cari.parties.export'

/** AG-039: the Cari list as a file, with the filters and the sort the list is showing. The page size is not part of it: every row goes. */
export function CariListExport({ companyId, view }: { readonly companyId: string; readonly view: CariListView }) {
  const shell = useShellState()
  if (!hasCapability(shell, CARI_LIST_EXPORT_CAPABILITY)) return null
  const filters = new URLSearchParams(buildCounterpartyQuery({
    q: view.q,
    kind: view.kind === '' ? undefined : view.kind,
    role: view.roles.length > 0 ? view.roles : undefined,
    roleMatch: view.roles.length > 1 ? view.roleMatch : undefined,
    addressCity: view.addressCity,
    addressDistrict: view.addressDistrict,
    addressType: view.addressType === '' ? undefined : view.addressType,
    partyState: view.partyState,
    accountState: view.accountState,
    responsibleToMe: view.responsibleToMe,
    sort: view.sort,
    direction: view.direction,
  }))
  return <ExportButton companyId={companyId} path="/counterparties/export" filters={filters} headers={contractRequestHeader()} />
}
