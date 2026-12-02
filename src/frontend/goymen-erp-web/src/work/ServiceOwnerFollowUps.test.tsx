import { afterEach,expect,it,vi } from 'vitest'
import { cleanup,render,screen,waitFor } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter,RouterProvider } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A,COMPANY_B,installFetch,json } from '../settings/testHarness'
import { PURCHASING_CAPABILITY as C } from '../purchasing/capabilities'
import { OwnerFollowUpsSection } from './OwnerFollowUpsSection'
import { decodeServiceFollowUps,SERVICE_FOLLOW_UP_TEXT as T } from './ServiceOwnerFollowUps'
const id=(n:number)=>`ee130000-0000-4000-8000-${n.toString().padStart(12,'0')}`
const item={acceptanceId:id(1),acceptanceLineId:id(2),acceptanceVersion:'9007199254740993',serviceTypeId:id(3),serviceTypeVersion:'1',unitId:id(4),quantity:'2',occurredAtUtc:'2026-11-29T08:00:00Z'}
const page={companyId:COMPANY_A,items:[item],nextCursor:null}
function mount(){const router=createMemoryRouter([{path:'/',element:<AppShell/>,children:[{path:'service-work-test',element:<OwnerFollowUpsSection/>}]}],{initialEntries:['/service-work-test']});render(<ShellProvider queryClient={new QueryClient({defaultOptions:{queries:{retry:false,gcTime:0}}})}><RouterProvider router={router}/></ShellProvider>)}
afterEach(()=>{cleanup();vi.unstubAllGlobals();sessionStorage.clear()})
it('rejects foreign, duplicated and lossy actual source fields without inventing a recipient or approval',()=>{
 expect(decodeServiceFollowUps(page,COMPANY_A)).toEqual(page)
 for(const delta of [{companyId:COMPANY_B},{items:[item,item]},{items:[{...item,acceptanceVersion:9007199254740993}]},{items:[{...item,departmentId:id(5)}]}])expect(decodeServiceFollowUps({...page,...delta},COMPANY_A)).toBeNull()
})
it('links actual pending service occurrences to the narrow native purpose screen without posting a control',async()=>{
 const calls=installFetch({capabilities:[C.unorderedServiceControlDecide],respond:url=>url.includes('/work/owner-service-follow-ups')?json(page):undefined});mount()
 const link=await screen.findByRole('link',{name:T.open});expect(link.getAttribute('href')).toContain(`acceptanceId=${item.acceptanceId}&lineId=${item.acceptanceLineId}&version=${item.acceptanceVersion}`)
 expect(calls.some(x=>x.method==='POST')).toBe(false)
})
it('does not read service work under invoice-match or receipt-record authority alone',async()=>{
 const calls=installFetch({capabilities:[C.invoiceMatch,C.unorderedAcceptanceRecord],respond:()=>undefined});mount()
 await waitFor(()=>expect(calls.some(x=>x.url.includes('/shell/capabilities'))).toBe(true))
 expect(calls.some(x=>x.url.includes('/work/owner-service-follow-ups'))).toBe(false)
 expect(screen.queryByRole('heading',{name:T.heading})).toBeNull()
})
