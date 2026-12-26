import { useShellState } from '../shell/shellContext'
import { ExportButton } from '../ui/ExportButton'

/** AG-039: the work centre list as a file, narrowed to the location the list is showing. */
export function WorkCenterListExport({ locationId }: { readonly locationId: string | null }) {
  const companyId = useShellState().activeContext?.companyId ?? null
  if (companyId === null) return null
  return <ExportButton companyId={companyId} path="/organization/work-centers/export"
    filters={new URLSearchParams(locationId === null ? {} : { locationId })} />
}
