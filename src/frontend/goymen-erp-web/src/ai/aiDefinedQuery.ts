import type { AiToolCapability } from './aiContract'

export interface OtifQueryFields {
  readonly from: string
  readonly to: string
  readonly page: string
  readonly pageSize: string
}

export const EMPTY_OTIF_QUERY: OtifQueryFields = { from: '', to: '', page: '', pageSize: '' }

/** Exact existing ReportingOtifAiToolV1 v1 schema; no measure selection, totals or client company. */
export function isOtifQueryTool(tool: AiToolCapability | undefined): boolean {
  return tool?.toolId === 'reporting.otif-page.v1' && tool.version === '1'
}

function dateOnly(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value.startsWith('0000')) return false
  const instant = Date.parse(`${value}T00:00:00Z`)
  return Number.isFinite(instant) && new Date(instant).toISOString().slice(0, 10) === value
}

function integer(value: string, maximum: number): number | null {
  if (!/^[1-9]\d{0,9}$/.test(value)) return null
  const parsed = Number(value)
  return Number.isSafeInteger(parsed) && parsed <= maximum ? parsed : null
}

export function buildOtifQueryArguments(fields: OtifQueryFields): Readonly<Record<string, unknown>> | 'invalid' {
  // Bounds mirror ReportingCatalogV1.MaximumPageSize and the native Int32 page contract.
  const page = integer(fields.page, 2147483647)
  const pageSize = integer(fields.pageSize, 500)
  if (!dateOnly(fields.from) || !dateOnly(fields.to) || fields.from > fields.to || page === null || pageSize === null)
    return 'invalid'
  return { from: fields.from, to: fields.to, page, pageSize }
}
