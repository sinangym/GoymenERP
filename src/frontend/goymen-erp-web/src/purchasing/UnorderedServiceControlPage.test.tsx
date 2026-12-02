import { afterEach,expect,it,vi } from 'vitest'
import { cleanup,fireEvent,render,screen,waitFor } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter,RouterProvider } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A,IDENTITY,installFetch,json } from '../settings/testHarness'
import { UnorderedServiceControlPage } from './UnorderedServiceControlPage'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import { UNORDERED_SERVICE_CONTROL_TEXT as T } from './unorderedServiceControlText'
import { resetAdjustmentAttemptsForTests } from './useReceiptAdjustmentAttempt'
const id=(n:number)=>`ee130000-0000-4000-8000-${n.toString().padStart(12,'0')}`
const base='/purchasing/unordered-service-controls',subject={acceptanceId:id(1),acceptanceLineId:id(2),expectedAcceptanceVersion:'1',kind:1}
const facts={companyId:COMPANY_A,acceptanceId:id(1),acceptanceLineId:id(2),acceptanceVersion:'1',serviceTypeId:id(3),serviceTypeVersion:'1',unitId:id(4),unitCode:'SAAT',unitProfileId:id(5),unitProfileVersion:'2',quantityScale:2,quantity:'10',businessDate:'2026-11-29',occurredAtUtc:'2026-11-29T08:00:00Z',recordedBy:'SYN-recorder',documentId:id(6),documentVersion:'1',documentSha256:'a'.repeat(64),sourceLineId:'SYN-line',occurrenceReason:null}
function mount(){const router=createMemoryRouter([{path:'/',element:<AppShell/>,children:[{path:'service-control-test',element:<UnorderedServiceControlPage/>}]}],{initialEntries:[`/service-control-test?acceptanceId=${id(1)}&lineId=${id(2)}&version=1`]});render(<ShellProvider queryClient={new QueryClient({defaultOptions:{queries:{retry:false,gcTime:0}}})}><RouterProvider router={router}/></ShellProvider>)}
afterEach(()=>{cleanup();vi.unstubAllGlobals();resetAdjustmentAttemptsForTests();sessionStorage.clear()})
it('requires explicit service declaration and native evidence before one decision, freezes uncertain replay',async()=>{
 const calls=installFetch({capabilities:[C.unorderedServiceControlDecide],respond:(url,init)=>url.endsWith(`${base}/${id(1)}/${id(2)}`)?new Response(null,{status:204}):url.endsWith(`${base}/preview`)?json(facts):url.endsWith(base)&&init?.method==='POST'?json({},503):undefined});mount()
 const preview=await screen.findByRole('button',{name:T.preview});expect((preview as HTMLButtonElement).disabled).toBe(true)
 expect(calls.some(x=>x.url.endsWith(`${base}/preview`))).toBe(false)
 fireEvent.change(screen.getByLabelText(T.kind),{target:{value:'1'}});fireEvent.click(preview)
 await screen.findByText('10');fireEvent.change(screen.getByLabelText(T.reason),{target:{value:'SYN delivered'}})
 fireEvent.click(screen.getByRole('button',{name:T.accept}));await screen.findByText(T.unknown)
 const posts=calls.filter(x=>x.url.endsWith(base)&&x.method==='POST');expect(posts).toHaveLength(1)
 expect(posts[0].body).toMatchObject({expectedVersion:'0',subject,decision:1,reason:'SYN delivered'})
 fireEvent.click(screen.getByRole('button',{name:T.retry}));await waitFor(()=>expect(calls.filter(x=>x.url.endsWith(base)&&x.method==='POST')).toHaveLength(2))
 const retried=calls.filter(x=>x.url.endsWith(base)&&x.method==='POST');expect(retried[0].body).toEqual(retried[1].body);expect(retried[0].headers['Idempotency-Key']).toBe(retried[1].headers['Idempotency-Key'])
})
it('the maker can inspect the actual evidence but has no decision controls',async()=>{
 installFetch({capabilities:[C.unorderedServiceControlDecide],respond:url=>url.endsWith(`${base}/${id(1)}/${id(2)}`)?new Response(null,{status:204}):url.endsWith(`${base}/preview`)?json({...facts,recordedBy:IDENTITY.userId}):undefined});mount()
 fireEvent.change(await screen.findByLabelText(T.kind),{target:{value:'1'}});fireEvent.click(screen.getByRole('button',{name:T.preview}))
 await screen.findByText(T.maker);expect(screen.queryByRole('button',{name:T.accept})).toBeNull()
})
it('recording or invoice-match rights do not open the independent service control',async()=>{
 const calls=installFetch({capabilities:[C.unorderedAcceptanceRecord,C.invoiceMatch],respond:()=>undefined});mount()
 await screen.findByText(T.unavailable);expect(calls.some(x=>x.url.includes(base))).toBe(false)
})
