import { act, cleanup, renderHook } from '@testing-library/react'
import { useCommandAttempt } from '../settings/useCommandAttempt'
import { describe,it,expect,vi,afterEach } from 'vitest'
import { acceptsCorrectionCommand,decodeCorrectionSource,decodeFiscalCorrection,sendCorrection,correctionSelection,correctionCandidateKey } from './fiscalCorrectionApi'
const company='aaaaaaaa-0000-4000-8000-000000000001', id='aaaaaaaa-0000-4000-8000-000000000002', other='aaaaaaaa-0000-4000-8000-000000000003'
export const source=()=>({companyId:company,sourceId:id,sourceLineId:other,sourceVersion:'9007199254740995',journalId:id,sourceLineNumber:1,sourceQuantity:'3',sourceNet:'100.00000000000000000001',selectedQuantity:'1',selectedValue:'33.33',previouslyCorrectedQuantity:'0',previouslyCorrectedValue:'0',currencyId:id,moneyScale:2,currentPurpose:'production-input',targetPurpose:'resale',currentAccountId:id,targetAccountId:other,targetMappingVersion:'9007199254740996',preparationVersion:'a'.repeat(64)})
const proposal=()=>({proposalId:id,version:'1',status:'Pending',source:source(),periodId:id,accountingDate:'2026-11-29',reason:'SENTETIK',preparedBy:id,preparedAtUtc:'2026-11-29T10:00:00Z',decidedBy:null,decidedAtUtc:null,decisionReason:null,correctionJournalId:null,externalReconciliationState:'ExternalProofPending',originalCorrelationId:'SENTETIK-correlation'})
afterEach(()=>{cleanup();sessionStorage.clear();vi.unstubAllGlobals()})
describe('native fiscal correction exact boundary',()=>{
 it('retains exact versions and original monetary text without JS calculation',()=>{const s=decodeCorrectionSource(source(),company);expect(s?.sourceVersion).toBe('9007199254740995');expect(s?.sourceNet).toBe('100.00000000000000000001');expect(decodeCorrectionSource(source(),other)).toBeNull();expect(decodeCorrectionSource({...source(),selectedValue:33.33},company)).toBeNull()})
 it('does not accept self-approved, false external success or forged extra fields',()=>{expect(decodeFiscalCorrection(proposal(),company)).not.toBeNull();expect(decodeFiscalCorrection({...proposal(),externalReconciliationState:'Complete'},company)).toBeNull();expect(decodeFiscalCorrection({...proposal(),extra:true},company)).toBeNull();expect(decodeFiscalCorrection({...proposal(),version:'2',status:'Approved',decidedBy:id.toUpperCase(),decidedAtUtc:'2026-11-29T11:00:00Z',decisionReason:'SENTETIK',correctionJournalId:other},company)).toBeNull()})
 it('only prepares IDs and current version from the selected native source',()=>{const c={sourceId:id,sourceLineId:other,sourceVersion:'9007199254740995',journalId:id,invoiceNumber:'SENTETIK',sourceLineNumber:1,sourceQuantity:'3',unitId:id,currentPurpose:'production-input'};expect(correctionSelection(c,'1,25')).toEqual({sourceId:id,sourceLineId:other,expectedSourceVersion:'9007199254740995',quantity:'1.25',targetPurpose:'resale'});expect(acceptsCorrectionCommand({action:'decide',id,body:{expectedVersion:'1',approve:true,reason:'SENTETIK',amount:'99'}})).toBe(false)})
 it('keeps the exact decision and provided idempotency key; malformed success remains unknown',async()=>{const fetch=vi.fn().mockResolvedValue({status:200,json:async()=>({proposal:proposal(),isReplay:true,originalCorrelationId:'SENTETIK'})});vi.stubGlobal('fetch',fetch);const request={action:'decide' as const,id,body:{expectedVersion:'1',approve:false,reason:'SENTETIK'}};expect((await sendCorrection(company,request,'SENTETIK-key')).type).toBe('applied');const init=fetch.mock.calls[0][1];expect(init.headers['Idempotency-Key']).toBe('SENTETIK-key');expect(JSON.parse(init.body)).toEqual(request.body);fetch.mockResolvedValue({status:200,json:async()=>({})});expect((await sendCorrection(company,request,'SENTETIK-key')).type).toBe('unknown')})
})

describe('immutable split-origin proof',()=>{
 const origin={classificationVersion:'9007199254740995',purpose:'production-input',proofDigest:'b'.repeat(64)}
 it('preserves exact native origin quantity/value strings and refuses forged shape or purpose',()=>{
  const value={...source(),origin:{selection:origin,quantity:'2',net:'66.67',previouslyCorrectedQuantity:'1',previouslyCorrectedValue:'33.34'}}
  expect(decodeCorrectionSource(value,company)?.origin).toEqual(value.origin)
  expect(decodeCorrectionSource({...value,origin:{...value.origin,net:66.67}},company)).toBeNull()
  expect(decodeCorrectionSource({...value,origin:{...value.origin,selection:{...origin,purpose:'resale'}}},company)).toBeNull()
  expect(decodeCorrectionSource({...value,origin:{...value.origin,selection:{...origin,classificationVersion:2}}},company)).toBeNull()
  expect(decodeCorrectionSource({...value,origin:null},company)).toBeNull()
 })
 it('selects separate genuine origins on the same invoice line and never sends a client monetary amount',()=>{
  const row={sourceId:id,sourceLineId:other,sourceVersion:'5',journalId:id,invoiceNumber:'SENTETIK',sourceLineNumber:1,sourceQuantity:'2',unitId:id,currentPurpose:'production-input',origin}
  const selected=correctionSelection(row,'1')!
  expect(selected.origin).toEqual(origin)
  expect(correctionCandidateKey(row)).not.toBe(correctionCandidateKey({...row,currentPurpose:'resale',origin:{...origin,purpose:'resale',proofDigest:'c'.repeat(64)}}))
  const command={action:'propose',id:null,body:{proposalId:id,selection:selected,expectedPreparationVersion:'a'.repeat(64),periodId:id,accountingDate:'2026-11-29',reason:'SENTETIK'}}
  expect(acceptsCorrectionCommand(command)).toBe(true)
  expect(acceptsCorrectionCommand({...command,body:{...command.body,selection:{...selected,origin:{...origin,amount:'99'}}}})).toBe(false)
  expect(acceptsCorrectionCommand({...command,body:{...command.body,selection:{...selected,origin:{...origin,purpose:'resale'}}}})).toBe(false)
 })
})


it.each(['propose','decide'] as const)('retains the first %s 403 attempt and replays the same native body and key after remount',async action=>{
 const request=action==='decide'?{action,id,body:{expectedVersion:'1',approve:false,reason:'SENTETIK'}}:
  {action,id:null,body:{proposalId:id,selection:{sourceId:id,sourceLineId:other,expectedSourceVersion:'1',quantity:'1',targetPurpose:'resale'},expectedPreparationVersion:'a'.repeat(64),periodId:id,accountingDate:'2026-11-29',reason:'SENTETIK'}}
 const report=vi.fn()
 const fetch=vi.fn().mockResolvedValueOnce({status:403}).mockResolvedValueOnce({status:200,json:async()=>({proposal:proposal(),isReplay:true,originalCorrelationId:'SENTETIK'})})
 vi.stubGlobal('fetch',fetch)
 const execute=(body:unknown,key:string)=>sendCorrection(company,body as typeof request,key,report)
 const journal={storeKey:'SENTETIK-fiscal-correction-attempt',execute,accepts:acceptsCorrectionCommand}
 const first=renderHook(()=>useCommandAttempt(journal))
 await act(async()=>{await first.result.current.run(request,key=>execute(request,key))})
 expect(report).toHaveBeenCalledExactlyOnceWith(403)
 expect(first.result.current.status.kind).toBe('unknown')
 expect(first.result.current.hasPendingRetry).toBe(true)
 const firstInit=fetch.mock.calls[0][1]
 first.unmount()
 const restored=renderHook(()=>useCommandAttempt(journal))
 expect(restored.result.current.pendingPayload).toEqual(request)
 await act(async()=>{await restored.result.current.retry()})
 expect(restored.result.current.status).toMatchObject({kind:'applied',replayed:true})
 expect(fetch.mock.calls[1][1].body).toBe(firstInit.body)
 expect(fetch.mock.calls[1][1].headers['Idempotency-Key']).toBe(firstInit.headers['Idempotency-Key'])
 expect(sessionStorage.getItem(journal.storeKey)).toBeNull()
})

it.each([401,409])('keeps native terminal refusal %s separate from a post-commit authority ambiguity',async status=>{
 vi.stubGlobal('fetch',vi.fn().mockResolvedValue({status}))
 const report=vi.fn()
 expect(await sendCorrection(company,{action:'decide',id,body:{expectedVersion:'1',approve:false,reason:'SENTETIK'}},'SENTETIK-key',report)).toMatchObject({type:'refused',status})
 expect(report).not.toHaveBeenCalled()
})
