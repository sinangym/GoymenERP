import { API_BASE, purchasingHeaders } from './api'
import { isPurchasingGuid as guid, isPurchasingVersion as version } from './contract'
import { invoiceQuantity } from './incomingInvoiceContract'
import { isDateOnly } from '../finance/dateOnly'
import { hasExactKeys } from '../finance/wireShape'
import { post, type AdjustmentOutcome } from './receiptAdjustmentApi'
import type { ViewOutcome } from '../shell/uiState'
export interface ServiceControlSubject { readonly acceptanceId: string; readonly acceptanceLineId: string; readonly expectedAcceptanceVersion: string; readonly kind: 1 }
export interface ServiceControlRequest { readonly controlId: string; readonly expectedVersion: '0'; readonly subject: ServiceControlSubject; readonly decision: 1 | 2; readonly reason: string }
export interface ServiceControlBinding { readonly company: string; readonly actor: string; readonly subject: ServiceControlSubject }
export interface ServiceControlFacts {
 readonly companyId: string; readonly acceptanceId: string; readonly acceptanceLineId: string; readonly acceptanceVersion: string;
 readonly serviceTypeId: string; readonly serviceTypeVersion: string; readonly unitId: string; readonly unitCode: string; readonly unitProfileId: string;
 readonly unitProfileVersion: string; readonly quantityScale: number; readonly quantity: string; readonly businessDate: string; readonly occurredAtUtc: string;
 readonly recordedBy: string; readonly documentId: string; readonly documentVersion: string; readonly documentSha256: string; readonly sourceLineId: string; readonly occurrenceReason: string | null
}
export interface ServiceControlRecord { readonly version: '1'; readonly request: ServiceControlRequest; readonly facts: ServiceControlFacts; readonly controlledBy: string; readonly controlledAtUtc: string }
const base = `${API_BASE}/purchasing/unordered-service-controls`
const rec = (v: unknown): v is Record<string, unknown> => typeof v === 'object' && v !== null && !Array.isArray(v)
const text = (v: unknown): v is string => typeof v === 'string' && v.trim() !== '' && v === v.trim()
const instant = (v: unknown): v is string => typeof v === 'string' && /(?:Z|\+00:00)$/.test(v) && Number.isFinite(Date.parse(v))
const same = (a: unknown, b: unknown): boolean => a === b || rec(a) && rec(b) && Object.keys(a).length === Object.keys(b).length && Object.keys(a).every(k => Object.hasOwn(b,k) && same(a[k],b[k]))
const keys = ['companyId','acceptanceId','acceptanceLineId','acceptanceVersion','serviceTypeId','serviceTypeVersion','unitId','unitCode','unitProfileId','unitProfileVersion','quantityScale','quantity','businessDate','occurredAtUtc','recordedBy','documentId','documentVersion','documentSha256','sourceLineId','occurrenceReason']
export function decodeServiceControlFacts(v: unknown, b: ServiceControlBinding): ServiceControlFacts | null {
 if (!rec(v) || !hasExactKeys(v,keys) || v.companyId !== b.company || v.acceptanceId !== b.subject.acceptanceId || v.acceptanceLineId !== b.subject.acceptanceLineId
   || v.acceptanceVersion !== b.subject.expectedAcceptanceVersion || !version(v.acceptanceVersion)
   || !['serviceTypeId','unitId','unitProfileId','documentId'].every(k => guid(v[k])) || !version(v.serviceTypeVersion) || !version(v.unitProfileVersion) || !version(v.documentVersion)
   || !text(v.unitCode) || !text(v.recordedBy) || !text(v.sourceLineId) || typeof v.businessDate !== 'string' || !isDateOnly(v.businessDate) || !instant(v.occurredAtUtc)
   || !Number.isSafeInteger(v.quantityScale) || (v.quantityScale as number) < 0 || (v.quantityScale as number) > 6 || !invoiceQuantity(v.quantity)
   || (v.quantity.split('.')[1]?.length ?? 0) > (v.quantityScale as number) || typeof v.documentSha256 !== 'string' || !/^[0-9a-fA-F]{64}$/.test(v.documentSha256)
   || v.occurrenceReason !== null && typeof v.occurrenceReason !== 'string') return null
 return v as unknown as ServiceControlFacts
}
function decodeRecord(v: unknown, b: ServiceControlBinding): ServiceControlRecord | null {
 if (!rec(v) || !hasExactKeys(v,['version','request','facts','controlledBy','controlledAtUtc']) || v.version !== '1' || !rec(v.request)
   || !hasExactKeys(v.request,['controlId','expectedVersion','subject','decision','reason']) || !guid(v.request.controlId) || v.request.expectedVersion !== '0'
   || !same(v.request.subject,b.subject) || ![1,2].includes(v.request.decision as number) || !text(v.request.reason) || v.request.reason.length > 900
   || !text(v.controlledBy) || !instant(v.controlledAtUtc) || decodeServiceControlFacts(v.facts,b) === null) return null
 return v as unknown as ServiceControlRecord
}
export async function fetchServiceControlPreview(b: ServiceControlBinding, signal: AbortSignal): Promise<ViewOutcome<ServiceControlFacts>> {
 try {
  const response = await fetch(`${base}/preview`, { method:'POST',headers:{...purchasingHeaders(b.company),'Content-Type':'application/json'},body:JSON.stringify(b.subject),signal,cache:'no-store' })
  if(response.status!==200)return {type:'http',status:response.status}
  const decoded=decodeServiceControlFacts(await response.json().catch(()=>null),b)
  return decoded===null?{type:'malformed'}:{type:'ok-single',data:decoded}
 }catch{return {type:navigator.onLine?'network-error':'offline'}}
}
export async function fetchRecordedServiceControl(b: ServiceControlBinding, signal: AbortSignal): Promise<ViewOutcome<ServiceControlRecord | null>> {
 try {
  const response=await fetch(`${base}/${encodeURIComponent(b.subject.acceptanceId)}/${encodeURIComponent(b.subject.acceptanceLineId)}`,{headers:purchasingHeaders(b.company),signal,cache:'no-store'})
  if(response.status===204)return {type:'ok-single',data:null}
  if(response.status!==200)return {type:'http',status:response.status}
  const decoded=decodeRecord(await response.json().catch(()=>null),b)
  return decoded===null?{type:'malformed'}:{type:'ok-single',data:decoded}
 }catch{return {type:navigator.onLine?'network-error':'offline'}}
}
export function recordServiceControl(b: ServiceControlBinding, facts: ServiceControlFacts, request: ServiceControlRequest, key: string): Promise<AdjustmentOutcome<ServiceControlRequest>> {
 return post(b.company,base,request,key,200,(v,replay)=>{
  if(!rec(v)||!hasExactKeys(v,['record','isReplay','originalCorrelationId'])||v.isReplay!==replay||!text(v.originalCorrelationId))return null
  const recorded=decodeRecord(v.record,b)
  return recorded!==null && same(recorded.request,request) && same(recorded.facts,facts) && recorded.controlledBy===b.actor ? request : null
 })
}
