import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient } from '@tanstack/react-query'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { COMPANY_A, IDENTITY, installFetch, json } from '../settings/testHarness'
import { ScheduledTasks } from './ScheduledTasks'
import { SCHEDULED_TASK_TEXT as T } from './scheduledTaskText'
const id='cccccccc-0000-4000-8000-000000000001',slot='2026-11-28T06:00:00.1234567Z'
const source={companyId:COMPANY_A,digestId:'dddddddd-0000-4000-8000-000000000001',slotUtc:slot,scheduleVersion:'settings-1',counts:[]}
const task={companyId:COMPANY_A,taskId:id,ownerActorId:IDENTITY.userId,purpose:'work.morning-summary.v1',effect:1,state:1,version:'9007199254740993',scheduleVersion:'settings-1',createdAtUtc:slot,updatedAtUtc:slot}
function mount(value:typeof source|null=source){
 const client=new QueryClient({defaultOptions:{queries:{retry:false,gcTime:0,staleTime:0}}})
 const router=createMemoryRouter([{path:'/',element:<AppShell/>,children:[{path:'scheduled-test',element:<ScheduledTasks source={value}/> }]}],{initialEntries:['/scheduled-test']})
 render(<ShellProvider queryClient={client}><RouterProvider router={router}/></ShellProvider>)
}
afterEach(()=>{cleanup();vi.unstubAllGlobals();vi.restoreAllMocks();sessionStorage.clear();Object.assign(IDENTITY,{authenticationSessionBinding:null})})
it('does not query AI task APIs for a Work-only user',async()=>{
 const calls=installFetch({capabilities:['finance.cash-account.work-decision']});mount()
 await waitFor(()=>expect(calls.some(call=>call.url.endsWith('/shell/capabilities'))).toBe(true))
 expect(calls.some(call=>call.url.includes('/ai/scheduled-tasks'))).toBe(false)
 expect(screen.queryByRole('region',{name:T.heading})).toBeNull()
})
it('executes only a native discovered task using the released source slot and freezes an unknown retry',async()=>{
 let sends=0
 const calls=installFetch({capabilities:['ai.panel.use'],respond:(url,init)=>{
  if(url.includes('/ai/scheduled-tasks?'))return json({items:[task],hasMore:false})
  if(url.endsWith('/run-current')){
   if(++sends===1)return new Response('{}',{status:503})
   const body=JSON.parse(init!.body as string) as {slotUtc:string}
   return new Response(JSON.stringify({task,isReplay:true,originalCorrelationId:'SENTETIK-original',run:{companyId:COMPANY_A,taskId:id,ownerActorId:IDENTITY.userId,taskVersion:task.version,slotUtc:body.slotUtc,scheduleVersion:'settings-1',outcome:'read',sourceReceiptId:source.digestId,recordedAtUtc:slot}}),{status:200,headers:{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}})
  }
 }})
 mount();await screen.findByRole('button',{name:T.run});fireEvent.click(screen.getByRole('button',{name:T.run}))
 await screen.findByText(T.unknown);expect((screen.getByRole('button',{name:T.close}) as HTMLButtonElement).disabled).toBe(true)
 fireEvent.click(screen.getByRole('button',{name:T.retry}));await screen.findByText(T.done)
 const posts=calls.filter(call=>call.method==='POST');expect(posts).toHaveLength(2)
 expect(posts[0].headers['Idempotency-Key']).toBe(posts[1].headers['Idempotency-Key'])
 expect(posts[0].body).toEqual(posts[1].body)
 expect(posts[0].body).toEqual({expectedVersion:task.version,slotUtc:'2026-11-28T06:00:00.1234567+00:00',scheduleVersion:'settings-1'})
 expect(posts[0].url).toContain(id);expect(posts[0].url).not.toContain(source.digestId)
})
it('cannot create or execute a task without an actual released source',async()=>{
 installFetch({capabilities:['ai.panel.use'],respond:url=>url.includes('/ai/scheduled-tasks?')?json({items:[task],hasMore:false}):undefined})
 mount(null);await screen.findByText(T.sourceMissing)
 expect(screen.queryByRole('button',{name:T.run})).toBeNull();expect(screen.queryByRole('button',{name:T.create})).toBeNull()
})

it('reads a native generated result only on request, binds the owner proof and hides it on an unavailable refresh', async () => {
 let summaryReads = 0
 installFetch({ capabilities: ['ai.panel.use'], respond: url => {
  if (url.includes('/ai/scheduled-tasks?')) return json({ items: [{ ...task, effect: 2 }], hasMore: false })
  if (url.endsWith('/summary')) {
   if (++summaryReads > 1) return new Response('{}', { status: 503 })
   return json({ companyId: COMPANY_A, taskId: id, ownerActorId: IDENTITY.userId, taskVersion: task.version,
    slotUtc: slot, scheduleVersion: task.scheduleVersion, outcome: 'summarized', sourceReceiptId: source.digestId,
    recordedAtUtc: slot, summary: { text: 'SENTETIK gerçek görev özeti [1]', sourceSha256: 'a'.repeat(64), policyVersion: 'ai.gateway-policy:7',
     citation: { toolId: 'work.scheduled-morning-summary', toolVersion: 'v1', targetKind: 'work.digest', targetId: source.digestId,
      title: 'Sabah iş özeti', sourceVersion: 'a'.repeat(64), asOfUtc: slot } } })
  }
 } })
 mount()
 const read = await screen.findByRole('button', { name: T.showSummary })
 expect(summaryReads).toBe(0)
 fireEvent.click(read)
 expect(await screen.findByText('SENTETIK gerçek görev özeti [1]')).toBeTruthy()
 fireEvent.click(read)
 await waitFor(() => expect(screen.queryByText('SENTETIK gerçek görev özeti [1]')).toBeNull())
 expect(summaryReads).toBe(2)
})
