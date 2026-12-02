import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState, type ShellState } from '../shell/shellState'
import { BaseUnitTransferReceiptPanel } from './BaseUnitTransferReceiptPanel'
import { baseReceiptReason, decodeBaseReceipt, decodeBaseReceiptPage, isBaseReceiptAction, type BaseReceiptAction, type BaseReceiptDocument } from './transferBaseV2ReceiptContract'
import { fetchBaseReceiptDocuments, sendBaseReceiptAction } from './transferBaseV2ReceiptApi'
import type { BaseTransfer } from './transferBaseV2Contract'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
const C = '11111111-1111-4111-8111-111111111111', ID = '22222222-2222-4222-8222-222222222222'
const LINE = '33333333-3333-4333-8333-333333333333', DOC = '44444444-4444-4444-8444-444444444444', DL = '55555555-5555-4555-8555-555555555555'
const AT = '2026-11-29T08:00:00Z', ACTOR = 'SENTETIK-actor'
const transfer = (): BaseTransfer => ({ companyId: C, transferId: ID, version: '9007199254740993', status: 'InTransit', sourceLocationId: C, destinationLocationId: ID,
  sourceCustodianKind: 'Company', sourceCustodianId: C, destinationCustodianKind: 'Company', destinationCustodianId: C, plannedAtUtc: AT, dispatchedAtUtc: AT,
  lines: [{ lineId: LINE, labelId: ID, expectedLabelVersion: '2', unitId: C, unitProfileId: C, unitProfileVersion: '1', quantityScale: 2, plannedQuantity: '10.25',
    dispatchedQuantity: '10.25', remainingTransitQuantity: '10.25', acceptedQuantity: '0', status: 'InTransit', acceptances: [],
    buckets: [{ sequence: 1, block: 'Free', dispatchedQuantity: '10.25', acceptedQuantity: '0', remainingTransitQuantity: '10.25' }] }] })
const draft = (): BaseReceiptDocument => ({ companyId: C, documentId: DOC, transferId: ID, version: '1', status: 'Draft', sourceTransferVersion: transfer().version,
  receivedAtUtc: AT, lines: [{ documentLineId: DL, transferLineId: LINE, labelId: ID, unitId: C, unitProfileId: C, unitProfileVersion: '1', quantityScale: 2,
    dispatchedQuantity: '10.25', receivedQuantity: '4.25', buckets: [{ sequence: 1, receivedQuantity: '4.25' }] }], createdBy: ACTOR, createdAtUtc: AT,
  finalizedBy: null, finalizedAtUtc: null, finalizationReason: null, sourceVersion: 'inventory.transfer-receipt-document.v2' })
const effective = (): BaseReceiptDocument => ({ ...draft(), status: 'Effective', version: '2', finalizedBy: ACTOR, finalizedAtUtc: AT, finalizationReason: 'SENTETIK gerekçe' })
const acceptRequest = (): BaseReceiptAction => ({ transfer: transfer(), actorId: ACTOR, kind: 'accept', lineId: LINE, document: effective(), payload: {
  expectedTransferVersion: transfer().version, acceptedAtUtc: AT, incomingDocument: { kind: 'inventory.transfer.incoming', id: DOC, lineId: DL },
  expectedIncomingDocumentVersion: '2', receivedQuantity: '4.25', buckets: [{ sequence: 1, receivedQuantity: '4.25' }],
} })
const accepted = (document = effective()) => ({ ...transfer(), version: '9007199254740994', status: 'PartiallyAccepted', lines: transfer().lines.map(line => ({ ...line,
  status: 'PartiallyAccepted', acceptedQuantity: '4.25', remainingTransitQuantity: '6',
  buckets: [{ sequence: 1, block: 'Free', dispatchedQuantity: '10.25', acceptedQuantity: '4.25', remainingTransitQuantity: '6' }],
  acceptances: [{ sequence: 1, acceptedAtUtc: document.receivedAtUtc, acceptedQuantity: '4.25', receiptDocumentId: document.documentId,
    receiptDocumentLineId: document.lines[0]!.documentLineId, labelVersionAfterAcceptance: '4' }],
})) })
const json = (raw: unknown, status = 200, headers?: Record<string,string>) => new Response(JSON.stringify(raw),{ status, headers })
let shell: ShellState, client: QueryClient
const security = vi.hoisted(() => ({ capture: vi.fn(() => ({ companyId: '11111111-1111-4111-8111-111111111111', sessionEpoch: 1 })), report: vi.fn() }))
vi.mock('../shell/shellContext', () => ({ useShellState: () => shell }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => security }))
beforeEach(() => {
  sessionStorage.clear(); shell = { ...initialShellState, sessionBinding: 'SENTETIK-session', sessionEpoch: 1, phase: 'idle', committedContextRevision: 1,
    activeContext: { userId: ACTOR, scopeMode: 'single', companyId: C, capabilityGeneration: 'g1', capabilities: ['inventory.stock-transfer.write'] } }
  client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0, refetchOnWindowFocus: false } } })
})
afterEach(() => { cleanup(); client.clear(); sessionStorage.clear(); vi.unstubAllGlobals() })
it('binds persisted document lines to actual transfer/unit/profile/buckets without a KG surrogate', () => {
  expect(decodeBaseReceipt(draft(),transfer())?.sourceTransferVersion).toBe('9007199254740993')
  expect(decodeBaseReceipt({ ...draft(), companyId: ID },transfer())).toBeNull()
  expect(decodeBaseReceipt({ ...draft(), lines: [{ ...draft().lines[0], unitProfileVersion: '2' }] },transfer())).toBeNull()
  expect(decodeBaseReceipt({ ...draft(), lines: [{ ...draft().lines[0], buckets: [{ sequence: 2, receivedQuantity: '4.25' }] }] },transfer())).toBeNull()
  expect(decodeBaseReceipt({ ...draft(), lines: [{ ...draft().lines[0], receivedKg: '4.25' }] },transfer())).toBeNull()
})
it('preserves native bounded continuation and rejects an owner mismatch or cursor cycle', async () => {
  const items = Array.from({ length: 50 },(_,index) => ({ ...draft(), documentId: `aaaaaaaa-aaaa-4aaa-8aaa-${String(index + 1).padStart(12,'0')}` }))
  const page = { companyId: C, transferId: ID, items, searchWindowFull: true, nextCursor: 'SENTETIK-native-cursor' }
  expect(decodeBaseReceiptPage(page,transfer(),null)?.items).toHaveLength(50)
  expect(decodeBaseReceiptPage(page,transfer(),'SENTETIK-native-cursor')).toBeNull()
  expect(decodeBaseReceiptPage({ ...page,companyId:ID },transfer(),null)).toBeNull()
  const fetcher = vi.fn(async () => json({ companyId:C,transferId:ID,items:[],searchWindowFull:false,nextCursor:null })); vi.stubGlobal('fetch',fetcher)
  expect((await fetchBaseReceiptDocuments(transfer(),'SENTETIK/native+cursor')).type).toBe('ok-single')
  expect(String((fetcher.mock.calls[0] as unknown as [string])[0])).toContain('cursor=SENTETIK%2Fnative%2Bcursor')
})
it('requires actual effective document/line/quantity/bucket evidence and rejects stale or already consumed admissions', () => {
  expect(isBaseReceiptAction(acceptRequest())).toBe(true)
  const value = acceptRequest()
  expect(isBaseReceiptAction({ ...value,document:draft() })).toBe(false)
  expect(isBaseReceiptAction({ ...value,payload:{ ...value.payload,expectedTransferVersion:'2' } })).toBe(false)
  expect(isBaseReceiptAction({ ...value,payload:{ ...value.payload,buckets:[{ sequence:1,receivedQuantity:'4.24' }] } })).toBe(false)
  expect(isBaseReceiptAction({ ...value,transfer:{ ...transfer(),lines:accepted().lines } })).toBe(false)
})
it('accepts only the native new acceptance occurrence and original-key replay proof', async () => {
  const fetcher = vi.fn(async () => json(accepted(),200,{ 'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original' })); vi.stubGlobal('fetch',fetcher)
  expect(await sendBaseReceiptAction(C,acceptRequest(),'SENTETIK-key')).toEqual(expect.objectContaining({ type:'applied',replayed:true }))
  const [route,init] = fetcher.mock.calls[0] as unknown as [string,RequestInit]
  expect(route).toBe(`/api/v2/inventory/transfers/${ID}/receive-lines/${LINE}`)
  expect(JSON.parse(String(init.body))).toEqual(acceptRequest().payload)
  expect(String(init.body)).not.toContain('Kg')
  vi.stubGlobal('fetch',vi.fn(async () => json({ ...accepted(), lines: transfer().lines },201)))
  expect(await sendBaseReceiptAction(C,acceptRequest(),'SENTETIK-key')).toEqual({ type:'unknown',reason:'unexpected' })
})
it('keeps an actual accepted document selectable after source header advances without treating it as another receipt', () => {
  const current = accepted() as BaseTransfer
  expect(decodeBaseReceipt(effective(),current)?.sourceTransferVersion).toBe(transfer().version)
  expect(isBaseReceiptAction({ ...acceptRequest(),transfer:current,payload:{ ...acceptRequest().payload,expectedTransferVersion:current.version } })).toBe(false)
})
it('consumes actual persistent document list/get and records the operator-selected real bucket before separate finalization and acceptance', async () => {
  let stored: BaseReceiptDocument | null = null
  const posts: { path:string;init:RequestInit }[] = []
  vi.stubGlobal('fetch',vi.fn(async (input:RequestInfo | URL,init?:RequestInit) => {
    const path = String(input)
    if (init?.method !== 'POST') return path.includes('/by-transfer/') ? json({ companyId:C,transferId:ID,items:stored === null ? [] : [stored],searchWindowFull:false,nextCursor:null }) : json(stored)
    posts.push({ path,init })
    const payload = JSON.parse(String(init.body))
    if (path.endsWith('/finalize')) { stored = { ...stored!,version:'2',status:'Effective',finalizedBy:ACTOR,finalizedAtUtc:AT,finalizationReason:payload.reason }; return json({ document:stored,isReplay:false,originalCorrelationId:'SENTETIK-finalize' }) }
    if (path.includes('/receive-lines/')) return json(accepted(stored!),201)
    stored = { ...draft(),documentId:payload.documentId,receivedAtUtc:payload.receivedAtUtc,
      lines:[{ ...draft().lines[0]!,documentLineId:payload.lines[0].documentLineId,buckets:payload.lines[0].buckets }] }
    return json({ document:stored,isReplay:false,originalCorrelationId:'SENTETIK-create' },201)
  }))
  const changed = vi.fn()
  render(<QueryClientProvider client={client}><BaseUnitTransferReceiptPanel transfer={transfer()} namespace="SENTETIK" onChanged={changed} /></QueryClientProvider>)
  await waitFor(() => expect((screen.getByRole('combobox',{ name:T.receiptLine }) as HTMLSelectElement).matches(':disabled')).toBe(false))
  fireEvent.change(screen.getByRole('combobox',{ name:T.receiptLine }),{ target:{ value:LINE } })
  fireEvent.change(screen.getByLabelText(T.receivedQuantity),{ target:{ value:'4.25' } })
  fireEvent.change(screen.getByLabelText(T.receivedAt),{ target:{ value:'2026-11-29T11:00:00' } })
  fireEvent.change(screen.getByLabelText(`${T.bucketSequence} 1 · Free · ${T.remaining}: 10.25`),{ target:{ value:'4.25' } })
  fireEvent.click(screen.getByRole('button',{ name:T.createReceipt }))
  await waitFor(() => expect(changed).toHaveBeenCalledTimes(1))
  await screen.findByRole('option',{ name:/Draft/ })
  fireEvent.change(screen.getByRole('combobox',{ name:T.receiptDocument }),{ target:{ value:stored!.documentId } })
  await screen.findByRole('button',{ name:T.finalizeReceipt })
  fireEvent.change(screen.getByLabelText(T.receiptReason),{ target:{ value:'SENTETIK gerekçe' } })
  fireEvent.click(screen.getByRole('button',{ name:T.finalizeReceipt }))
  await waitFor(() => expect(changed).toHaveBeenCalledTimes(2))
  await screen.findByRole('option',{ name:/Effective/ })
  fireEvent.change(screen.getByRole('combobox',{ name:T.receiptDocument }),{ target:{ value:stored!.documentId } })
  fireEvent.click(await screen.findByRole('button',{ name:T.acceptReceipt }))
  await waitFor(() => expect(changed).toHaveBeenCalledTimes(3))
  expect(posts.map(post => post.path)).toEqual(['/api/v2/inventory/transfer-receipt-documents',`/api/v2/inventory/transfer-receipt-documents/${stored!.documentId}/finalize`,`/api/v2/inventory/transfers/${ID}/receive-lines/${LINE}`])
  expect(JSON.parse(String(posts[0]!.init.body)).lines[0].buckets).toEqual([{ sequence:1,receivedQuantity:'4.25' }])
  expect(JSON.parse(String(posts[2]!.init.body)).incomingDocument).toEqual({ kind:'inventory.transfer.incoming',id:stored!.documentId,lineId:stored!.lines[0]!.documentLineId })
})

it('retains exact C0, DEL and C1 reason rejection without widening the existing actor contract', () => {
  for (const code of [0, 1, 9, 10, 31, 127, 128, 159]) {
    expect(baseReceiptReason(`SENTETIK${String.fromCharCode(code)}gerekçe`)).toBe(false)
  }
  for (const code of [32, 126, 160]) {
    expect(baseReceiptReason(`SENTETIK${String.fromCharCode(code)}gerekçe`)).toBe(true)
  }
  const request = acceptRequest()
  for (const code of [0, 9, 31, 127]) {
    expect(isBaseReceiptAction({ ...request, actorId: `SENTETIK${String.fromCharCode(code)}actor` })).toBe(false)
  }
  // Actor identifiers previously excluded C0 and DEL only; this change does not select a new policy for C1.
  expect(isBaseReceiptAction({ ...request, actorId: `SENTETIK${String.fromCharCode(128)}actor` })).toBe(true)
})


it('settles the original create after a lost response using the native 200 replay and the unchanged key/body',async()=>{
 const document=draft()
 const request:BaseReceiptAction={transfer:transfer(),actorId:ACTOR,kind:'create',payload:{
  documentId:DOC,transferId:ID,expectedTransferVersion:transfer().version,receivedAtUtc:AT,
  lines:document.lines.map(line=>({documentLineId:line.documentLineId,transferLineId:line.transferLineId,receivedQuantity:line.receivedQuantity,buckets:[{sequence:1,receivedQuantity:'4.25'}]})),
 }}
 const reply={document,isReplay:true,originalCorrelationId:'SENTETIK-original'}
 const headers={'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original'}
 const fetcher=vi.fn().mockRejectedValueOnce(new TypeError('lost native response')).mockResolvedValueOnce(json(reply,200,headers))
 vi.stubGlobal('fetch',fetcher)
 expect((await sendBaseReceiptAction(C,request,'SENTETIK-original-key')).type).toBe('unknown')
 expect(await sendBaseReceiptAction(C,request,'SENTETIK-original-key')).toMatchObject({type:'applied',replayed:true,data:{kind:'document',document}})
 expect(fetcher.mock.calls[0]).toEqual(fetcher.mock.calls[1])
 for(const [status,isReplay] of [[201,true],[200,false]] as const){
  fetcher.mockResolvedValueOnce(json({...reply,isReplay},status,isReplay?headers:undefined))
  expect((await sendBaseReceiptAction(C,request,'SENTETIK-original-key')).type).toBe('unknown')
 }
 fetcher.mockResolvedValueOnce(json(reply,200,{'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-other'}))
 expect((await sendBaseReceiptAction(C,request,'SENTETIK-original-key')).type).toBe('unknown')
})
