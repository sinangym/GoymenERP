/**
 * KIM-D63: the card's completeness for an official document and the activation of a draft cari (closed permission
 * counterparty.parties.activate, granted to no one by default). Server-owned rule; the screen only shows it.
 */
import { API_BASE, contractRequestHeader } from './clientContract'
import { devHeaders, NO_REPLAYABLE_FAILURE, postCommand, type CommandContext, type CommandOutcome } from './commandApi'

export const DRAFT_ACTIVATE_CAPABILITY = 'cari.parties.activate'
export const COMPLETENESS_FIELDS = ['accountActive', 'legalName', 'taxIdentity', 'address', 'iban', 'activation'] as const
export type CompletenessField = (typeof COMPLETENESS_FIELDS)[number]
export interface Completeness {
  readonly outcome: 1 | 2
  readonly state: 1 | 2 | 3
  readonly partyVersion: string
  readonly missing: readonly CompletenessField[]
}

const object = (value: unknown): value is Record<string, unknown> => typeof value === 'object' && value !== null && !Array.isArray(value)

export function decodeCompleteness(raw: unknown): Completeness | null {
  if (!object(raw) || Object.keys(raw).sort().join(',') !== 'missing,outcome,partyVersion,state') return null
  if ((raw.outcome !== 1 && raw.outcome !== 2) || (raw.state !== 1 && raw.state !== 2 && raw.state !== 3)
    || typeof raw.partyVersion !== 'string' || !/^[1-9]\d{0,18}$/.test(raw.partyVersion) || !Array.isArray(raw.missing)
    || !raw.missing.every((field) => (COMPLETENESS_FIELDS as readonly unknown[]).includes(field))) return null
  if ((raw.outcome === 1) !== (raw.missing.length === 0)) return null
  return raw as unknown as Completeness
}

export type CompletenessRead =
  | { readonly type: 'ok'; readonly data: Completeness }
  | { readonly type: 'http'; readonly status: number }
  | { readonly type: 'malformed' | 'network-error' }

export async function fetchCompleteness(companyId: string, partyId: string, signal?: AbortSignal): Promise<CompletenessRead> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}/counterparties/${encodeURIComponent(partyId)}/completeness/official-document`, {
      headers: { ...devHeaders(), ...contractRequestHeader(), 'X-Company-Id': companyId }, signal,
    })
  } catch { return { type: 'network-error' } }
  if (response.status !== 200) return { type: 'http', status: response.status }
  try {
    const data = decodeCompleteness(await response.json())
    return data === null ? { type: 'malformed' } : { type: 'ok', data }
  } catch { return { type: 'malformed' } }
}

export function activateDraft(context: CommandContext, partyId: string, expectedVersion: string, reason: string,
  signal?: AbortSignal): Promise<CommandOutcome<{ partyVersion: string }>> {
  return postCommand(`/counterparties/${encodeURIComponent(partyId)}/draft-activation`, context,
    { expectedVersion: Number(expectedVersion), reason },
    (raw) => object(raw) && Object.keys(raw).length === 1 && typeof raw.partyVersion === 'string' ? { partyVersion: raw.partyVersion } : null,
    NO_REPLAYABLE_FAILURE, signal, 200)
}
