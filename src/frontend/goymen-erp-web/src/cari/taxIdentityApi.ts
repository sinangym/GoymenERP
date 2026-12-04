/**
 * AT-009 transport — `…/counterparties/{partyId}/tax-identity` (GET view, POST duplicate probe, PUT enter,
 * PUT change-request, PUT change-request/decision), and the foreign identity commands beside it (KIM-D73 entry,
 * KIM-D80 change-request and its decision).
 *
 * Same thin hand-written shape as ./contactInformationApi.ts. The reads send the client-contract declaration and the
 * selected company, and deliberately do NOT move the command-readiness slot: the card's own detail read owns that,
 * and a failing side panel must not close (or open) the write gate for the account-status and contact commands.
 * The three commands go through `putVersionedCommand`, so they share its gate, its lossless PARTY-version fence, its
 * exact-204 rule and its "no acknowledgment = unknown outcome" rule.
 */

import { API_BASE, contractRequestHeader } from './clientContract'
import { putVersionedCommand, type CommandContext, type CommandOutcome, type ReplayableFailures } from './commandApi'
import {
  TAX_PROBLEM_CODE,
  decodeForeignTaxDuplicateCheck,
  decodeTaxDuplicateCheck,
  decodeTaxIdentityView,
  taxIdentityPath,
  taxProblemCodeOf,
  type ForeignChangeOperation,
  type ForeignTaxDuplicateCheck,
  type TaxDuplicateCheck,
  type TaxIdentityView,
} from './taxIdentity'

const DEV_USER = (import.meta.env.VITE_DEV_USER as string | undefined) ?? 'company-a-user'
const DEV_IDENTITY_ENABLED =
  import.meta.env.DEV || import.meta.env.VITE_BOOTSTRAP_IDENTITY_ENABLED === 'true'

function devHeaders(): Record<string, string> {
  return DEV_IDENTITY_ENABLED ? { 'X-Development-User': DEV_USER } : {}
}

export type TaxReadOutcome<T> =
  | { readonly type: 'ok'; readonly data: T }
  | { readonly type: 'http'; readonly status: number; readonly code: string | null }
  | { readonly type: 'malformed' }
  | { readonly type: 'offline' }
  | { readonly type: 'network-error' }
  | { readonly type: 'aborted' }

async function getJson<T>(
  path: string,
  companyId: string,
  decode: (raw: unknown) => T | null,
  signal?: AbortSignal,
): Promise<TaxReadOutcome<T>> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}${path}`, {
      headers: { ...devHeaders(), ...contractRequestHeader(), 'X-Company-Id': companyId },
      signal,
    })
  } catch (error) {
    if (signal?.aborted) return { type: 'aborted' }
    if (!navigator.onLine) return { type: 'offline' }
    if (error instanceof TypeError) return { type: 'network-error' }
    throw error
  }

  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'aborted' }
    body = null
  }

  if (response.status !== 200) return { type: 'http', status: response.status, code: taxProblemCodeOf(body) }
  const data = decode(body)
  return data === null ? { type: 'malformed' } : { type: 'ok', data }
}

async function postJson<T>(
  path: string,
  companyId: string,
  payload: unknown,
  decode: (raw: unknown) => T | null,
  signal?: AbortSignal,
): Promise<TaxReadOutcome<T>> {
  let response: Response
  try {
    response = await fetch(`${API_BASE}${path}`, {
      method: 'POST',
      headers: {
        ...devHeaders(),
        ...contractRequestHeader(),
        'X-Company-Id': companyId,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(payload),
      signal,
    })
  } catch (error) {
    if (signal?.aborted) return { type: 'aborted' }
    if (!navigator.onLine) return { type: 'offline' }
    if (error instanceof TypeError) return { type: 'network-error' }
    throw error
  }

  let body: unknown = null
  try {
    body = await response.json()
  } catch {
    if (signal?.aborted) return { type: 'aborted' }
    body = null
  }

  if (response.status !== 200) return { type: 'http', status: response.status, code: taxProblemCodeOf(body) }
  const data = decode(body)
  return data === null ? { type: 'malformed' } : { type: 'ok', data }
}

export function fetchTaxIdentity(
  partyId: string,
  companyId: string,
  signal?: AbortSignal,
): Promise<TaxReadOutcome<TaxIdentityView>> {
  return getJson(taxIdentityPath(partyId), companyId, (raw) => decodeTaxIdentityView(raw, { partyId, companyId }), signal)
}

/** The duplicate warning for a candidate number, before it is saved. */
export function checkTaxIdentityDuplicates(
  partyId: string,
  companyId: string,
  number: string,
  signal?: AbortSignal,
): Promise<TaxReadOutcome<TaxDuplicateCheck>> {
  return postJson(
    `${taxIdentityPath(partyId)}/duplicates`,
    companyId,
    { taxIdentityNumber: number },
    (raw) => decodeTaxDuplicateCheck(raw, number),
    signal,
  )
}

const replayable = (...codes: string[]): ReplayableFailures =>
  new Map([
    [404, new Set<string>([TAX_PROBLEM_CODE.notFound])],
    [409, new Set<string>([TAX_PROBLEM_CODE.versionConflict, ...codes])],
  ])

const foreignTaxIdentityPath = (partyId: string) =>
  `/counterparties/${encodeURIComponent(partyId)}/foreign-tax-identity`

/** First entry; `expectedVersion` is the PARTY version of the read the form opened on. */
export function enterTaxIdentity(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  taxIdentityNumber: string,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    taxIdentityPath(partyId),
    context,
    expectedVersion,
    { taxIdentityNumber },
    signal,
    replayable(TAX_PROBLEM_CODE.requiresApproval, TAX_PROBLEM_CODE.kindConflict),
  )
}

export function requestTaxIdentityChange(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  proposedTaxIdentityNumber: string,
  reason: string,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `${taxIdentityPath(partyId)}/change-request`,
    context,
    expectedVersion,
    { proposedTaxIdentityNumber, reason },
    signal,
    replayable(TAX_PROBLEM_CODE.notSet, TAX_PROBLEM_CODE.unchanged, TAX_PROBLEM_CODE.changePending),
  )
}

export function decideTaxIdentityChange(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  changeRequestId: string,
  decision: 'approve' | 'reject',
  note: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `${taxIdentityPath(partyId)}/change-request/decision`,
    context,
    expectedVersion,
    { changeRequestId, decision, note },
    signal,
    replayable(TAX_PROBLEM_CODE.changeNotPending, TAX_PROBLEM_CODE.changeStale, TAX_PROBLEM_CODE.selfDecision),
  )
}

/** KIM-D62: set, change or clear (null) the tax office; `expectedVersion` is the PARTY version of the read. */
export function updateTaxOffice(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  taxOffice: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `/counterparties/${encodeURIComponent(partyId)}/tax-office`,
    context,
    expectedVersion,
    { taxOffice },
    signal,
    replayable(TAX_PROBLEM_CODE.taxOfficeRequiresTaxIdentity),
  )
}

/** Native pre-create warning read; no Party id exists and no card is selected or linked. */
export function checkCreateTaxIdentityDuplicates(companyId:string,number:string,signal?:AbortSignal):Promise<TaxReadOutcome<TaxDuplicateCheck>> {
  return postJson('/counterparties/tax-identity/duplicates',companyId,{taxIdentityNumber:number},raw=>{
    if(typeof raw!=='object' || raw===null || Array.isArray(raw) || Object.keys(raw).sort().join(',')!=='duplicates,kind,taxIdentityNumber')return null
    if(!('duplicates' in raw) || !Array.isArray(raw.duplicates) || !raw.duplicates.every(row=>typeof row==='object' && row!==null && !Array.isArray(row) && Object.keys(row).sort().join(',')==='accountIsActive,code,legalName,partyId'))return null
    const result=decodeTaxDuplicateCheck(raw,number)
    return result!==null && result.duplicates.length<=20 && new Set(result.duplicates.map(row=>row.partyId.toLowerCase())).size===result.duplicates.length
      && result.duplicates.every(row=>row.partyId.length===36)?result:null
  },signal)
}

/**
 * KIM-D73 warning read for a foreign country + number (on the card before saving, or before a party exists): other
 * cards of the selected company carrying the same pair. The pair travels only in the JSON body.
 */
export function checkForeignTaxIdentityDuplicates(
  companyId: string,
  countryCode: string,
  taxNumber: string,
  signal?: AbortSignal,
): Promise<TaxReadOutcome<ForeignTaxDuplicateCheck>> {
  return postJson(
    '/counterparties/foreign-tax-identity/duplicates',
    companyId,
    { countryCode, taxNumber },
    (raw) => decodeForeignTaxDuplicateCheck(raw, { countryCode, taxNumber }),
    signal,
  )
}

/**
 * KIM-D73 first entry while the party carries no foreign number; `expectedVersion` is the PARTY version of the read.
 * KIM-D77: `taxNumber` is null when unknown (the country alone), and may later be added to the stored country.
 */
export function enterForeignTaxIdentity(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  countryCode: string,
  taxNumber: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    foreignTaxIdentityPath(partyId),
    context,
    expectedVersion,
    { countryCode, taxNumber },
    signal,
    replayable(TAX_PROBLEM_CODE.foreignRequiresApproval, TAX_PROBLEM_CODE.kindConflict),
  )
}

/**
 * KIM-D80: ask for a change (`countryCode` required, `taxNumber` null when unknown) or a removal (both null) of the
 * stored foreign identity, with a reason; `expectedVersion` is the PARTY version of the read. Nothing moves until
 * another person approves it.
 */
export function requestForeignTaxIdentityChange(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  operation: ForeignChangeOperation,
  countryCode: string | null,
  taxNumber: string | null,
  reason: string,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `${foreignTaxIdentityPath(partyId)}/change-request`,
    context,
    expectedVersion,
    { operation, countryCode, taxNumber, reason },
    signal,
    replayable(
      TAX_PROBLEM_CODE.notSet,
      TAX_PROBLEM_CODE.kindConflict,
      TAX_PROBLEM_CODE.unchanged,
      TAX_PROBLEM_CODE.changePending,
      TAX_PROBLEM_CODE.foreignNumberEntryIsDirect,
    ),
  )
}

/** KIM-D80: another person approves or rejects the pending foreign identity request once. */
export function decideForeignTaxIdentityChange(
  context: CommandContext,
  partyId: string,
  expectedVersion: string,
  changeRequestId: string,
  decision: 'approve' | 'reject',
  note: string | null,
  signal?: AbortSignal,
): Promise<CommandOutcome<null>> {
  return putVersionedCommand(
    `${foreignTaxIdentityPath(partyId)}/change-request/decision`,
    context,
    expectedVersion,
    { changeRequestId, decision, note },
    signal,
    replayable(TAX_PROBLEM_CODE.changeNotPending, TAX_PROBLEM_CODE.changeStale, TAX_PROBLEM_CODE.selfDecision),
  )
}
