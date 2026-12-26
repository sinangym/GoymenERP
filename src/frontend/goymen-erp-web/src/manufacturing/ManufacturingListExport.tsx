import { ExportButton } from '../ui/ExportButton'

/** AG-039: the three production lists as files, with the one filter each list is showing (none for "all"). */
export function ManufacturingListExport({ companyId, list, status, year }: {
  readonly companyId: string
  readonly list: 'orders' | 'plans' | 'scrap-prices'
  readonly status?: string | null
  readonly year?: number
}) {
  const filters = new URLSearchParams()
  if (status != null) filters.set('status', status)
  if (year !== undefined) filters.set('year', String(year))
  return <ExportButton companyId={companyId} path={`/manufacturing/${list}/export`} filters={filters} />
}
