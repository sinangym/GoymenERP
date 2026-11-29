import {afterEach,describe,expect,it,vi} from 'vitest'
import {decodeOfficialCancellation,decodeCancellationCandidates,sendOfficialCancellation} from './officialInvoiceCancellationApi'
import {officialCancellationFixture,OFFICIAL_TEST_COMPANY as company,OFFICIAL_TEST_INVOICE as invoice,cancellationCandidatesFixture} from './officialInvoiceCancellationTestData'
afterEach(()=>vi.unstubAllGlobals())
describe('SAT-SC34 official cancellation source binding',()=>{
 it('accepts exact trusted evidence receipt and never treats missing or cross-company proof as success',()=>{
  const body=officialCancellationFixture();expect(decodeOfficialCancellation(body,company,invoice)).not.toBeNull()
  for(const bad of [{...body,evidence:null},{...body,companyId:invoice},{...body,admissionId:''},{...body,kind:'ManualDeclaration'},{...body,extra:true},{...body,evidence:{...body.evidence,invoiceId:company}},{...body,evidence:{...body.evidence,sourcePayloadSha256:'not-proof'}}])expect(decodeOfficialCancellation(bad,company,invoice)).toBeNull()
 })
 it('pages only exact price-free actual selection metadata',()=>{
  const page=cancellationCandidatesFixture();expect(decodeCancellationCandidates(page,'Normal')).not.toBeNull()
  expect(decodeCancellationCandidates({...page,items:[{...page.items[0],unitPrice:'1'}]},'Normal')).toBeNull()
  expect(decodeCancellationCandidates(page,'Subcontract')).toBeNull();expect(decodeCancellationCandidates({...page,nextCursor:invoice},'Normal')).toBeNull()
 })
 it('posts only reason and expected version; external evidence never comes from the client',async()=>{
  const seen:RequestInit[]=[];vi.stubGlobal('fetch',vi.fn(async(_url:string,init:RequestInit)=>{seen.push(init);return new Response(JSON.stringify(officialCancellationFixture()),{status:200,headers:{'Content-Type':'application/json'}})}))
  expect((await sendOfficialCancellation({action:'record',kind:'Normal',invoiceId:invoice,expectedVersion:'4',reason:'SENTETIK'},{companyId:company,idempotencyKey:'SENTETIK-key'})).type).toBe('succeeded')
  expect(JSON.parse(seen[0].body as string)).toEqual({expectedVersion:'4',reason:'SENTETIK'});expect(new Headers(seen[0].headers).get('X-Company-Id')).toBe(company)
 })
 it('retains exact immutable cancellation identity and explicit allocation confirmation on finance retry',async()=>{
  const seen:RequestInit[]=[];const body={...officialCancellationFixture(),deliveryVersion:1,financeStatus:'AllocationConfirmationRequired'}
  vi.stubGlobal('fetch',vi.fn(async(_url:string,init:RequestInit)=>{seen.push(init);return new Response(JSON.stringify(body),{status:200,headers:{'Content-Type':'application/json'}})}))
  expect((await sendOfficialCancellation({action:'finance-retry',cancellationId:body.cancellationId,expectedDeliveryVersion:0,releaseActiveAllocations:false},{companyId:company,idempotencyKey:'SENTETIK-retry'})).type).toBe('succeeded')
  expect(JSON.parse(seen[0].body as string)).toEqual({expectedDeliveryVersion:0,releaseActiveAllocations:false})
 })
})


it('retains an explicit economic date only when the immutable native reply matches it',async()=>{
 const economicDate='2026-11-17', body={...officialCancellationFixture(),economicDate}
 const fetcher=vi.fn().mockResolvedValue(new Response(JSON.stringify(body),{status:200}));vi.stubGlobal('fetch',fetcher)
 const payload={action:'record' as const,kind:'Normal' as const,invoiceId:invoice,expectedVersion:'4',reason:'SENTETIK',economicDate}
 expect((await sendOfficialCancellation(payload,{companyId:company,idempotencyKey:'SENTETIK-dated'})).type).toBe('succeeded')
 expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({expectedVersion:'4',reason:'SENTETIK',economicDate})
 for(const changed of [undefined,'2026-11-18']){
  fetcher.mockResolvedValueOnce(new Response(JSON.stringify({...body,economicDate:changed}),{status:200}))
  expect((await sendOfficialCancellation(payload,{companyId:company,idempotencyKey:'SENTETIK-dated'})).type).toBe('malformed')
 }
})
it.each(['0001-01-01','2026-02-29','2026-11-17T00:00:00Z','',17])('refuses malformed economic date %j without posting a changed command',async economicDate=>{
 expect(decodeOfficialCancellation({...officialCancellationFixture(),economicDate},company,invoice)).toBeNull()
 const fetcher=vi.fn();vi.stubGlobal('fetch',fetcher)
 expect((await sendOfficialCancellation({action:'record',kind:'Normal',invoiceId:invoice,expectedVersion:'4',reason:'SENTETIK',economicDate:economicDate as string},{companyId:company,idempotencyKey:'SENTETIK'})).type).toBe('malformed')
 expect(fetcher).not.toHaveBeenCalled()
})
it('keeps legacy omitted/null economic dates unknown and never puts a replacement date into finance retry',async()=>{
 expect(decodeOfficialCancellation(officialCancellationFixture(),company,invoice)?.economicDate).toBeUndefined()
 expect(decodeOfficialCancellation({...officialCancellationFixture(),economicDate:null},company,invoice)?.economicDate).toBeNull()
 const body={...officialCancellationFixture(),economicDate:'2026-11-17',deliveryVersion:1}
 const fetcher=vi.fn().mockResolvedValue(new Response(JSON.stringify(body),{status:200}));vi.stubGlobal('fetch',fetcher)
 expect((await sendOfficialCancellation({action:'finance-retry',cancellationId:body.cancellationId,expectedDeliveryVersion:0,releaseActiveAllocations:false},{companyId:company,idempotencyKey:'SENTETIK-retry'})).type).toBe('succeeded')
 expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual({expectedDeliveryVersion:0,releaseActiveAllocations:false})
})
