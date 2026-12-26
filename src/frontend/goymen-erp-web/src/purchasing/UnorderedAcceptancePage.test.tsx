import { COST_CLASS_UNAVAILABLE, COST_CLASS_UNAVAILABLE_TEXT, RECEIPT_COST_CLASS_LABEL, RECEIPT_COST_CLASS_TEXT, RECEIPT_COST_CLASS_WARNING } from './receiptCostClass'
import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, IDENTITY, installFetch, json, problem } from '../settings/testHarness'
import { UnorderedAcceptancePage } from './UnorderedAcceptancePage'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import { UNORDERED_PHYSICAL_TEXT as P } from './unorderedPhysicalReceiptText'
import { UNORDERED_ACCEPTANCE_TEXT as T } from './unorderedAcceptanceText'
import type { RecordUnorderedAcceptance } from './unorderedAcceptanceContract'
const id = (n:number) => `${n.toString().padStart(8, '0')}-abcd-4abc-8abc-abcdefabcdef`
const supplier = { partyId:id(1),companyAccountId:id(2),companyId:COMPANY_A,code:'SUP-1',name:'SENTETIK tedarikçi',partyVersion:'9007199254740993',accountVersion:'3' }
const product = { productId:id(3),productVersion:'7',code:'P-1',name:'SENTETIK ürün',unitId:id(4),unitCode:'kg',profileId:id(5),profileVersion:'8' }
const unit = { unitId:id(4),code:'kg',dimensionCode:'Mass',isKilogram:true,profileId:id(5),profileVersion:'8',scale:3 }
const document = { id:id(6),companyId:COMPANY_A,ownerKind:'counterparty.party',ownerId:id(1),versionNo:2,fileName:'SENTETIK.pdf',contentType:'application/pdf',sizeBytes:10,sha256:'a'.repeat(64),scanState:'Clean',downloadable:true,uploadedBy:IDENTITY.userId,uploadedAtUtc:'2026-11-28T06:00:00Z' }
let sequence = 0
function mount(path = '/nopo-test') {
  Object.assign(IDENTITY, { authenticationSessionBinding:`SENTETIK-nopo-form-${++sequence}` })
  const client = new QueryClient({ defaultOptions:{ queries:{ retry:false,gcTime:0,staleTime:0 } } })
  const router = createMemoryRouter([{path:'/',element:<AppShell/>,children:[{path:'nopo-test',element:<UnorderedAcceptancePage/>}]}],{initialEntries:[path]})
  render(<ShellProvider queryClient={client}><RouterProvider router={router}/></ShellProvider>)
}
function nativeResponse(request:RecordUnorderedAcceptance,replay=false) {
  const occurrence = request.occurrence
  return new Response(JSON.stringify({ record:{ source:{ companyId:COMPANY_A,acceptanceId:occurrence.acceptanceId,acceptanceLineId:occurrence.acceptanceLineId,version:1,
    supplierPartyId:occurrence.supplierPartyId,companyAccountId:occurrence.companyAccountId,subject:occurrence.subject,unitId:occurrence.unitId,
    acceptedQuantity:occurrence.acceptedQuantity,uninvoicedQuantity:occurrence.acceptedQuantity,occurredAtUtc:occurrence.occurredAtUtc,evidence:occurrence.evidence,controlEvidence:[],
    declaration:{businessDate:request.businessDate,reason:request.reason??null}},partyVersion:occurrence.expectedPartyVersion,accountVersion:occurrence.expectedAccountVersion,
    unitProfile:occurrence.unitProfile,recordedBy:IDENTITY.userId,recordedAtUtc:'2026-11-28T06:01:00Z'},isReplay:replay,originalCorrelationId:'SENTETIK-original' }),
    {status:201,headers:replay?{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}:{}})
}
function references(url:string,denyDocuments=false) {
  if(url.includes('/form-suppliers'))return json({items:[supplier],searchWindowFull:false})
  if(url.includes('/product-candidates'))return json({items:[product],searchWindowFull:false})
  if(url.includes('/form-units'))return json({items:[unit],searchWindowFull:false})
  if(url.includes('/documents?'))return denyDocuments?problem(403):json({items:[document],canUpload:false,canLink:false,
    limits:{maximumBytes:20971520,extensions:['.pdf'],contentTypes:['application/pdf']}})
  return undefined
}
async function fill() {
  const user = userEvent.setup()
  await screen.findByRole('option',{name:'SUP-1 — SENTETIK tedarikçi'})
  fireEvent.change(screen.getByLabelText(T.businessDate),{target:{value:'2026-11-27'}})
  fireEvent.change(screen.getByLabelText(T.occurred),{target:{value:'2026-11-28T06:00:00.123'}})
  await user.selectOptions(screen.getByRole('combobox', { name: T.supplier }),supplier.companyAccountId)
  await screen.findByRole('option',{name:'P-1 — SENTETIK ürün'})
  await user.selectOptions(screen.getByRole('combobox', { name: T.product }),product.productId)
  await screen.findByRole('option',{name:'kg'})
  await user.selectOptions(screen.getByRole('combobox', { name: T.unit }),unit.unitId)
  fireEvent.change(screen.getByLabelText(T.quantity),{target:{value:'12,5'}})
  fireEvent.change(screen.getByLabelText(T.reason),{target:{value:'SENTETIK acil teslim'}})
  return user
}
function knownOccurrence() {
  return { source: { companyId: COMPANY_A, acceptanceId: id(20), acceptanceLineId: id(21), version: 1,
    supplierPartyId: supplier.partyId, companyAccountId: supplier.companyAccountId,
    subject: { kind: 'Goods', productId: product.productId, productVersion: product.productVersion }, unitId: unit.unitId,
    acceptedQuantity: '2', uninvoicedQuantity: '2', occurredAtUtc: '2026-11-28T06:00:00Z',
    evidence: { documentId: document.id, documentVersion: 2, sha256: document.sha256, sourceLineId: 'SENTETIK-line' }, controlEvidence: [],
    declaration: { businessDate: '2026-11-27', reason: null } }, partyVersion: supplier.partyVersion, accountVersion: supplier.accountVersion,
    unitProfile: { profileId: unit.profileId, version: 8 }, recordedBy: IDENTITY.userId, recordedAtUtc: '2026-11-28T06:01:00Z' }
}
afterEach(()=>{cleanup();vi.unstubAllGlobals();vi.restoreAllMocks();sessionStorage.clear();Object.assign(IDENTITY,{authenticationSessionBinding:null})})
it('records only a real occurrence with native owner versions/document provenance and preserves the unknown original retry',async()=>{
  let sends=0
  const calls=installFetch({capabilities:[C.unorderedAcceptanceRecord],respond:(url,init)=>{
    if(init?.method==='POST'&&url.endsWith('/purchasing/unordered-acceptances'))return ++sends===1?problem(503):nativeResponse(JSON.parse(init.body as string) as RecordUnorderedAcceptance,true)
    return references(url)
  }})
  mount();const user=await fill()
  await screen.findByRole('option',{name:'SENTETIK.pdf — 2'})
  await user.selectOptions(screen.getByLabelText(T.document),`${document.id}:${document.versionNo}:${document.sha256}`)
  await user.type(screen.getByLabelText(T.line),'satır-4')
  await user.click(screen.getByRole('button',{name:T.save}))
  await screen.findByText(T.unknown)
  expect((screen.getByLabelText(T.quantity) as HTMLInputElement).disabled||screen.getByLabelText(T.quantity).closest('fieldset')?.disabled).toBe(true)
  await user.click(screen.getByRole('button',{name:T.retry}));await screen.findByText(T.done)
  const posts=calls.filter(call=>call.method==='POST'&&call.url.endsWith('/purchasing/unordered-acceptances'))
  expect(posts).toHaveLength(2);expect(posts[0].body).toEqual(posts[1].body)
  expect(posts[0].headers['Idempotency-Key']).toBe(posts[1].headers['Idempotency-Key'])
  const request=posts[0].body as RecordUnorderedAcceptance
  expect(request.occurrence.expectedPartyVersion).toBe('9007199254740993')
  expect(request.businessDate).toBe('2026-11-27')
  expect(request.occurrence.occurredAtUtc).toBe('2026-11-28T06:00:00.123Z')
  expect(request.occurrence.acceptedQuantity).toBe('12.5')
  expect(request.occurrence.evidence).toEqual({documentId:document.id,documentVersion:2,sha256:document.sha256,sourceLineId:'satır-4'})
  expect(calls.some(call=>call.method==='POST'&&/stock|invoice|payment/.test(call.url))).toBe(false)
})
it('never substitutes arbitrary IDs or hashes when the actual document owner is unreadable',async()=>{
  const calls=installFetch({capabilities:[C.unorderedAcceptanceRecord],respond:url=>references(url,true)})
  mount();const user=await fill();await screen.findByText(T.documentDenied)
  await user.click(screen.getByRole('button',{name:T.save}));await screen.findByText(T.fields)
  expect(calls.some(call=>call.method==='POST')).toBe(false)
  expect(screen.queryByLabelText('DocumentId')).toBeNull();expect(screen.queryByLabelText('SHA256')).toBeNull()
})
it('does not read or write under a missing NOPO route capability',async()=>{
  const calls=installFetch({capabilities:[]});mount()
  await waitFor(()=>expect(calls.some(call=>call.url.endsWith('/shell/capabilities'))).toBe(true))
  expect(calls.some(call=>call.url.includes('/unordered-acceptances'))).toBe(false)
})

it('reloads a known occurrence using only receipt authority without opening broad master pickers', async () => {
  const occurrence = knownOccurrence()
  const calls = installFetch({ capabilities: [C.unorderedAcceptanceRecord], respond: url => url.endsWith('/physical-options')
    ? json({ occurrence, locations: [], searchWindowFull: false, baseUnit: { unitId: unit.unitId, unitProfileId: unit.profileId, unitProfileVersion: 8, scale: 0 } }) : undefined })
  mount(`/nopo-test?acceptanceId=${id(20)}&lineId=${id(21)}`)
  await screen.findByText(`${P.baseQuantity}: 2`)
  expect(screen.queryByLabelText(P.kg)).toBeNull()
  expect(screen.queryByLabelText(RECEIPT_COST_CLASS_LABEL)).toBeNull()
  expect(screen.queryByText(RECEIPT_COST_CLASS_WARNING)).toBeNull()
  expect(calls.filter(c => c.url.includes('/physical-options'))).toHaveLength(1)
  expect(calls.some(c => /form-suppliers|product-candidates|form-units/.test(c.url))).toBe(false)
})


it('says a cost class cannot be stored yet and lets the same form be sent without one',async()=>{
 const occurrence=knownOccurrence()
 const calls=installFetch({capabilities:[C.unorderedAcceptanceRecord],respond:(url,init)=>{
  if(url.endsWith('/physical-options'))return json({occurrence,locations:[{locationId:id(30),locationCode:'DEP-1',locationName:'SENTETIK depo',siteName:'SENTETIK tesis'}],searchWindowFull:false})
  if(url.endsWith('/physical-receipt')&&init?.method==='POST')return problem(422,{code:COST_CLASS_UNAVAILABLE})
  return undefined
 }})
 mount(`/nopo-test?acceptanceId=${id(20)}&lineId=${id(21)}`)
 const user=userEvent.setup()
 await screen.findByRole('option',{name:'SENTETIK tesis — DEP-1 — SENTETIK depo'})
 await user.selectOptions(screen.getByRole('combobox',{name:P.location}),id(30))
 fireEvent.change(screen.getByLabelText(P.label),{target:{value:'SENTETIK-sinif'}})
 fireEvent.change(screen.getByLabelText(P.kg),{target:{value:'2'}})
 await user.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL),RECEIPT_COST_CLASS_TEXT.Trade)
 await user.click(screen.getByRole('button',{name:P.save}));await screen.findByText(COST_CLASS_UNAVAILABLE_TEXT)
 await user.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL),'')
 await user.click(screen.getByRole('button',{name:P.save}))
 await waitFor(()=>expect(calls.filter(c=>c.url.endsWith('/physical-receipt'))).toHaveLength(2))
 const [first,second]=calls.filter(c=>c.url.endsWith('/physical-receipt'))
 expect(second.body).not.toHaveProperty('costClass');expect(second.headers['Idempotency-Key']).not.toBe(first.headers['Idempotency-Key'])
})

it.each([['Trade','Satmak için (ticari mal)'],[undefined,'Maliyet sınıfı seçilmedi']] as const)('shows the class %s a recorded orderless receipt was given',async(costClass,text)=>{
 const occurrence=knownOccurrence()
 const physical={receiptId:id(41),expectedAcceptanceVersion:'1',lotId:id(42),labelId:id(43),movementId:id(44),locationId:id(30),labelCode:'SENTETIK',
  heatNumber:null,coilNumber:null,measuredQuantityKg:'2',pieceCount:null,...(costClass===undefined?{}:{costClass})}
 installFetch({capabilities:[C.unorderedAcceptanceRecord],respond:url=>url.endsWith('/physical-options')?json({occurrence,locations:[],searchWindowFull:false,
  existingReceipt:{occurrence,physical,recordedBy:IDENTITY.userId,recordedAtUtc:'2026-11-28T06:02:00Z',stock:{
   companyId:COMPANY_A,receiptId:physical.receiptId,acceptanceId:occurrence.source.acceptanceId,acceptanceLineId:occurrence.source.acceptanceLineId,
   acceptanceVersion:'1',productId:product.productId,productVersion:product.productVersion,unitId:unit.unitId,
   unitProfileId:unit.profileId,unitProfileVersion:8,acceptedQuantity:'2',businessDate:'2026-11-27',occurredAtUtc:occurrence.source.occurredAtUtc,
   lotId:physical.lotId,labelId:physical.labelId,labelVersion:'1',movementId:physical.movementId,quantityKg:'2',pieceCount:null,originalCorrelationId:'SENTETIK-original'}}}):undefined})
 mount(`/nopo-test?acceptanceId=${id(20)}&lineId=${id(21)}`)
 await screen.findByText(`Kabulde seçilen maliyet sınıfı: ${text}`)
})

it.each([[409,'concurrent_change'],[422,'validation_failed']] as const)('retains physical receipt retry after unknown and %s/%s without another stock attempt',async(status,code)=>{
 const occurrence=knownOccurrence();let count=0
 const calls=installFetch({capabilities:[C.unorderedAcceptanceRecord],respond:(url,init)=>{
  if(url.endsWith('/physical-options'))return json({occurrence,locations:[{locationId:id(30),locationCode:'DEP-1',locationName:'SENTETIK depo',siteName:'SENTETIK tesis'}],searchWindowFull:false})
  if(url.endsWith('/physical-receipt')&&init?.method==='POST'){
   count++;if(count===1)return problem(403);if(count===2)return problem(status,{code})
   const physical=JSON.parse(String(init.body))
   return json({record:{occurrence,physical,recordedBy:IDENTITY.userId,recordedAtUtc:'2026-11-28T06:02:00Z',stock:{
    companyId:COMPANY_A,receiptId:physical.receiptId,acceptanceId:occurrence.source.acceptanceId,acceptanceLineId:occurrence.source.acceptanceLineId,
    acceptanceVersion:'1',productId:product.productId,productVersion:product.productVersion,unitId:unit.unitId,
    unitProfileId:unit.profileId,unitProfileVersion:8,acceptedQuantity:'2',businessDate:'2026-11-27',occurredAtUtc:occurrence.source.occurredAtUtc,
    lotId:physical.lotId,labelId:physical.labelId,labelVersion:'1',movementId:physical.movementId,quantityKg:physical.measuredQuantityKg,pieceCount:null,originalCorrelationId:'SENTETIK-original'
   }},isReplay:true,originalCorrelationId:'SENTETIK-original'},201,{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'})
  }
  return undefined
 }})
 mount(`/nopo-test?acceptanceId=${id(20)}&lineId=${id(21)}`)
 const user=userEvent.setup()
 await screen.findByRole('option',{name:'SENTETIK tesis — DEP-1 — SENTETIK depo'})
 await user.selectOptions(screen.getByRole('combobox',{name:P.location}),id(30))
 fireEvent.change(screen.getByLabelText(P.label),{target:{value:'SENTETIK-physical-retry'}})
 screen.getByText(RECEIPT_COST_CLASS_WARNING)
 await user.selectOptions(screen.getByLabelText(RECEIPT_COST_CLASS_LABEL),RECEIPT_COST_CLASS_TEXT.Production)
 expect(screen.queryByText(RECEIPT_COST_CLASS_WARNING)).toBeNull()
 fireEvent.change(screen.getByLabelText(P.kg),{target:{value:'2'}})
 await user.click(screen.getByRole('button',{name:P.save}));await screen.findByText(P.unknown)
 await user.click(screen.getByRole('button',{name:P.retry}));await waitFor(()=>expect(count).toBe(2))
 expect(screen.getByText(P.unknown)).not.toBeNull();expect(screen.getByLabelText(P.label).matches(':disabled')).toBe(true)
 await user.click(screen.getByRole('button',{name:P.retry}));await screen.findByText(P.done)
 const writes=calls.filter(c=>c.url.endsWith('/physical-receipt'))
 expect(writes).toHaveLength(3)
 expect(writes[0].headers['Idempotency-Key']).toBeTruthy()
 expect(writes[0].body).toMatchObject({costClass:'Production'})
 for(const write of writes){expect(write.headers['Idempotency-Key']).toBe(writes[0].headers['Idempotency-Key']);expect(write.body).toEqual(writes[0].body)}
})
