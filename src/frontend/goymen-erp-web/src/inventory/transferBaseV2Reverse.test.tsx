import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { initialShellState } from '../shell/shellState'
import { BaseUnitTransferReversePanel } from './BaseUnitTransferReversePanel'
import { eligibleReverseLabel, isBaseReverseRequest, sendBaseReverse, type BaseReverseRequest } from './transferBaseV2ReverseApi'
import type { BaseTransfer, BasePlanCandidate } from './transferBaseV2Contract'
import { BASE_TRANSFER_TEXT as T } from './transferBaseV2Text'
const C = '11111111-1111-4111-8111-111111111111', ID = '22222222-2222-4222-8222-222222222222', LINE = '33333333-3333-4333-8333-333333333333'
const DOC = '44444444-4444-4444-8444-444444444444', DL = '55555555-5555-4555-8555-555555555555', REV = '66666666-6666-4666-8666-666666666666', RL = '77777777-7777-4777-8777-777777777777'
const AT = '2026-11-29T08:00:00Z'
const source = (): BaseTransfer => ({ companyId:C,transferId:ID,version:'9007199254740993',status:'Accepted',sourceLocationId:C,destinationLocationId:ID,
  sourceCustodianKind:'Company',sourceCustodianId:C,destinationCustodianKind:'Company',destinationCustodianId:C,plannedAtUtc:AT,dispatchedAtUtc:AT,
  lines:[{ lineId:LINE,labelId:ID,expectedLabelVersion:'2',unitId:C,unitProfileId:C,unitProfileVersion:'1',quantityScale:2,plannedQuantity:'4.25',dispatchedQuantity:'4.25',
    acceptedQuantity:'4.25',remainingTransitQuantity:'0',status:'Accepted',buckets:[{ sequence:1,block:'Free',dispatchedQuantity:'4.25',acceptedQuantity:'4.25',remainingTransitQuantity:'0' }],
    acceptances:[{ sequence:1,acceptedAtUtc:AT,acceptedQuantity:'4.25',receiptDocumentId:DOC,receiptDocumentLineId:DL,labelVersionAfterAcceptance:'4' }] }] })
const candidate = (): BasePlanCandidate => ({ hasActiveAllocation:false,physical:{ companyId:C,labelId:ID,labelVersion:'9',labelCode:'SENTETIK-ETIKET',productId:C,productVersion:'SENTETIK-v1',lotId:C,
  quantityKind:'BaseUnit',unitId:C,unitProfileId:C,unitProfileVersion:1,quantityScale:2,physicalQuantity:'4.25',freePhysicalQuantity:'4.25',blockedPhysicalQuantity:'0',quantityKg:null,costStatus:'NotProjected',
  balances:[{ ownerKind:'Company',ownerId:C,custodianKind:'Company',custodianId:C,locationId:ID,block:'Free',quantity:'4.25',quantityKg:null,pieceCount:null }] } })
const request = (): BaseReverseRequest => ({ original:source(),currentLabel:candidate(),payload:{ reverseTransferId:REV,expectedOriginalVersion:source().version,plannedAtUtc:AT,reason:'SENTETIK ters plan',
  lines:[{ lineId:RL,originalLineId:LINE,originalAcceptanceSequence:1,expectedLabelVersion:'9',plannedQuantity:'1.25' }] } })
function result(input = request().payload) {
  return { transfer:{ ...source(),transferId:input.reverseTransferId,version:'1',status:'Planned',sourceLocationId:ID,destinationLocationId:C,plannedAtUtc:input.plannedAtUtc,dispatchedAtUtc:null,
    lines:[{ ...source().lines[0],lineId:input.lines[0]!.lineId,expectedLabelVersion:input.lines[0]!.expectedLabelVersion,plannedQuantity:input.lines[0]!.plannedQuantity,dispatchedQuantity:null,
      acceptedQuantity:'0',remainingTransitQuantity:null,status:'Planned',acceptances:[],buckets:undefined }] },
    reversal:{ reverseTransferId:input.reverseTransferId,originalTransferId:ID,reason:input.reason,lines:[{ lineId:input.lines[0]!.lineId,originalLineId:LINE,originalAcceptanceSequence:1,
      acceptedQuantity:'4.25',plannedQuantity:input.lines[0]!.plannedQuantity,receiptDocumentId:DOC,receiptDocumentLineId:DL }] } }
}
const shell = { ...initialShellState,phase:'idle' as const,sessionBinding:'SENTETIK-session',sessionEpoch:1,committedContextRevision:1,
  activeContext:{ userId:'SENTETIK-actor',scopeMode:'single' as const,companyId:C,capabilityGeneration:'g1',capabilities:['inventory.stock-transfer.write'] } }
const security = vi.hoisted(() => ({ capture:vi.fn(() => ({ companyId:'11111111-1111-4111-8111-111111111111',sessionEpoch:1 })),report:vi.fn() }))
vi.mock('../shell/shellContext',() => ({ useShellState:() => shell }))
vi.mock('../shell/useAuthBoundary',() => ({ useAuthBoundary:() => security }))
afterEach(() => { cleanup(); sessionStorage.clear(); vi.unstubAllGlobals() })
it('uses real current owner label version instead of the historical acceptance version', () => {
  expect(eligibleReverseLabel(source(),LINE,candidate())).toBe(true)
  expect(isBaseReverseRequest(request())).toBe(true)
  const value = request()
  expect(isBaseReverseRequest({ ...value,payload:{ ...value.payload,lines:[{ ...value.payload.lines[0],expectedLabelVersion:'4' }] } })).toBe(false)
  expect(isBaseReverseRequest({ ...value,payload:{ ...value.payload,lines:[{ ...value.payload.lines[0],originalAcceptanceSequence:2 }] } })).toBe(false)
  expect(eligibleReverseLabel(source(),LINE,{ ...candidate(),physical:{ ...candidate().physical,balances:[{ ...candidate().physical.balances[0]!,locationId:C }] } })).toBe(false)
})
it('requires exact reverse source occurrence and document link in the native success', async () => {
  vi.stubGlobal('fetch',vi.fn(async () => new Response(JSON.stringify(result()),{ status:201 })))
  expect(await sendBaseReverse(C,request(),'SENTETIK-key')).toEqual(expect.objectContaining({ type:'applied',replayed:false }))
  const wrong = result(); wrong.reversal.lines[0]!.receiptDocumentLineId = LINE
  vi.stubGlobal('fetch',vi.fn(async () => new Response(JSON.stringify(wrong),{ status:201 })))
  expect(await sendBaseReverse(C,request(),'SENTETIK-key')).toEqual({ type:'unknown',reason:'unexpected' })
})
it('retains opaque replay identity and closes an owner mismatch before sending', async () => {
  const fetcher = vi.fn(async () => new Response(JSON.stringify(result()),{ status:200,headers:{ 'Idempotency-Replayed':'true','Idempotency-Original-Correlation-Id':'SENTETIK-original' } })); vi.stubGlobal('fetch',fetcher)
  expect(await sendBaseReverse(C,request(),'SENTETIK-key')).toEqual(expect.objectContaining({ type:'applied',replayed:true }))
  expect(await sendBaseReverse(ID,request(),'SENTETIK-key')).toEqual({ type:'unknown',reason:'unexpected' })
  expect(fetcher).toHaveBeenCalledTimes(1)
})
it('binds the chosen real acceptance occurrence and explicit quantity to a freshly selected matching native label', async () => {
  sessionStorage.clear()
  const client = new QueryClient({ defaultOptions:{ queries:{ retry:false,gcTime:0,refetchOnWindowFocus:false } } }), planned = vi.fn<(transfer:BaseTransfer) => void>()
  const posts:RequestInit[] = []
  vi.stubGlobal('fetch',vi.fn(async (_input:RequestInfo | URL,init?:RequestInit) => {
    if (init?.method === 'POST') { posts.push(init); return new Response(JSON.stringify(result(JSON.parse(String(init.body)))),{ status:201 }) }
    return new Response(JSON.stringify({ companyId:C,query:null,limit:25,items:[candidate()],searchWindowFull:false }),{ status:200 })
  }))
  const view = render(<QueryClientProvider client={client}><BaseUnitTransferReversePanel transfer={source()} namespace="SENTETIK" onPlanned={planned} /></QueryClientProvider>)
  fireEvent.change(screen.getByRole('combobox',{ name:T.originalAcceptance }),{ target:{ value:JSON.stringify([LINE,1]) } })
  await screen.findByRole('option',{ name:'SENTETIK-ETIKET · Kaynak sürümü: 9' })
  fireEvent.change(screen.getByRole('combobox',{ name:T.currentReverseLabel }),{ target:{ value:ID } })
  fireEvent.change(screen.getByLabelText(T.reverseQuantity),{ target:{ value:'1.25' } })
  fireEvent.change(screen.getByLabelText(T.reverseAt),{ target:{ value:'2026-11-29T12:00:00' } })
  fireEvent.change(screen.getByLabelText(T.reverseReason),{ target:{ value:'SENTETIK ters plan' } })
  fireEvent.click(screen.getByRole('button',{ name:T.reverseHeading }))
  await waitFor(() => expect(planned).toHaveBeenCalledTimes(1))
  expect(JSON.parse(String(posts[0]!.body)).lines).toEqual([expect.objectContaining({ originalLineId:LINE,originalAcceptanceSequence:1,expectedLabelVersion:'9',plannedQuantity:'1.25' })])
  expect(String(posts[0]!.body)).not.toContain('Kg')
  view.unmount(); client.clear()
})
