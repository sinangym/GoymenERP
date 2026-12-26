import { devHeaders, API_BASE } from '../accounting/api'

/** The modules whose lists can be narrowed to the reader's own records (AG-006). */
export type RecordVisibilityModule = 'sales' | 'purchasing' | 'logistics'
const MODULES: readonly string[] = ['sales', 'purchasing', 'logistics']

/** The narrowed modules, or null for any answer that is not exactly the contract. */
export function decodeRecordVisibility(raw: unknown, companyId: string): readonly RecordVisibilityModule[] | null {
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) return null
  const body = raw as Record<string, unknown>
  const { narrowedModules } = body
  return Object.keys(body).length === 2 && body.companyId === companyId && Array.isArray(narrowedModules)
    && narrowedModules.every(value => MODULES.includes(value)) && new Set(narrowedModules).size === narrowedModules.length
    ? narrowedModules as RecordVisibilityModule[] : null
}

/** Null when the scope could not be learned; the caller then says so instead of staying silent. */
export async function fetchRecordVisibility(companyId: string, signal?: AbortSignal): Promise<readonly RecordVisibilityModule[] | null> {
  const response = await fetch(`${API_BASE}/record-visibility`, { credentials: 'same-origin', cache: 'no-store', signal,
    headers: { ...devHeaders(), 'X-Company-Id': companyId } })
  return response.status === 200 ? decodeRecordVisibility(await response.json(), companyId) : null
}
