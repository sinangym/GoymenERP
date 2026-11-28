import { afterEach,describe,expect,it,vi } from 'vitest'
import { act,cleanup,fireEvent,screen,waitFor,within } from '@testing-library/react'
import { MemoryRouter,Route,Routes } from 'react-router'
import { COMPANY_A,COMPANY_B,commitContext,renderFinance,shellFor } from '../finance/testHarness'
import { decodeCreditMovement } from '../finance/creditMovementApi'
import { decodeCashTransferView } from '../finance/cashTransferContract'
import { decodeBookValue } from '../finance/cashExchangeBookValue'
import { BOOK_VALUE_TEXT } from '../finance/cashExchangeBookValueText'
import { CREDIT_MOVEMENT_TEXT as C } from '../finance/creditMovementText'
import { WorkDecisionPage } from './WorkDecisionPage'
import { decodeWorkDecisionPreview,isWorkDecisionRequest,isWorkPackageEffectiveDate,sendWorkDecision } from './workDecisionApi'
import { NATIVE_FINANCE_WORK_CAPABILITY } from './workNativeFinanceDecision'
import { MOVEMENT_BOOK_ID as ID,ACCOUNT_ID,OTHER_ID,movementPreview,bookPreview } from './workMovementBookFixtures'
import { WORK_DECISION_TEXT as T } from './workDecisionText'
const kinds=['finance.credit-movement.v1','finance.cash-exchange-book-value.v1'] as const
const preview=(kind:typeof kinds[number])=>kind===kinds[0]?movementPreview():bookPreview()
const request={expectedVersion:'1',approve:true,reason:null,delegationId:null}
const title=(kind:typeof kinds[number])=>kind===kinds[0]?T.creditMovementProposal:T.cashBookProposal
const compensationId='bc430000-0000-4000-8000-000000000007'
function nonCashPreview(mode:'own'|'direct'|'repayment'){
  const value=movementPreview(),m=value.creditMovement.movement,s=m.source
  const actual={occurrenceReference:'SENTETIK exact partial occurrence',funding:mode==='own'?'BankOwnFunds':mode==='direct'?'CompanyDirectDebit':null,
    originalDebt:mode==='repayment'?{compensationMovementId:compensationId,expectedCompensationVersion:'9007199254740993'}:null,
    principalSettledAtCompensation:mode==='direct'?'00030.00':null}
  return {...value,rules:[{...value.rules[0],ruleCode:mode==='repayment'?'finance.credit-movement-non-cash-repayment':'finance.credit-movement-non-cash-compensation',actual:mode==='own'?null:value.rules[0].actual}],
    references:[...value.references.filter(r=>mode!=='own'||r.role!=='bank-account'),...(mode==='repayment'?[{role:'compensation-movement',recordId:compensationId,label:'SENTETIK original compensation',link:null}]:[])],
    creditMovement:{...value.creditMovement,bankDisplayName:mode==='own'?null:value.creditMovement.bankDisplayName,
      movement:{...m,source:{...s,kind:mode==='repayment'?'NonCashRepayment':'NonCashCompensation',bankEffect:mode==='own'?null:s.bankEffect,nonCashActual:actual}}}}
}
const response=(value:unknown,status=200,headers:Record<string,string>={})=>new Response(JSON.stringify(value),{status,headers})
function mount(kind:typeof kinds[number],caps:readonly string[]=[NATIVE_FINANCE_WORK_CAPABILITY[kind]]){
  return renderFinance(<MemoryRouter initialEntries={['/candidate/'+ID]}><Routes><Route path="candidate/:approvalId" element={<WorkDecisionPage kind={kind}/>}/></Routes></MemoryRouter>,
    {port:null,shell:{...shellFor(COMPANY_A,1,caps),sessionBinding:'SENTETIK movement book session'}})
}
afterEach(()=>{cleanup();vi.unstubAllGlobals();sessionStorage.clear()})
describe('movement and book owner human wire',()=>{
  it.each(kinds)('keeps exact complete native human projection without coercion: %s',kind=>{
    const value=preview(kind);expect(decodeWorkDecisionPreview(value,COMPANY_A,kind,ID)).toEqual(value)
    for(const patch of [{companyId:COMPANY_B},{itemId:OTHER_ID},{sourceVersion:'01'},{pending:false},{approvalReasonRequired:true},{rejectionSupported:false},{references:[]},{rules:[]},{extra:true},{expensePayment:{}}])
      expect(decodeWorkDecisionPreview({...value,...patch},COMPANY_A,kind,ID)).toBeNull()
  })
  it('reuses native decoders with explicit Work date/null seams while preserving default behavior',()=>{
    const m=movementPreview().creditMovement.movement,b=bookPreview().cashExchangeBookValue
    expect(decodeCreditMovement(m,COMPANY_A,ACCOUNT_ID)).toBeNull()
    expect(decodeCreditMovement(m,COMPANY_A,ACCOUNT_ID,isWorkPackageEffectiveDate)).toEqual(m)
    expect(decodeCashTransferView(b.transfer,COMPANY_A).ok).toBe(false)
    expect(decodeCashTransferView(b.transfer,COMPANY_A,isWorkPackageEffectiveDate).ok).toBe(true)
    expect(decodeBookValue({...b.proposal,targetFunctionalValueTl:null},COMPANY_A)).toBeNull()
    expect(decodeBookValue({...b.proposal,targetFunctionalValueTl:null},COMPANY_A,undefined,true)?.targetFunctionalValueTl).toBeNull()
    const {targetFunctionalValueTl: omitted,...legacy}=b.proposal;expect(omitted).toBe('3300')
    expect(decodeBookValue(legacy,COMPANY_A)?.targetFunctionalValueTl).toBeNull()
    expect(decodeBookValue({...b.proposal,targetFunctionalValueTl:0},COMPANY_A,undefined,true)).toBeNull()
  })
  it.each(['\n','\r','\r\n'])('refuses exact native scalar suffixes: %j',tail=>{
    const m=movementPreview(),h=m.creditMovement
    for(const movement of [{...h.movement,id:ID+tail},{...h.movement,version:'1'+tail},{...h.movement,proposedAtUtc:h.movement.proposedAtUtc+tail},
      {...h.movement,source:{...h.movement.source,components:[{...h.movement.source.components[0],amount:'1'+tail}]}},
      {...h.movement,source:{...h.movement.source,bankEffect:{...h.movement.source.bankEffect,amount:'1'+tail}}}])
      expect(decodeWorkDecisionPreview({...m,creditMovement:{...h,movement}},COMPANY_A,kinds[0],ID)).toBeNull()
    const b=bookPreview(),c=b.cashExchangeBookValue
    for(const proposal of [{...c.proposal,id:ID+tail},{...c.proposal,sourceBookValueTl:'1'+tail},{...c.proposal,transferSourceHash:'a'.repeat(64)+tail}])
      expect(decodeWorkDecisionPreview({...b,cashExchangeBookValue:{...c,proposal}},COMPANY_A,kinds[1],ID)).toBeNull()
    expect(decodeWorkDecisionPreview({...b,cashExchangeBookValue:{...c,transfer:{...c.transfer,preparation:{...c.transfer.preparation,sourceMoney:{...c.transfer.preparation.sourceMoney,amount:'1'+tail}}}}},COMPANY_A,kinds[1],ID)).toBeNull()
  })
  it('requires every source component/profile and exact rule/reference binding without rewriting money',()=>{
    const v=movementPreview(),h=v.creditMovement,m=h.movement
    for(const patch of [{sourceFactsDigest:'A'.repeat(64)},{proposedBy:''},{movement:{...m,companyId:COMPANY_B}},{movement:{...m,isOwnProposal:true}},
      {movement:{...m,source:{...m.source,components:[]}}},{movement:{...m,source:{...m.source,components:[m.source.components[0],m.source.components[0]]}}},
      {movement:{...m,moneyProfile:{...m.moneyProfile,currencyScale:29}}}])expect(decodeWorkDecisionPreview({...v,creditMovement:{...h,...patch}},COMPANY_A,kinds[0],ID)).toBeNull()
    const amount='9'.repeat(110)+'.0001'
    expect(decodeWorkDecisionPreview({...v,creditMovement:{...h,movement:{...m,source:{...m.source,components:[{kind:'principal',amount,functionalAmount:null}]}}}},COMPANY_A,kinds[0],ID)?.creditMovement?.movement.source.components[0].amount).toBe(amount)
    expect(decodeWorkDecisionPreview({...v,references:v.references.map(r=>r.role==='bank-account'?{...r,recordId:ACCOUNT_ID}:r)},COMPANY_A,kinds[0],ID)).toBeNull()
    expect(decodeWorkDecisionPreview({...v,rules:[{...v.rules[0],threshold:'1'}]},COMPANY_A,kinds[0],ID)).toBeNull()
  })
  it('keeps current corrected opening Approved3 distinct from original command Approved2',()=>{
    const v=movementPreview(),h=v.creditMovement,m=h.movement
    const current={...v,pending:false,sourceVersion:'3',references:v.references.filter(r=>r.role!=='bank-account'),rules:[{...v.rules[0],ruleCode:'finance.credit-movement-opening-balance',actual:null}],creditMovement:{...h,movement:{...m,status:'Approved',version:'3',decidedAtUtc:m.proposedAtUtc,reversedByMovementId:OTHER_ID,openingPeriodVersion:'SENTETIK period',source:{...m.source,kind:'OpeningBalance',bankEffect:null}}}}
    expect(decodeWorkDecisionPreview(current,COMPANY_A,kinds[0],ID)).toEqual(current)
    expect(decodeWorkDecisionPreview({...current,creditMovement:{...current.creditMovement,movement:{...current.creditMovement.movement,status:'Rejected',rejectionReason:'SENTETIK ret'}}},COMPANY_A,kinds[0],ID)).toBeNull()
  })
  it('refuses partial or foreign full transfer/proposal/evidence projections',()=>{
    const v=bookPreview(),h=v.cashExchangeBookValue
    for(const cashExchangeBookValue of [{...h,extra:true},{...h,transfer:{...h.transfer,companyId:COMPANY_B}},
      {...h,transfer:{...h.transfer,exchange:undefined}},{...h,transfer:{...h.transfer,transferConfirmed:false}},
      {...h,proposal:{...h.proposal,companyId:COMPANY_B}},{...h,proposal:{...h.proposal,transferId:OTHER_ID}},
      {...h,proposal:{...h.proposal,evidence:{...h.proposal.evidence,versionNo:0}}},{...h,proposal:{...h.proposal,evidence:{...h.proposal.evidence,extra:true}}}])
      expect(decodeWorkDecisionPreview({...v,cashExchangeBookValue},COMPANY_A,kinds[1],ID)).toBeNull()
    expect(decodeWorkDecisionPreview({...v,approvalSupported:false},COMPANY_A,kinds[1],ID)).toBeNull()
  })
  it.each(['omitted','null'] as const)('legacy target %s permits only reject and needs exact false support',shape=>{
    const v=bookPreview(),{targetFunctionalValueTl:unused,...p}=v.cashExchangeBookValue.proposal;expect(unused).toBe('3300')
    const value={...v,approvalSupported:false,rules:[v.rules[0],{...v.rules[1],ruleCode:'finance.cash-exchange-target-functional-value-missing',actual:null}],
      cashExchangeBookValue:{...v.cashExchangeBookValue,proposal:shape==='null'?{...p,targetFunctionalValueTl:null}:p}}
    expect(decodeWorkDecisionPreview(value,COMPANY_A,kinds[1],ID)).toEqual(value)
    for(const approvalSupported of [undefined,true,null])expect(decodeWorkDecisionPreview({...value,approvalSupported},COMPANY_A,kinds[1],ID)).toBeNull()
  })
  it.each(kinds)('strict original four-field command and native six-field receipt: %s',async kind=>{
    expect(isWorkDecisionRequest(request,kind)).toBe(true)
    expect(isWorkDecisionRequest({...request,approve:false,reason:'x'.repeat(1000)},kind)).toBe(true)
    for(const patch of [{expectedVersion:'2'},{reason:'note'},{approve:false,reason:' ret '},{approve:false,reason:'x'.repeat(1001)},{productPackageStandard:{effectiveFrom:'2026-11-27'}}])expect(isWorkDecisionRequest({...request,...patch},kind)).toBe(false)
    const answer={companyId:COMPANY_A,kind,itemId:ID,state:'Approved',replayed:true,originalCorrelationId:'SENTETIK original'},headers={'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK original'}
    const fetch=vi.fn(async()=>response(answer,200,headers));vi.stubGlobal('fetch',fetch)
    expect((await sendWorkDecision(COMPANY_A,kind,ID,request,'SENTETIK key')).type).toBe('applied')
    for(const patch of [{companyId:COMPANY_B},{itemId:OTHER_ID},{kind:'finance.cash-account.v1'},{state:'Proposed'},{state:'Pending'},{state:'Rejected'},{extra:true},{originalCorrelationId:'other'}]){
      fetch.mockImplementation(async()=>response({...answer,...patch},200,headers));expect((await sendWorkDecision(COMPANY_A,kind,ID,request,'SENTETIK key')).type).toBe('unknown')}
  })
})
describe('movement and book human decision states',()=>{
  it.each(kinds.flatMap(kind=>[true,false].map(approve=>({kind,approve}))))('renders all native facts and freezes only the four-field command %j',async({kind,approve})=>{
    const posts:RequestInit[]=[];vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{
      if(init?.method==='POST'){posts.push(init);return response({companyId:COMPANY_A,kind,itemId:ID,state:approve?'Approved':'Rejected',replayed:false,originalCorrelationId:'SENTETIK'})}return response(preview(kind))}))
    mount(kind);const region=await screen.findByRole('region',{name:title(kind)})
    expect(within(region).getByText(kind===kinds[0]?'001250.5000':'SENTETIK full transfer description')).toBeTruthy()
    expect(within(region).getByText(kind===kinds[0]?'SENTETIK movement reason':'SENTETIK recorded book reason')).toBeTruthy()
    expect(screen.queryByText('a'.repeat(64))).toBeNull();expect(screen.queryByText('b'.repeat(64))).toBeNull()
    const reason=screen.getByRole('textbox',{name:T.reason}) as HTMLTextAreaElement;expect(reason.maxLength).toBe(1000)
    expect(screen.getByRole('button',{name:T.reject}).matches(':disabled')).toBe(true)
    fireEvent.change(reason,{target:{value:'  SENTETIK literal ret  '}});fireEvent.click(screen.getByRole('button',{name:approve?T.approve:T.reject}));await screen.findByText(T.done)
    expect(posts).toHaveLength(1);expect(JSON.parse(String(posts[0].body))).toEqual({...request,approve,reason:approve?null:'SENTETIK literal ret'})
    expect(screen.queryByRole('region',{name:title(kind)})).toBeNull()
  })
  it('shows a legacy missing TL notice and disabled approve while retaining explicit reject',async()=>{
    const v=bookPreview(),{targetFunctionalValueTl:unused,...proposal}=v.cashExchangeBookValue.proposal;expect(unused).toBe('3300')
    const value={...v,approvalSupported:false,rules:[v.rules[0],{...v.rules[1],ruleCode:'finance.cash-exchange-target-functional-value-missing',actual:null}],cashExchangeBookValue:{...v.cashExchangeBookValue,proposal}}
    let posts=0;vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{if(init?.method==='POST'){posts++;return response({companyId:COMPANY_A,kind:kinds[1],itemId:ID,state:'Rejected',replayed:false,originalCorrelationId:'SENTETIK'})}return response(value)}))
    mount(kinds[1]);await screen.findByRole('region',{name:title(kinds[1])});expect(screen.getByText(BOOK_VALUE_TEXT.targetValueMissing)).toBeTruthy()
    const approve=screen.getByRole('button',{name:T.approve});expect(approve.matches(':disabled')).toBe(true);fireEvent.click(approve);expect(posts).toBe(0)
    fireEvent.change(screen.getByRole('textbox',{name:T.reason}),{target:{value:'SENTETIK native ret'}});fireEvent.click(screen.getByRole('button',{name:T.reject}));await screen.findByText(T.done);expect(posts).toBe(1)
  })
  it.each(kinds)('restores original unknown key/body without GET or private proof in session journal: %s',async kind=>{
    let gets=0;const posts:RequestInit[]=[];vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{
      if(init?.method!=='POST'){gets++;return response(preview(kind))}posts.push(init);return posts.length===1?new Response(null,{status:503}):response({companyId:COMPANY_A,kind,itemId:ID,state:'Rejected',replayed:true,originalCorrelationId:'SENTETIK original'},200,{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK original'})}))
    mount(kind);await screen.findByRole('region',{name:title(kind)});fireEvent.change(screen.getByRole('textbox',{name:T.reason}),{target:{value:'SENTETIK frozen ret'}});fireEvent.click(screen.getByRole('button',{name:T.reject}));await screen.findByText(T.unknown)
    for(const secret of ['001250.5000','SENTETIK movement reason','SENTETIK recorded book reason','creditMovement','cashExchangeBookValue','sourceFactsDigest'])expect(JSON.stringify(sessionStorage)).not.toContain(secret)
    cleanup();mount(kind);await screen.findByText(T.nativeFinanceRetained);expect(gets).toBe(1);expect(screen.queryByRole('region',{name:title(kind)})).toBeNull()
    fireEvent.click(screen.getByRole('button',{name:T.retry}));await screen.findByText(T.done);expect(posts).toHaveLength(2);expect(posts[1].body).toBe(posts[0].body)
    expect(new Headers(posts[1].headers).get('Idempotency-Key')).toBe(new Headers(posts[0].headers).get('Idempotency-Key'))
  })
  it.each(kinds)('suppresses an already inflight replacement GET after unknown: %s',async kind=>{
    let gets=0,release!:(v:Response)=>void;const late=new Promise<Response>(resolve=>{release=resolve})
    vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>init?.method==='POST'?new Response(null,{status:503}):++gets===1?response(preview(kind)):late))
    const {queryClient}=mount(kind);await screen.findByRole('region',{name:title(kind)});let refetch!:Promise<unknown>;act(()=>{refetch=queryClient.refetchQueries({queryKey:[]})})
    await waitFor(()=>expect(gets).toBe(2));fireEvent.click(screen.getByRole('button',{name:T.approve}));await screen.findByText(T.unknown)
    await act(async()=>{release(response({...preview(kind),documentLabel:'SENTETIK later current proposal'}));await refetch})
    expect(screen.queryByRole('region',{name:title(kind)})).toBeNull();expect(screen.queryByText('SENTETIK later current proposal')).toBeNull()
  })
  it.each(kinds)('missing purpose permission cannot fetch even with native browse: %s',kind=>{
    const fetch=vi.fn();vi.stubGlobal('fetch',fetch);mount(kind,['finance.credits.read','accounting.normal-journal.draft.read'])
    expect(document.querySelector('[data-state="not-found"]')).not.toBeNull();expect(fetch).not.toHaveBeenCalled()
  })
  it.each(['company','session'] as const)('current %s boundary cannot recover original unknown',async transition=>{
    const kind=kinds[0];let posts=0;vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{if(init?.method==='POST'){posts++;return new Response(null,{status:503})}return response(preview(kind))}))
    mount(kind);await screen.findByRole('region',{name:title(kind)});fireEvent.click(screen.getByRole('button',{name:T.approve}));await screen.findByText(T.unknown)
    await commitContext({...shellFor(transition==='company'?COMPANY_B:COMPANY_A,2,[NATIVE_FINANCE_WORK_CAPABILITY[kind]]),sessionBinding:transition==='session'?'SENTETIK another session':'SENTETIK movement book session'})
    await waitFor(()=>expect(screen.queryByRole('button',{name:T.retry})).toBeNull());expect(posts).toBe(1)
  })
})

describe('FNS-D129 native noncash decision evidence',()=>{
  it.each(['1\n','1\r','1\r\n','1'.repeat(129)])('refuses explicit settled principal outside native text bounds: %j',text=>{
    const value=nonCashPreview('direct'),m=value.creditMovement.movement,s=m.source
    const changed={...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...s.nonCashActual,principalSettledAtCompensation:text}}}}}
    expect(decodeWorkDecisionPreview(changed,COMPANY_A,kinds[0],ID)).toBeNull()
  })
  it.each(['1'.repeat(128),'0.'+'1'.repeat(126),'0000.0000000000000000000000000000000001'])('keeps long/high-scale native settled text losslessly: %s',text=>{
    const value=nonCashPreview('direct'),m=value.creditMovement.movement,s=m.source
    const changed={...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...s.nonCashActual,principalSettledAtCompensation:text}}}}}
    expect(decodeWorkDecisionPreview(changed,COMPANY_A,kinds[0],ID)).toEqual(changed)
  })
  it.each(['own','direct','repayment'] as const)('strictly decodes complete %s native facts and exact original-debt reference',mode=>{
    const value=nonCashPreview(mode)
    expect(decodeWorkDecisionPreview(value,COMPANY_A,kinds[0],ID)).toEqual(value)
    expect(value.rules[0].actual).toBe(mode==='own'?null:'95')
    expect(value.references.filter(r=>r.role==='compensation-movement')).toHaveLength(mode==='repayment'?1:0)
    expect(decodeWorkDecisionPreview({...value,sourceVersion:'2'},COMPANY_A,kinds[0],ID)).toBeNull()
  })
  it.each(['missing','foreign-debt','debt-version','numeric-version','extra-carrier','missing-ref','foreign-ref','wrong-rule','foreign-company'] as const)('refuses altered carrier or source pairing: %s',fault=>{
    const value=nonCashPreview('repayment'),m=value.creditMovement.movement,s=m.source,a=s.nonCashActual
    const {nonCashActual:removed,...without}=s;expect(removed.originalDebt?.compensationMovementId).toBe(compensationId)
    const changed=fault==='missing'?{...value,creditMovement:{...value.creditMovement,movement:{...m,source:without}}}
      :fault==='foreign-debt'?{...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...a,originalDebt:{...a.originalDebt!,compensationMovementId:ACCOUNT_ID}}}}}}
      :fault==='debt-version'?{...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...a,originalDebt:{...a.originalDebt!,expectedCompensationVersion:'01'}}}}}}
      :fault==='numeric-version'?{...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...a,originalDebt:{...a.originalDebt!,expectedCompensationVersion:2}}}}}}
      :fault==='extra-carrier'?{...value,creditMovement:{...value.creditMovement,movement:{...m,source:{...s,nonCashActual:{...a,remainingDebt:'70'}}}}}
      :fault==='missing-ref'?{...value,references:value.references.filter(r=>r.role!=='compensation-movement')}
      :fault==='foreign-ref'?{...value,references:value.references.map(r=>r.role==='compensation-movement'?{...r,recordId:OTHER_ID}:r)}
      :fault==='wrong-rule'?{...value,rules:[{...value.rules[0],ruleCode:'finance.credit-movement-repayment'}]}
      :{...value,companyId:COMPANY_B}
    expect(decodeWorkDecisionPreview(changed,COMPANY_A,kinds[0],ID)).toBeNull()
  })
  it.each(['own','direct','repayment'] as const)('shows every actual %s carrier field before accepting the unchanged four-field decision',async mode=>{
    const value=nonCashPreview(mode),posts:RequestInit[]=[]
    vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{
      if(init?.method==='POST'){posts.push(init);return response({companyId:COMPANY_A,kind:kinds[0],itemId:ID,state:'Approved',replayed:false,originalCorrelationId:'SENTETIK'})}return response(value)}))
    mount(kinds[0]);const region=await screen.findByRole('region',{name:T.creditMovementProposal})
    for(const label of [C.nonCashFields.nonCashActual,C.nonCashFields.occurrenceReference,C.nonCashFields.funding,C.nonCashFields.originalDebt,C.nonCashFields.principalSettledAtCompensation])expect(within(region).getByText(label)).toBeTruthy()
    expect(within(region).getByText('SENTETIK exact partial occurrence')).toBeTruthy()
    if(mode==='repayment'){
      expect(within(region).getByText('9007199254740993')).toBeTruthy();expect(within(region).getByText(compensationId)).toBeTruthy()
    }else expect(within(region).getByText(C.funding[mode==='own'?'BankOwnFunds':'CompanyDirectDebit'])).toBeTruthy()
    if(mode==='direct')expect(within(region).getByText('00030.00')).toBeTruthy()
    expect(screen.queryByText('a'.repeat(64))).toBeNull()
    fireEvent.click(screen.getByRole('button',{name:T.approve}));await screen.findByText(T.done)
    expect(posts).toHaveLength(1);expect(JSON.parse(String(posts[0].body))).toEqual(request)
  })
  it('keeps unknown noncash body/key frozen across remount without GET or commercial facts in retry storage',async()=>{
    const value=nonCashPreview('repayment');let gets=0;const posts:RequestInit[]=[]
    vi.stubGlobal('fetch',vi.fn(async(_url:RequestInfo|URL,init?:RequestInit)=>{
      if(init?.method!=='POST'){gets++;return response(value)}posts.push(init)
      return posts.length===1?new Response(null,{status:503}):response({companyId:COMPANY_A,kind:kinds[0],itemId:ID,state:'Approved',replayed:true,originalCorrelationId:'SENTETIK original'},200,{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK original'})}))
    mount(kinds[0]);await screen.findByRole('region',{name:T.creditMovementProposal});fireEvent.click(screen.getByRole('button',{name:T.approve}));await screen.findByText(T.unknown)
    for(const secret of ['nonCashActual','SENTETIK exact partial occurrence','9007199254740993','principalSettledAtCompensation','sourceFactsDigest'])expect(JSON.stringify(sessionStorage)).not.toContain(secret)
    cleanup();mount(kinds[0]);await screen.findByText(T.nativeFinanceRetained);expect(gets).toBe(1)
    expect(screen.queryByRole('region',{name:T.creditMovementProposal})).toBeNull()
    fireEvent.click(screen.getByRole('button',{name:T.retry}));await screen.findByText(T.done)
    expect(posts).toHaveLength(2);expect(posts[1].body).toBe(posts[0].body)
    expect(new Headers(posts[1].headers).get('Idempotency-Key')).toBe(new Headers(posts[0].headers).get('Idempotency-Key'))
  })
})
