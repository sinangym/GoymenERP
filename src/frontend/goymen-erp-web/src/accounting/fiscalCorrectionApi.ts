import { financePolicyShape as S } from '../settings/financePolicyContract'
import type { ViewOutcome } from '../shell/uiState'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { ACCOUNTING_BASE, devHeaders } from './api'
import { parseAmountInput } from '../finance/decimalText'
export interface CorrectionOriginSelection { readonly classificationVersion: string; readonly purpose: string; readonly proofDigest: string }
export interface CorrectionOriginProof { readonly selection: CorrectionOriginSelection; readonly quantity: string; readonly net: string; readonly previouslyCorrectedQuantity: string; readonly previouslyCorrectedValue: string }
export interface CorrectionCandidate { readonly sourceId: string; readonly sourceLineId: string; readonly sourceVersion: string; readonly journalId: string; readonly invoiceNumber: string | null; readonly sourceLineNumber: number; readonly sourceQuantity: string; readonly unitId: string; readonly currentPurpose: string; readonly origin?: CorrectionOriginSelection }
export interface CorrectionSelection { readonly sourceId: string; readonly sourceLineId: string; readonly expectedSourceVersion: string; readonly quantity: string; readonly targetPurpose: string; readonly origin?: CorrectionOriginSelection }
export interface CorrectionSource { readonly companyId: string; readonly sourceId: string; readonly sourceLineId: string; readonly sourceVersion: string; readonly journalId: string; readonly sourceLineNumber: number; readonly sourceQuantity: string; readonly sourceNet: string; readonly selectedQuantity: string; readonly selectedValue: string; readonly previouslyCorrectedQuantity: string; readonly previouslyCorrectedValue: string; readonly currencyId: string; readonly moneyScale: number; readonly currentPurpose: string; readonly targetPurpose: string; readonly currentAccountId: string; readonly targetAccountId: string; readonly targetMappingVersion: string; readonly preparationVersion: string; readonly origin?: CorrectionOriginProof }
export interface FiscalCorrection { readonly proposalId: string; readonly version: string; readonly status: 'Pending' | 'Approved' | 'Rejected'; readonly source: CorrectionSource; readonly periodId: string; readonly accountingDate: string; readonly reason: string; readonly preparedBy: string; readonly preparedAtUtc: string; readonly decidedBy: string | null; readonly decidedAtUtc: string | null; readonly decisionReason: string | null; readonly correctionJournalId: string | null; readonly externalReconciliationState: 'ExternalProofPending'; readonly originalCorrelationId: string }
export interface CorrectionPage<T> { readonly items: readonly T[]; readonly nextOffset: number | null }
export interface CorrectionCommand { readonly action: 'propose' | 'decide'; readonly id: string | null; readonly body: object }
const base = `${ACCOUNTING_BASE}/fiscal-corrections`
const version = (x: unknown): x is string => typeof x === 'string' && /^[1-9][0-9]{0,18}$/.test(x) && BigInt(x) <= 9223372036854775807n
const decimal = (x: unknown): x is string => typeof x === 'string' && /^(?:0|[1-9][0-9]*)(?:\.[0-9]+)?$/.test(x)
const purpose = (x: unknown): x is string => x === 'production-input' || x === 'resale'
function originSelection(x: unknown): x is CorrectionOriginSelection {
  return S.object(x) && S.exact(x,['classificationVersion','purpose','proofDigest']) && version(x.classificationVersion) && purpose(x.purpose)
    && typeof x.proofDigest === 'string' && /^[0-9a-f]{64}$/.test(x.proofDigest)
}
function originProof(x: unknown): x is CorrectionOriginProof {
  return S.object(x) && S.exact(x,['selection','quantity','net','previouslyCorrectedQuantity','previouslyCorrectedValue']) && originSelection(x.selection)
    && ['quantity','net','previouslyCorrectedQuantity','previouslyCorrectedValue'].every(k => decimal(x[k]))
}
export const correctionCandidateKey = (row: CorrectionCandidate) => `${row.sourceId}:${row.sourceLineId}${row.origin ? ':' + row.origin.proofDigest : ''}`

export function decodeCorrectionSource(raw: unknown, company: string): CorrectionSource | null {
  if (!S.object(raw) || !S.exact(raw, ['companyId','sourceId','sourceLineId','sourceVersion','journalId','sourceLineNumber','sourceQuantity','sourceNet','selectedQuantity','selectedValue','previouslyCorrectedQuantity','previouslyCorrectedValue','currencyId','moneyScale','currentPurpose','targetPurpose','currentAccountId','targetAccountId','targetMappingVersion','preparationVersion',...(Object.hasOwn(raw,'origin')?['origin']:[])])
    || raw.companyId !== company || !['sourceId','sourceLineId','journalId','currencyId','currentAccountId','targetAccountId'].every(k => S.guid(raw[k]))
    || !version(raw.sourceVersion) || !version(raw.targetMappingVersion) || !Number.isSafeInteger(raw.sourceLineNumber) || Number(raw.sourceLineNumber) < 1
    || !Number.isSafeInteger(raw.moneyScale) || Number(raw.moneyScale) < 0 || Number(raw.moneyScale) > 28
    || !['sourceQuantity','sourceNet','selectedQuantity','selectedValue','previouslyCorrectedQuantity','previouslyCorrectedValue'].every(k => decimal(raw[k]))
    || !purpose(raw.currentPurpose) || !purpose(raw.targetPurpose) || raw.currentPurpose === raw.targetPurpose
    || raw.currentAccountId === raw.targetAccountId || typeof raw.preparationVersion !== 'string' || !/^[0-9a-f]{64}$/.test(raw.preparationVersion)) return null
  if (Object.hasOwn(raw,'origin') && (!originProof(raw.origin) || raw.origin.selection.purpose !== raw.currentPurpose)) return null
  return raw as unknown as CorrectionSource
}
export function decodeFiscalCorrection(raw: unknown, company: string): FiscalCorrection | null {
  if (!S.object(raw) || !S.exact(raw, ['proposalId','version','status','source','periodId','accountingDate','reason','preparedBy','preparedAtUtc','decidedBy','decidedAtUtc','decisionReason','correctionJournalId','externalReconciliationState','originalCorrelationId'])
    || !S.guid(raw.proposalId) || !version(raw.version) || !S.guid(raw.periodId) || !S.date(raw.accountingDate) || !S.text(raw.reason)
    || !S.guid(raw.preparedBy) || !S.utc(raw.preparedAtUtc) || !S.text(raw.originalCorrelationId) || raw.externalReconciliationState !== 'ExternalProofPending'
    || decodeCorrectionSource(raw.source, company) === null) return null
  if (raw.status === 'Pending' ? raw.version !== '1' || raw.decidedBy !== null || raw.decidedAtUtc !== null || raw.correctionJournalId !== null
    : (raw.status !== 'Approved' && raw.status !== 'Rejected') || raw.version !== '2' || !S.guid(raw.decidedBy) || raw.decidedBy.toLowerCase() === String(raw.preparedBy).toLowerCase()
      || !S.utc(raw.decidedAtUtc) || !S.text(raw.decisionReason) || (raw.status === 'Approved' ? !S.guid(raw.correctionJournalId) : raw.correctionJournalId !== null)) return null
  return raw as unknown as FiscalCorrection
}
function decodeCandidates(raw: unknown): CorrectionPage<CorrectionCandidate> | null {
  if (!S.object(raw) || !S.exact(raw, ['items','nextOffset']) || !(raw.nextOffset === null || Number.isSafeInteger(raw.nextOffset) && Number(raw.nextOffset) > 0) || !Array.isArray(raw.items)) return null
  if (!raw.items.every(x => S.object(x) && S.exact(x, ['sourceId','sourceLineId','sourceVersion','journalId','invoiceNumber','sourceLineNumber','sourceQuantity','unitId','currentPurpose',...(Object.hasOwn(x,'origin')?['origin']:[])]) && S.guid(x.sourceId) && S.guid(x.sourceLineId) && version(x.sourceVersion) && S.guid(x.journalId) && (x.invoiceNumber === null || S.text(x.invoiceNumber)) && Number.isSafeInteger(x.sourceLineNumber) && Number(x.sourceLineNumber) > 0 && decimal(x.sourceQuantity) && S.guid(x.unitId) && purpose(x.currentPurpose) && (!Object.hasOwn(x,'origin') || originSelection(x.origin) && x.origin.purpose === x.currentPurpose))) return null
  return raw as unknown as CorrectionPage<CorrectionCandidate>
}
async function read<T>(company: string, path: string, decode: (raw: unknown) => T | null, signal?: AbortSignal, body?: object): Promise<ViewOutcome<T>> {
  try { const response = await fetch(base + path, { method: body === undefined ? 'GET' : 'POST', credentials: 'same-origin', cache: 'no-store', signal, headers: { ...devHeaders(), 'X-Company-Id': company, ...(body === undefined ? {} : { 'Content-Type':'application/json' }) }, ...(body === undefined ? {} : { body: JSON.stringify(body) }) });
    if (signal?.aborted) return { type:'fence-stale' }; if (response.status !== 200) return { type:'http', status:response.status }
    const data = decode(await response.json()); return signal?.aborted ? { type:'fence-stale' } : data === null ? { type:'malformed' } : { type:'ok-single',data }
  } catch { return signal?.aborted ? { type:'fence-stale' } : navigator.onLine ? { type:'network-error' } : { type:'offline' } }
}
export const fetchCorrectionCandidates = (company: string, offset: number, signal?: AbortSignal) => read(company, `/sources?offset=${offset}`, decodeCandidates, signal)
export const previewCorrection = (company: string, selection: CorrectionSelection, signal?: AbortSignal) => read(company, '/preview', raw => decodeCorrectionSource(raw,company), signal, selection)
export const fetchCorrectionPage = (company: string, offset: number, signal?: AbortSignal) => read(company, `/pending?offset=${offset}`, raw => {
  if (!S.object(raw) || !S.exact(raw,['items','nextOffset']) || !Array.isArray(raw.items) || !(raw.nextOffset === null || Number.isSafeInteger(raw.nextOffset) && Number(raw.nextOffset) > 0)) return null
  const rows = raw.items.map(x => decodeFiscalCorrection(x,company)); return rows.some(x => x === null) ? null : { items: rows as FiscalCorrection[], nextOffset: raw.nextOffset as number|null }
}, signal)
export function correctionSelection(row: CorrectionCandidate, input: string): CorrectionSelection | null {
  const parsed = parseAmountInput(input); return parsed.ok ? { sourceId: row.sourceId, sourceLineId: row.sourceLineId, expectedSourceVersion: row.sourceVersion, quantity: parsed.wire, targetPurpose: row.currentPurpose === 'resale' ? 'production-input' : 'resale', ...(row.origin ? { origin: row.origin } : {}) } : null
}
export function acceptsCorrectionCommand(raw: unknown): raw is CorrectionCommand {
  if (!S.object(raw) || !S.exact(raw,['action','id','body']) || !S.object(raw.body)) return false
  if (raw.action === 'decide') return S.guid(raw.id) && S.exact(raw.body,['expectedVersion','approve','reason']) && version(raw.body.expectedVersion) && typeof raw.body.approve === 'boolean' && S.text(raw.body.reason)
  if (raw.action !== 'propose' || raw.id !== null || !S.exact(raw.body,['proposalId','selection','expectedPreparationVersion','periodId','accountingDate','reason']) || !S.object(raw.body.selection)) return false
  const s=raw.body.selection
  return S.guid(raw.body.proposalId) && S.guid(raw.body.periodId) && S.date(raw.body.accountingDate) && S.text(raw.body.reason) && typeof raw.body.expectedPreparationVersion === 'string' && /^[0-9a-f]{64}$/.test(raw.body.expectedPreparationVersion)
    && S.exact(s,['sourceId','sourceLineId','expectedSourceVersion','quantity','targetPurpose',...(Object.hasOwn(s,'origin')?['origin']:[])]) && S.guid(s.sourceId) && S.guid(s.sourceLineId) && version(s.expectedSourceVersion) && decimal(s.quantity) && purpose(s.targetPurpose) && (!Object.hasOwn(s,'origin') || originSelection(s.origin) && s.origin.purpose !== s.targetPurpose)
}
export async function sendCorrection(company: string, request: CorrectionCommand, key: string, reportAmbiguousAuthBoundary?: (status: 403) => void): Promise<CommandOutcome<FiscalCorrection>> {
  try { const response=await fetch(base+(request.action==='propose'?'/':`/${encodeURIComponent(request.id??'')}/decision`), {method:'POST',credentials:'same-origin',cache:'no-store',headers:{...devHeaders(),'X-Company-Id':company,'Content-Type':'application/json','Idempotency-Key':key},body:JSON.stringify(request.body)})
    if(response.status>=500 || response.status<400 && response.status!==200)return {type:'unknown',reason:'server'}
    // The native owner revalidates release authority after its transaction commits.
    // A 403 cannot settle this attempt: retain the original key for native receipt replay.
    if(response.status===403){reportAmbiguousAuthBoundary?.(403);return {type:'unknown',reason:'unexpected'}}
    if(response.status!==200)return {type:'refused',status:response.status,code:null,companyId:null,groupCode:null,replayed:false}
    const raw:unknown=await response.json(); if(!S.object(raw)||!S.exact(raw,['proposal','isReplay','originalCorrelationId'])||typeof raw.isReplay!=='boolean'||!S.text(raw.originalCorrelationId))return {type:'unknown',reason:'unexpected'}
    const data=decodeFiscalCorrection(raw.proposal,company); return data===null?{type:'unknown',reason:'unexpected'}:{type:'applied',data,replayed:raw.isReplay}
  }catch{return {type:'unknown',reason:navigator.onLine?'network-error':'offline'}}
}

export const fetchCorrection = (company: string, id: string, signal?: AbortSignal) => read(company, `/${encodeURIComponent(id)}`, raw => decodeFiscalCorrection(raw,company), signal)
