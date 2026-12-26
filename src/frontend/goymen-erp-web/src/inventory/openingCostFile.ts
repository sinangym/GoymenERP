import { API_BASE, inventoryHeaders } from './api'

/**
 * Z-05 (YOL-D92) opening cost file preview: the base-independent part. One line is one position (Mikro stock code (+ class)
 * × location, kg, unit cost per kg, basis). The server lists every faulty line with its number; the file is acceptable only
 * with no issue at all. Nothing is stored; the batch, its approval and the Mikro code resolution wait for the decided key.
 */
export const OPENING_COST_FILE_SOURCE = 'inventory.opening-cost-file.v1'
export const OPENING_COST_FILE_MAXIMUM_BYTES = 8 * 1024 * 1024
export const OPENING_COST_FILE_COLUMNS = ['mikroStockCode', 'stockClass', 'locationCode', 'quantityKg', 'unitCostPerKg', 'basis'] as const

export interface OpeningCostFileLine {
  readonly lineNumber: number
  readonly mikroStockCode: string
  readonly stockClass: string | null
  readonly locationCode: string
  readonly quantityKg: string
  readonly unitCostPerKg: string
  readonly basis: string
}
export interface OpeningCostFileIssue { readonly lineNumber: number; readonly field: string; readonly code: string }
export interface OpeningCostFilePreview {
  readonly fileId: string
  readonly sha256: string
  readonly lineCount: number
  readonly acceptable: boolean
  readonly lines: readonly OpeningCostFileLine[]
  readonly issues: readonly OpeningCostFileIssue[]
}

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)
const exact = (value: Record<string, unknown>, keys: readonly string[]) => Object.keys(value).length === keys.length && keys.every((key) => Object.hasOwn(value, key))
const text = (value: unknown, maximum: number): value is string => typeof value === 'string' && value.trim() !== '' && value.length <= maximum
const lineNumber = (value: unknown): value is number => Number.isSafeInteger(value) && (value as number) >= 2
const decimal = /^\d+(\.\d+)?$/
const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

function decodeLine(value: unknown): OpeningCostFileLine | null {
  if (!object(value) || !exact(value, ['lineNumber', 'mikroStockCode', 'stockClass', 'locationCode', 'quantityKg', 'unitCostPerKg', 'basis'])
    || !lineNumber(value.lineNumber) || !text(value.mikroStockCode, 64) || !(value.stockClass === null || text(value.stockClass, 32))
    || !text(value.locationCode, 64) || typeof value.quantityKg !== 'string' || !/^\d+\.\d{3}$/.test(value.quantityKg)
    || typeof value.unitCostPerKg !== 'string' || !decimal.test(value.unitCostPerKg) || !text(value.basis, 1000)) return null
  return value as unknown as OpeningCostFileLine
}

/** Fails closed: an acceptable file has no issue, line numbers are unique and ordered, a refused line is never also accepted. */
export function decodeOpeningCostFilePreview(value: unknown): OpeningCostFilePreview | null {
  if (!object(value) || !exact(value, ['fileId', 'sha256', 'lineCount', 'acceptable', 'lines', 'issues', 'sourceVersion'])
    || value.sourceVersion !== OPENING_COST_FILE_SOURCE || typeof value.fileId !== 'string' || !uuid.test(value.fileId)
    || typeof value.sha256 !== 'string' || !/^[0-9a-f]{64}$/.test(value.sha256) || !Number.isSafeInteger(value.lineCount)
    || (value.lineCount as number) < 1 || typeof value.acceptable !== 'boolean' || !Array.isArray(value.lines) || !Array.isArray(value.issues)) return null
  const lines: OpeningCostFileLine[] = []
  for (const raw of value.lines) { const line = decodeLine(raw); if (line === null) return null; lines.push(line) }
  const issues: OpeningCostFileIssue[] = []
  for (const raw of value.issues) {
    if (!object(raw) || !exact(raw, ['lineNumber', 'field', 'code']) || !lineNumber(raw.lineNumber) || !text(raw.field, 64) || !text(raw.code, 128)) return null
    issues.push(raw as unknown as OpeningCostFileIssue)
  }
  if (value.acceptable !== (issues.length === 0) || lines.length > (value.lineCount as number)) return null
  for (let index = 1; index < lines.length; index++) if (lines[index].lineNumber <= lines[index - 1].lineNumber) return null
  const refused = new Set(issues.map((issue) => issue.lineNumber))
  if (lines.some((line) => refused.has(line.lineNumber))) return null
  return { fileId: value.fileId, sha256: value.sha256, lineCount: value.lineCount as number, acceptable: value.acceptable, lines, issues }
}

export type OpeningCostFileOutcome =
  | { readonly type: 'previewed'; readonly preview: OpeningCostFilePreview }
  | { readonly type: 'refused'; readonly status: number; readonly code: string | null }
  | { readonly type: 'unknown'; readonly reason: 'offline' | 'network-error' | 'service-unavailable' | 'undecodable' | 'unexpected-status' }

export async function previewOpeningCostFile(companyId: string, fileName: string, contentBase64: string): Promise<OpeningCostFileOutcome> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}/inventory/opening-cost-files/preview`, {
      method: 'POST', cache: 'no-store', headers: { ...inventoryHeaders(companyId), 'Content-Type': 'application/json' },
      body: JSON.stringify({ fileName, content: contentBase64 }),
    })
  } catch { return { type: 'unknown', reason: navigator.onLine ? 'network-error' : 'offline' } }
  let body: unknown = null
  try { body = await response.json() } catch { /* an unreadable body decodes to nothing */ }
  if (response.status === 200) {
    const preview = decodeOpeningCostFilePreview(body)
    return preview === null ? { type: 'unknown', reason: 'undecodable' } : { type: 'previewed', preview }
  }
  if ([400, 401, 403, 415].includes(response.status)) {
    const code = object(body) && typeof body.code === 'string' ? body.code : null
    return { type: 'refused', status: response.status, code }
  }
  return response.status >= 500 ? { type: 'unknown', reason: 'service-unavailable' } : { type: 'unknown', reason: 'unexpected-status' }
}
