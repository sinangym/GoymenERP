import { ExportButton } from '../ui/ExportButton'

/** AG-039: the loading instruction list as a file, with the status the list is showing. */
export function InstructionListExport({ companyId, status }: { readonly companyId: string | null; readonly status: string | null }) {
  if (companyId === null) return null
  return <ExportButton companyId={companyId} path="/logistics/loading-instructions/export"
    filters={new URLSearchParams(status === null ? {} : { status })} />
}
