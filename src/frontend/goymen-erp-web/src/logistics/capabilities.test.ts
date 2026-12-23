/**
 * The Logistics lane's mount ids, routes and screen ids are pinned to the backend provider's TEXT
 * (`LogisticsShellCapabilityProvider.cs`, LOG-4a #350). A backend rename turns this red instead of
 * leaving a screen silently unmounted. Read with Node's own `fs` (the test runner's process), as the
 * Manufacturing OpenAPI pin does: the file lives outside the web package.
 *
 * Availability is pinned too: after #358's exact-head staged-profile browser acceptance, all three
 * declarations are published. A future partial or accidental rollback turns this red.
 */

import { describe, expect, it } from 'vitest'
import { matchPath } from 'react-router'
import { LOGISTICS_CAPABILITY, LOGISTICS_NAV_LABEL, LOGISTICS_ROUTE, LOGISTICS_SCREEN_ID, instructionDetailRoute } from './capabilities'
import { DISPATCH_KG_CAPABILITY } from './dispatchKilogramsContract'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
// Vitest runs from the web package (`npm test` in src/frontend/goymen-erp-web).
const providerText = fs.readFileSync(
  path.resolve(
    nodeProcess.cwd(),
    '../../backend/Modules/Logistics/GoymenERP.Modules.Logistics.Infrastructure/Shell/LogisticsShellCapabilityProvider.cs',
  ),
  'utf8',
)

const constant = (name: string): string => {
  const match = new RegExp(`public const string ${name} = "([^"]+)";`).exec(providerText)
  if (match === null) throw new Error(`the provider declares no ${name}`)
  return match[1]
}

const declaration = (constantName: string): string => {
  const marker = `new ShellCapabilityDeclaration(${constantName},`
  const start = providerText.indexOf(marker)
  if (start < 0) throw new Error(`the provider declares no ${constantName} capability`)
  const end = providerText.indexOf('),', start)
  if (end < 0) throw new Error(`the provider ${constantName} declaration is incomplete`)
  return providerText.slice(start, end + 2)
}

describe('Logistics lane ↔ backend shell provider', () => {
  it('declares the same capability ids the provider does', () => {
    expect(constant('ListCapabilityId')).toBe(LOGISTICS_CAPABILITY.instructionsList)
    expect(constant('CreateCapabilityId')).toBe(LOGISTICS_CAPABILITY.instructionsCreate)
    expect(constant('DetailCapabilityId')).toBe(LOGISTICS_CAPABILITY.instructionsDetail)
  })

  it('mounts the same routes, and the same master v3 §27.8 screen ids', () => {
    expect(constant('ListRoutePath')).toBe(LOGISTICS_ROUTE.list)
    expect(constant('CreateRoutePath')).toBe(LOGISTICS_ROUTE.create)
    expect(constant('DetailRoutePath')).toBe(LOGISTICS_ROUTE.detail)
    expect(constant('ListScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.instructionsList])
    expect(constant('CreateScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.instructionsCreate])
    expect(constant('DetailScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.instructionsDetail])
  })

  it('preserves accepted route availability and stages the two new plan-excess purposes', () => {
    // The declaration form ends with `)`; the provider's doc comment mentions the same words inside `<c>…</c>`.
    expect(constant('OwnerContractVersion')).toBe('1.18')
    // Published native screens/child controls and paired Work purposes; the two legacy plan-excess purposes remain staged.
    expect((providerText.match(/ImplementationAvailable: true[),]/g) ?? []).length).toBe(18)
    expect((providerText.match(/ImplementationAvailable: false/g) ?? []).length).toBe(2)
  })

  it('keeps plan-excess preparation a child control and approval a separate narrow staged route', () => {
    expect(constant('PlanExcessPrepareCapabilityId')).toBe(LOGISTICS_CAPABILITY.planExcessPrepare)
    expect(constant('PlanExcessApproveCapabilityId')).toBe(LOGISTICS_CAPABILITY.planExcessApprove)
    expect(constant('PlanExcessApproveRoutePath')).toBe(LOGISTICS_ROUTE.planExcessApprove)
    expect(constant('PlanExcessApproveScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.planExcessApprove])
    const prepare = declaration('PlanExcessPrepareCapabilityId')
    expect(prepare).toContain('ParentCapabilityId: DetailCapabilityId')
    expect(prepare).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(prepare).toContain('LogisticsPermissionManifestV1.LoadsRecord')
    expect(prepare).toContain('ImplementationAvailable: false')
    const approve = declaration('PlanExcessApproveCapabilityId')
    expect(approve).toContain('ErpPermissions.LogisticsShipmentPlanExcessApprove')
    expect(approve).toContain('ImplementationAvailable: false')
    expect(approve).not.toContain('ParentCapabilityId:')
    expect(approve).not.toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(approve).not.toContain('LogisticsPermissionManifestV1.LoadsRecord')
    expect(approve).not.toContain('LogisticsPermissionManifestV1.ShipmentsRecord')
  })

  it('pins the shipment and delivery child controls to detail with separate authorities', () => {
    expect(constant('ShipmentCapabilityId')).toBe('logistics.shipments.record')
    expect(constant('DeliveryCapabilityId')).toBe('logistics.deliveries.record')
    expect((providerText.match(/ParentCapabilityId: DetailCapabilityId/g) ?? []).length).toBe(9)

    const shipment = declaration('ShipmentCapabilityId')
    expect(shipment).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(shipment).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(shipment).toContain('LogisticsPermissionManifestV1.ShipmentsRecord')
    expect(shipment).toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
    expect(shipment).toContain('ParentCapabilityId: DetailCapabilityId')
    expect(shipment).not.toContain('LogisticsPermissionManifestV1.DeliveriesRecord')

    const delivery = declaration('DeliveryCapabilityId')
    expect(delivery).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(delivery).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(delivery).toContain('LogisticsPermissionManifestV1.DeliveriesRecord')
    expect(delivery).toContain('ParentCapabilityId: DetailCapabilityId')
    expect(delivery).not.toContain('LogisticsPermissionManifestV1.ShipmentsRecord')
    expect(delivery).not.toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
  })

  it('pins the four customer-return controls to detail with their exact authorities', () => {
    expect(constant('CustomerReturnsReadCapabilityId')).toBe('logistics.customer-returns.read')
    expect(constant('CustomerReturnsRequestCapabilityId')).toBe('logistics.customer-returns.request')
    expect(constant('CustomerReturnsApproveCapabilityId')).toBe('logistics.customer-returns.approve')
    expect(constant('CustomerReturnsRejectCapabilityId')).toBe('logistics.customer-returns.reject')

    const read = declaration('CustomerReturnsReadCapabilityId')
    expect(read).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(read).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(read).toContain('LogisticsPermissionManifestV1.CustomerReturnsRead')
    expect(read).not.toContain('LogisticsPermissionManifestV1.CustomerReturnsRequest')
    expect(read).not.toContain('LogisticsPermissionManifestV1.CustomerReturnsDecision')
    expect(read).not.toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
    expect(read).toContain('ParentCapabilityId: DetailCapabilityId')

    const request = declaration('CustomerReturnsRequestCapabilityId')
    expect(request).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(request).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(request).toContain('LogisticsPermissionManifestV1.CustomerReturnsRead')
    expect(request).toContain('LogisticsPermissionManifestV1.CustomerReturnsRequest')
    expect(request).not.toContain('LogisticsPermissionManifestV1.CustomerReturnsDecision')
    expect(request).not.toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
    expect(request).toContain('ParentCapabilityId: DetailCapabilityId')

    const approve = declaration('CustomerReturnsApproveCapabilityId')
    expect(approve).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(approve).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(approve).toContain('LogisticsPermissionManifestV1.CustomerReturnsRead')
    expect(approve).toContain('LogisticsPermissionManifestV1.CustomerReturnsDecision')
    expect(approve).toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
    expect(approve).not.toContain('LogisticsPermissionManifestV1.CustomerReturnsRequest')
    expect(approve).toContain('ParentCapabilityId: DetailCapabilityId')

    const reject = declaration('CustomerReturnsRejectCapabilityId')
    expect(reject).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
    expect(reject).toContain('LogisticsPermissionManifestV1.InstructionsRead')
    expect(reject).toContain('LogisticsPermissionManifestV1.CustomerReturnsRead')
    expect(reject).toContain('LogisticsPermissionManifestV1.CustomerReturnsDecision')
    expect(reject).not.toContain('LogisticsPermissionManifestV1.CustomerReturnsRequest')
    expect(reject).not.toContain('ErpPermissions.InventoryPhysicalAllocationWrite')
    expect(reject).toContain('ParentCapabilityId: DetailCapabilityId')
  })

  it('AT-025: declares the two operations sections as separate screens, each behind its own read name', () => {
    expect(constant('SalesWorkCapabilityId')).toBe(LOGISTICS_CAPABILITY.operationsSales)
    expect(constant('PurchaseWorkCapabilityId')).toBe(LOGISTICS_CAPABILITY.operationsPurchase)
    expect(constant('SalesWorkRoutePath')).toBe(LOGISTICS_ROUTE.operationsSales)
    expect(constant('PurchaseWorkRoutePath')).toBe(LOGISTICS_ROUTE.operationsPurchase)
    expect(constant('SalesWorkScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.operationsSales])
    expect(constant('PurchaseWorkScreenId')).toBe(LOGISTICS_SCREEN_ID[LOGISTICS_CAPABILITY.operationsPurchase])
    const sales = declaration('SalesWorkCapabilityId')
    expect(sales).toContain('LogisticsPermissionManifestV1.OperationsSalesWorkRead')
    expect(sales).not.toContain('LogisticsPermissionManifestV1.OperationsPurchaseWorkRead')
    expect(sales).not.toContain('ParentCapabilityId')
    const purchase = declaration('PurchaseWorkCapabilityId')
    expect(purchase).toContain('LogisticsPermissionManifestV1.OperationsPurchaseWorkRead')
    expect(purchase).not.toContain('LogisticsPermissionManifestV1.OperationsSalesWorkRead')
    expect(purchase).not.toContain('ParentCapabilityId')
    expect(matchPath(LOGISTICS_ROUTE.operationsSales, LOGISTICS_ROUTE.operationsPurchase)).toBeNull()
    expect(LOGISTICS_NAV_LABEL[LOGISTICS_CAPABILITY.operationsSales]).not.toBe('')
    expect(LOGISTICS_NAV_LABEL[LOGISTICS_CAPABILITY.operationsPurchase]).not.toBe('')
  })

  it('the detail link helper matches the mounted pattern and the detail has no nav entry', () => {
    const id = '7b1c0f2e-0000-4a00-8000-000000000002'
    expect(matchPath(LOGISTICS_ROUTE.detail, instructionDetailRoute(id))?.params.instructionId).toBe(id)
    expect(matchPath(LOGISTICS_ROUTE.detail, LOGISTICS_ROUTE.create)?.params.instructionId).toBe('yeni')
    expect(LOGISTICS_NAV_LABEL[LOGISTICS_CAPABILITY.instructionsDetail]).toBe('')
    // One entry point per creation route: the create screen has no nav entry either; the L-02 list links to it.
    expect(LOGISTICS_NAV_LABEL[LOGISTICS_CAPABILITY.instructionsCreate]).toBe('')
    expect(LOGISTICS_NAV_LABEL[LOGISTICS_CAPABILITY.instructionsList]).not.toBe('')
  })
})


it('pairs the native return weighing control with existing weighing authority and no decision or stock grant', () => {
  expect(constant('CustomerReturnsWeighingRecordCapabilityId')).toBe('logistics.customer-returns.record-weighing')
  const weighing = declaration('CustomerReturnsWeighingRecordCapabilityId')
  expect(weighing).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
  expect(weighing).toContain('ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead')
  expect(weighing).toContain('ShellCapabilityScopeRequirement.CompanyWide')
  for (const permission of ['InstructionsRead', 'CustomerReturnsRead', 'WeighingsRecord'])
    expect(weighing).toContain(`LogisticsPermissionManifestV1.${permission}`)
  expect(weighing).not.toContain('CustomerReturnsDecision')
  expect(weighing).not.toContain('InventoryPhysicalAllocationWrite')
  expect(weighing).toContain('ImplementationAvailable: true')
  expect(weighing).toContain('ParentCapabilityId: DetailCapabilityId')
})

it('declares the dispatch note weighing-difference read as a detail control under its existing read name only', () => {
  expect(constant('WeighingDifferenceReadCapabilityId')).toBe(DISPATCH_KG_CAPABILITY.read)
  const read = declaration('WeighingDifferenceReadCapabilityId')
  expect(read).toContain('DetailCapabilityId, DetailRoutePath, DetailScreenId')
  expect(read).toContain('ShellCapabilityScopeRequirement.CompanyWide')
  for (const permission of ['InstructionsRead', 'WeighingDifferencesRead'])
    expect(read).toContain(`LogisticsPermissionManifestV1.${permission}`)
  for (const permission of ['WeighingDifferencesRecord', 'WeighingDifferencesApprove'])
    expect(read).not.toContain(`LogisticsPermissionManifestV1.${permission}`)
  expect(read).toContain('ImplementationAvailable: true')
  expect(read).toContain('ParentCapabilityId: DetailCapabilityId')
})
