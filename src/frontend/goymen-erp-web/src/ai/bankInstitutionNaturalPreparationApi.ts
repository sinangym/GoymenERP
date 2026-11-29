import type { ViewOutcome } from '../shell/uiState'
import { API_BASE } from '../settings/discountLimitApi'
import { BANK_PREPARATION_PATH, decodeBankHandoff, type BankPreparationHandoff } from './bankInstitutionPreparation'
export interface BankNaturalRequest { readonly question: string; readonly expectedVersion: string; readonly bankInstitutionId: string | null }
/** No command key: this call prepares data only. The current owner performs the eventual human form submission. */
export async function prepareBankInstitutionFromText(request: BankNaturalRequest, company: string, actor: string, signal?: AbortSignal): Promise<ViewOutcome<BankPreparationHandoff>> {
  const dev = import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'
  let response: Response
  try {
    response = await fetch(`${API_BASE}${BANK_PREPARATION_PATH}/from-text`, { method: 'POST', credentials: 'same-origin', signal,
      headers: { 'Content-Type': 'application/json', 'X-Company-Id': company, ...(dev ? { 'X-Development-User': (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user' } : {}) }, body: JSON.stringify(request) })
  } catch { return signal?.aborted ? { type: 'fence-stale' } : navigator.onLine ? { type: 'network-error' } : { type: 'offline' } }
  if (signal?.aborted) return { type: 'fence-stale' }
  if (response.status !== 200) return { type: 'http', status: response.status }
  try {
    const handoff = decodeBankHandoff(await response.json(), company, actor)
    if (signal?.aborted) return { type: 'fence-stale' }
    return handoff?.proposal.expectedVersion === request.expectedVersion && handoff.proposal.bankInstitutionId === request.bankInstitutionId
      ? { type: 'ok-single', data: handoff } : { type: 'malformed' }
  } catch { return { type: 'malformed' } }
}
