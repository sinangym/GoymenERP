import { afterEach, expect, it, vi } from 'vitest'
import { canonicalScheduledSlot, decodeScheduledSummaryRun, decodeScheduledPage, decodeScheduledReceipt, isScheduledCommand, sendScheduledCommand, type ScheduledCommand } from './scheduledTaskApi'
const company='aaaaaaaa-0000-4000-8000-000000000001',other='bbbbbbbb-0000-4000-8000-000000000002',actor='99999999-9999-4999-8999-999999999999',id='cccccccc-0000-4000-8000-000000000003'
const slot='2026-11-28T06:00:00.1234567+00:00'
const task={companyId:company,taskId:id,ownerActorId:actor,purpose:'work.morning-summary.v1',effect:1,state:1,version:'9007199254740993',scheduleVersion:'settings-1',createdAtUtc:slot,updatedAtUtc:slot}
const command:ScheduledCommand={action:'run-current',taskId:id,expectedVersion:task.version,slotUtc:slot,scheduleVersion:task.scheduleVersion}
const receipt={task,isReplay:false,originalCorrelationId:'SENTETIK-original',run:{companyId:company,taskId:id,ownerActorId:actor,taskVersion:task.version,slotUtc:slot,scheduleVersion:task.scheduleVersion,outcome:'read',sourceReceiptId:id,recordedAtUtc:slot}}
afterEach(()=>vi.unstubAllGlobals())
it('normalizes only actual UTC source formatting and preserves native seven-digit slot precision',()=>{
 expect(canonicalScheduledSlot('2026-11-28T06:00:00.1234567Z')).toBe(slot)
 expect(canonicalScheduledSlot('2026-11-28T06:00:00Z')).toBe('2026-11-28T06:00:00.0000000+00:00')
 expect(canonicalScheduledSlot('2026-11-28T06:00:00+03:00')).toBeNull()
 expect(canonicalScheduledSlot('2026-02-30T06:00:00Z')).toBeNull()
})
it('decodes actual own task identities and textual Int64 versions without converting them to a number',()=>{
 expect(decodeScheduledPage({items:[task],hasMore:false},company,actor)?.items[0].version).toBe(task.version)
 expect(decodeScheduledPage({items:[{...task,companyId:other}],hasMore:false},company,actor)).toBeNull()
 expect(decodeScheduledPage({items:[{...task,ownerActorId:'other'}],hasMore:false},company,actor)).toBeNull()
 expect(decodeScheduledPage({items:[task,task],hasMore:false},company,actor)).toBeNull()
 expect(decodeScheduledPage({items:[{...task,version:9007199254740992}],hasMore:false},company,actor)).toBeNull()
})
it.each([{run:{...receipt.run,companyId:other}},{run:{...receipt.run,taskVersion:'1'}},{run:{...receipt.run,slotUtc:'2026-11-27T06:00:00Z'}},{run:{...receipt.run,outcome:'sent'}},{task:{...task,state:3}}])('rejects an unbound or non-read receipt %#',delta=>{
 expect(decodeScheduledReceipt({...receipt,...delta},company,actor,command)).toBeNull()
})
it('accepts only frozen command fields and the exact actual source slot',()=>{
 expect(isScheduledCommand(command)).toBe(true)
 expect(isScheduledCommand({...command,companyId:company})).toBe(false)
 expect(isScheduledCommand({...command,slotUtc:'2026-11-28T06:00:00Z'})).toBe(false)
})
it('sends native run payload only and preserves one key across an unknown retry',async()=>{
 const fetch=vi.fn().mockRejectedValueOnce(new TypeError('SENTETIK-network')).mockResolvedValueOnce(new Response(JSON.stringify({...receipt,isReplay:true}),{status:200,headers:{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}}))
 vi.stubGlobal('fetch',fetch)
 expect((await sendScheduledCommand(company,actor,command,'SENTETIK-key')).type).toBe('unknown')
 expect((await sendScheduledCommand(company,actor,command,'SENTETIK-key')).type).toBe('applied')
 for(const call of fetch.mock.calls){
  expect(call[0]).toBe(`/api/v1/ai/scheduled-tasks/${id}/run-current`)
  expect(call[1].headers['Idempotency-Key']).toBe('SENTETIK-key')
  expect(JSON.parse(call[1].body)).toEqual({expectedVersion:task.version,slotUtc:slot,scheduleVersion:'settings-1'})
 }
})
it('keeps post-effect denial unknown and does not settle the original attempt',async()=>{
 const notify=vi.fn();vi.stubGlobal('fetch',vi.fn().mockResolvedValue(new Response('{}',{status:403})))
 expect((await sendScheduledCommand(company,actor,command,'SENTETIK-key',notify)).type).toBe('unknown')
 expect(notify).toHaveBeenCalledWith(403)
})

it('preserves an attested native conflict replay and refuses contradictory replay headers',async()=>{
 const fetch=vi.fn().mockResolvedValueOnce(new Response('{}',{status:409,headers:{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}}))
  .mockResolvedValueOnce(new Response('{}',{status:409,headers:{'Idempotency-Replayed':'true'}}))
 vi.stubGlobal('fetch',fetch)
 const first=await sendScheduledCommand(company,actor,command,'SENTETIK-key')
 expect(first.type).toBe('refused');if(first.type==='refused')expect(first.replayed).toBe(true)
 expect((await sendScheduledCommand(company,actor,command,'SENTETIK-key')).type).toBe('unknown')
})

it('keeps generation separate from read and decodes only an owner/digest/hash-bound typed summary', () => {
  const hash = 'a'.repeat(64)
  const run = { ...receipt.run, outcome: 'summarized', summary: {
    text: 'SENTETIK kaynaklı özet [1]', sourceSha256: hash, policyVersion: 'ai.gateway-policy:7',
    citation: { toolId: 'work.scheduled-morning-summary', toolVersion: 'v1', targetKind: 'work.digest',
      targetId: id, title: 'Sabah iş özeti', sourceVersion: hash, asOfUtc: slot },
  } }
  expect(decodeScheduledPage({ items: [{ ...task, effect: 2 }], hasMore: false }, company, actor)?.items[0].effect).toBe(2)
  expect(isScheduledCommand({ action: 'create', taskId: id, scheduleVersion: 'settings-1', effect: 2 })).toBe(true)
  expect(decodeScheduledSummaryRun(run, company, actor, id)?.taskVersion).toBe(task.version)
  expect(decodeScheduledReceipt({ ...receipt, task: { ...task, effect: 2 }, run }, company, actor, command)?.run).toEqual(run)
  expect(decodeScheduledReceipt({ ...receipt, run }, company, actor, command)).toBeNull()
  expect(decodeScheduledSummaryRun({ ...run, ownerActorId: other }, company, actor, id)).toBeNull()
  expect(decodeScheduledSummaryRun({ ...run, summary: { ...run.summary, sourceSha256: 'b'.repeat(64) } }, company, actor, id)).toBeNull()
  expect(decodeScheduledSummaryRun({ ...run, summary: { ...run.summary, citation: { ...run.summary.citation, targetId: other } } }, company, actor, id)).toBeNull()
})
