import { afterEach,expect,it,vi } from 'vitest'
import { decodeServiceControlFacts,fetchServiceControlPreview,recordServiceControl,type ServiceControlBinding,type ServiceControlRequest } from './unorderedServiceControlApi'
const id=(n:number)=>`ee130000-0000-4000-8000-${n.toString().padStart(12,'0')}`
const b:ServiceControlBinding={company:id(1),actor:'SYN-controller',subject:{acceptanceId:id(2),acceptanceLineId:id(3),expectedAcceptanceVersion:'9007199254740993',kind:1}}
const facts={companyId:b.company,acceptanceId:id(2),acceptanceLineId:id(3),acceptanceVersion:b.subject.expectedAcceptanceVersion,serviceTypeId:id(4),serviceTypeVersion:'1',unitId:id(5),unitCode:'SAAT',unitProfileId:id(6),unitProfileVersion:'9007199254740993',quantityScale:6,quantity:'9007199254740993.123456',businessDate:'2026-11-29',occurredAtUtc:'2026-11-29T08:00:00Z',recordedBy:'SYN-recorder',documentId:id(7),documentVersion:'1',documentSha256:'a'.repeat(64),sourceLineId:'SYN-line',occurrenceReason:null}
afterEach(()=>vi.unstubAllGlobals())
it('retains exact actual quantities and versions without receiving money, payment, PO or general catalogue access',()=>{
 expect(decodeServiceControlFacts(facts,b)).toEqual(facts)
 for(const delta of [{companyId:id(8)},{quantity:9007199254740993},{quantity:'1.1234567'},{unitProfileVersion:9007199254740993},{documentSha256:'bad'},{businessDate:'2026-02-30'},{approved:true}])expect(decodeServiceControlFacts({...facts,...delta},b)).toBeNull()
})
it('preview uses only the native subject and no metadata or automatic decision',async()=>{
 const fetcher=vi.fn().mockResolvedValue(new Response(JSON.stringify(facts),{status:200}));vi.stubGlobal('fetch',fetcher)
 expect(await fetchServiceControlPreview(b,new AbortController().signal)).toEqual({type:'ok-single',data:facts})
 expect(JSON.parse(fetcher.mock.calls[0][1].body)).toEqual(b.subject)
 expect(fetcher.mock.calls[0][1].headers['Idempotency-Key']).toBeUndefined()
})
it('native decision retains the exact source facts and original idempotency replay instead of accepting a changed receipt',async()=>{
 const request:ServiceControlRequest={controlId:id(9),expectedVersion:'0',subject:b.subject,decision:1,reason:'SYN delivered'}
 const body={record:{version:'1',request,facts,controlledBy:b.actor,controlledAtUtc:'2026-11-29T08:01:00Z'},isReplay:true,originalCorrelationId:'SYN-original'}
 const fetcher=vi.fn().mockResolvedValueOnce(new Response(JSON.stringify(body),{status:200,headers:{'Idempotency-Replayed':'true'}}))
  .mockResolvedValueOnce(new Response(JSON.stringify({...body,record:{...body.record,facts:{...facts,quantity:'1'}}}),{status:200,headers:{'Idempotency-Replayed':'true'}}));vi.stubGlobal('fetch',fetcher)
 expect(await recordServiceControl(b,facts,request,'SYN-same-key')).toEqual({type:'applied',response:request})
 expect((await recordServiceControl(b,facts,request,'SYN-same-key')).type).toBe('unknown')
 expect(fetcher.mock.calls[0][1].headers['Idempotency-Key']).toBe('SYN-same-key')
 expect(fetcher.mock.calls[0][1].body).toBe(fetcher.mock.calls[1][1].body)
})
