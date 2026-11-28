import { describe, expect, it } from 'vitest'
import { decodeWorkDecisionPreview } from './workDecisionApi'

const company = 'aaaaaaaa-0000-4000-8000-000000000001'
const id = 'cccccccc-0000-4000-8000-000000000001'
const label = 'cccccccc-0000-4000-8000-000000000002'
const product = 'cccccccc-0000-4000-8000-000000000003'
const location = 'cccccccc-0000-4000-8000-000000000004'
const unit = 'cccccccc-0000-4000-8000-000000000005'
const profile = 'cccccccc-0000-4000-8000-000000000006'
const kind = 'inventory.stock-scrap.v1'
const proof = { labelId:label,labelVersion:'7',ownerKind:'Company',ownerId:company,custodianKind:'Company',custodianId:company,
  locationId:location,productId:product,block:'Free',unitId:unit,unitProfileId:profile,unitProfileVersion:'3',quantityScale:3,
  bookQuantity:'10',scrapQuantity:'0.125',remainingQuantity:'9.875',scrappedAtUtc:'2026-11-29T00:00:00Z',reason:'SENTETIK',
  recordedBy:'SENTETIK-maker',recordedAtUtc:'2026-11-29T00:01:00Z' }
const preview = { companyId:company,kind,itemId:id,documentLabel:'SENTETIK',sourceVersion:'1',pending:true,
  approvalReasonRequired:true,rejectionSupported:true,inventoryBaseUnitStockScrap:proof,
  rules:[{ruleCode:'inventory.stock-scrap-request',threshold:null,actual:'0.125',deviation:null,unit}],
  references:[{role:'inventory-label',label:'SENTETIK',recordId:label,link:null},
    {role:'product',label:'SENTETIK',recordId:product,link:null},{role:'location',label:'SENTETIK',recordId:location,link:null}] }

describe('native Work base-unit scrap transport', () => {
  it('keeps exact native quantities and frozen unit proof without a kg field', () => {
    const result = decodeWorkDecisionPreview(preview,company,kind,id)
    expect(result?.inventoryBaseUnitStockScrap?.scrapQuantity).toBe('0.125')
    expect(result?.inventoryStockScrap).toBeUndefined()
  })
  it.each([{unitId:id},{unitId:''},{unitProfileVersion:'0'},{quantityScale:2},{quantityScale:29},
    {scrapQuantity:'0.1250'},{scrapQuantity:0.125},{scrapQuantity:'1e-3'},{bookQuantity:'0'},{bookKg:'10'},
    {unitCost:'5'},{bookPieceCount:10}])('refuses malformed or price-bearing evidence %j', delta => {
    const candidate = {...preview,inventoryBaseUnitStockScrap:{...proof,...delta}}
    // A different valid unit id must still match the original rule proof.
    expect(decodeWorkDecisionPreview(candidate,company,kind,id)).toBeNull()
  })
  it('refuses mixed legacy proof and wrong-kind proof', () => {
    expect(decodeWorkDecisionPreview({...preview,inventoryStockScrap:{}},company,kind,id)).toBeNull()
    expect(decodeWorkDecisionPreview({...preview,kind:'inventory.stock-count.v1'},company,'inventory.stock-count.v1',id)).toBeNull()
  })
})
