import { describe, expect, it } from 'vitest'
import { matchRoutes } from 'react-router'
import {
  SETTINGS_CAPABILITY,
  SETTINGS_FINANCE_POLICY_CONTROL,
  SETTINGS_EXCHANGE_RATE_CONTROL,
  SETTINGS_NAV_LABEL,
  SETTINGS_ROUTE,
} from '../settings/capabilities'
import { settingsRoutes } from '../settings/settingsRoutes'
import { NAV_CAPABILITIES } from './AppShell'
import { CAPABILITY, CAPABILITY_NAV_LABEL, CAPABILITY_ROUTE } from './capabilities'
import { NAV_GROUPS, SETTINGS_CATEGORIES, SETTINGS_SCREENS } from './navigation'
import { FINANCE_POLICY_CAPS } from '../settings/financePolicyContract'

describe('shell ↔ Settings discount limit screen contract (SAT-D61…D70)', () => {
  it('mounts the four finance policy families with registered purpose controls and matching menu labels', () => {
    expect(SETTINGS_CAPABILITY.financePolicies).toBe(FINANCE_POLICY_CAPS.prepare)
    expect(SETTINGS_FINANCE_POLICY_CONTROL.publish).toBe(FINANCE_POLICY_CAPS.publish)
    expect(SETTINGS_FINANCE_POLICY_CONTROL.publishCritical).toBe(FINANCE_POLICY_CAPS.publishCritical)
    for (const [id, ownerId] of [
      [CAPABILITY.settingsFinancePolicies, SETTINGS_CAPABILITY.financePolicies],
      [CAPABILITY.settingsCashDifferencePolicies, SETTINGS_CAPABILITY.cashDifferencePolicies],
      [CAPABILITY.settingsBankInstitutions, SETTINGS_CAPABILITY.bankInstitutions],
      [CAPABILITY.settingsCollateralRatePolicies, SETTINGS_CAPABILITY.collateralRatePolicies],
    ] as const) {
      expect(id).toBe(ownerId)
      expect(CAPABILITY_ROUTE[id]).toBe(SETTINGS_ROUTE[ownerId])
      expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[ownerId])
      expect(NAV_CAPABILITIES).toContain(id)
      expect(matchRoutes(settingsRoutes, SETTINGS_ROUTE[ownerId])?.at(-1)?.route.path).toBe(SETTINGS_ROUTE[ownerId].slice(1))
      expect(settingsRoutes.filter(route => route.path === SETTINGS_ROUTE[ownerId].slice(1))).toHaveLength(1)
    }
  })

  it('keeps sales and purchasing subcontract tax settings on distinct routes and menu entries', () => {
    for (const [id, ownerId, path] of [
      [CAPABILITY.settingsSalesSubcontractTax, SETTINGS_CAPABILITY.salesSubcontractTax, '/ayarlar/satis-fason-vergi-varsayilani'],
      [CAPABILITY.settingsPurchasingSubcontractTax, SETTINGS_CAPABILITY.purchasingSubcontractTax, '/ayarlar/alis-fason-vergi-varsayilani'],
    ] as const) {
      expect(id).toBe(ownerId)
      expect(CAPABILITY_ROUTE[id]).toBe(path)
      expect(SETTINGS_ROUTE[ownerId]).toBe(path)
      expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[ownerId])
      expect(NAV_CAPABILITIES.filter(item => item === id)).toHaveLength(1)
      expect(SETTINGS_SCREENS.filter(item => item === id)).toHaveLength(1)
      expect(matchRoutes(settingsRoutes, path)?.at(-1)?.route.path).toBe(path.slice(1))
    }
  })
  it('mounts warehouse transfer scale policy with exactly one settings navigation entry', () => {
    const id = CAPABILITY.settingsWarehouseTransferScale
    expect(id).toBe(SETTINGS_CAPABILITY.warehouseTransferScale)
    expect(CAPABILITY_ROUTE[id]).toBe(SETTINGS_ROUTE[id])
    expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[id])
    expect(NAV_CAPABILITIES.filter(item => item === id)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(id)
    expect(matchRoutes(settingsRoutes, '/ayarlar/depo-transfer-tartisi')?.at(-1)?.route.path).toBe('ayarlar/depo-transfer-tartisi')
  })
  it('mounts the overdelivery thresholds once under Settings authority', () => {
    const id = CAPABILITY.settingsGoodsReceiptOverdelivery
    expect(id).toBe(SETTINGS_CAPABILITY.goodsReceiptOverdelivery)
    expect(CAPABILITY_ROUTE[id]).toBe(SETTINGS_ROUTE[id])
    expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[id])
    expect(NAV_CAPABILITIES.filter(item => item === id)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(id)
    expect(matchRoutes(settingsRoutes, '/ayarlar/fazla-teslim-esikleri')?.at(-1)?.route.path).toBe('ayarlar/fazla-teslim-esikleri')
  })
  it('mounts the weighing-difference rate once under Settings authority', () => {
    const id = CAPABILITY.settingsWeighingDifference
    expect(id).toBe(SETTINGS_CAPABILITY.weighingDifference)
    expect(CAPABILITY_ROUTE[id]).toBe(SETTINGS_ROUTE[id])
    expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[id])
    expect(NAV_CAPABILITIES.filter(item => item === id)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(id)
    expect(matchRoutes(settingsRoutes, '/ayarlar/satis-kantar-farki-orani')?.at(-1)?.route.path).toBe('ayarlar/satis-kantar-farki-orani')
  })
  it('mounts the company invoice variance policy once under Settings authority', () => {
    const id = CAPABILITY.settingsPurchaseInvoiceVariance
    expect(id).toBe(SETTINGS_CAPABILITY.purchaseInvoiceVariance)
    expect(CAPABILITY_ROUTE[id]).toBe(SETTINGS_ROUTE[id])
    expect(CAPABILITY_NAV_LABEL[id]).toBe(SETTINGS_NAV_LABEL[id])
    expect(NAV_CAPABILITIES.filter(item => item === id)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(id)
    expect(matchRoutes(settingsRoutes, '/ayarlar/alis-fatura-fark-toleransi')?.at(-1)?.route.path)
      .toBe('ayarlar/alis-fatura-fark-toleransi')
  })
  it('mirrors the owner id, route and label, with exactly one navigation entry under Ayarlar', () => {
    expect(CAPABILITY.settingsSalesDiscountLimits).toBe(SETTINGS_CAPABILITY.salesDiscountLimits)
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsSalesDiscountLimits]).toBe(
      SETTINGS_ROUTE[SETTINGS_CAPABILITY.salesDiscountLimits],
    )
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsSalesDiscountLimits]).toBe(
      SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.salesDiscountLimits],
    )
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsSalesDiscountLimits)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(CAPABILITY.settingsSalesDiscountLimits)
  })

  it('mounts each static Settings route declared by the owner', () => {
    expect(settingsRoutes).toHaveLength(Object.keys(SETTINGS_ROUTE).length)
    expect(matchRoutes(settingsRoutes, '/ayarlar/iskonto-limitleri')?.at(-1)?.route.path).toBe('ayarlar/iskonto-limitleri')
    expect(matchRoutes(settingsRoutes, '/ayarlar/vergi')?.at(-1)?.route.path).toBe('ayarlar/vergi')
    expect(matchRoutes(settingsRoutes, '/ayarlar/kurlar')?.at(-1)?.route.path).toBe('ayarlar/kurlar')
    expect(matchRoutes(settingsRoutes, '/ayarlar/teslim-toleransi')?.at(-1)?.route.path).toBe('ayarlar/teslim-toleransi')
    expect(matchRoutes(settingsRoutes, '/ayarlar/onay-esikleri')?.at(-1)?.route.path).toBe('ayarlar/onay-esikleri')
    expect(matchRoutes(settingsRoutes, '/ayarlar/giris-deneme-siniri')?.at(-1)?.route.path).toBe(
      'ayarlar/giris-deneme-siniri',
    )
    expect(matchRoutes(settingsRoutes, '/ayarlar/birim-cevrim-politikasi')?.at(-1)?.route.path).toBe(
      'ayarlar/birim-cevrim-politikasi',
    )
    expect(matchRoutes(settingsRoutes, '/ayarlar/birim-profilleri')?.at(-1)?.route.path).toBe('ayarlar/birim-profilleri')
    expect(matchRoutes(settingsRoutes, '/ayarlar/is-merkezi-kapasitesi')?.at(-1)?.route.path).toBe(
      'ayarlar/is-merkezi-kapasitesi',
    )
    expect(matchRoutes(settingsRoutes, '/ayarlar/referans-listeleri')?.at(-1)?.route.path).toBe('ayarlar/referans-listeleri')
    expect(matchRoutes(settingsRoutes, '/ayarlar/uretim-referans-listeleri')?.at(-1)?.route.path).toBe(
      'ayarlar/uretim-referans-listeleri',
    )
  })

  it('mirrors the MOD-03 tax master id, route and label, with one navigation entry under Ayarlar', () => {
    expect(CAPABILITY.settingsTaxMaster).toBe(SETTINGS_CAPABILITY.taxMaster)
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsTaxMaster]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.taxMaster])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsTaxMaster]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.taxMaster])
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsTaxMaster)).toHaveLength(1)
    expect(SETTINGS_SCREENS).toContain(CAPABILITY.settingsTaxMaster)
  })

  it('mirrors the F-025 exchange rate id, route and label, with one Ana Veriler entry and no control in the sidebar', () => {
    expect(CAPABILITY.settingsExchangeRates).toBe(SETTINGS_CAPABILITY.exchangeRates)
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsExchangeRates]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.exchangeRates])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsExchangeRates]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.exchangeRates])
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsExchangeRates)).toHaveLength(1)
    const entries = SETTINGS_SCREENS
    expect(entries).toContain(CAPABILITY.settingsExchangeRates)
    // Ana Veriler holds it: after the organization entries, before the Sistem Yönetimi section starts.
    expect(entries.indexOf(CAPABILITY.settingsExchangeRates)).toBeLessThan(entries.indexOf(CAPABILITY.identityAssignmentsList))
    for (const control of Object.values(SETTINGS_EXCHANGE_RATE_CONTROL)) {
      expect(NAV_CAPABILITIES as readonly string[]).not.toContain(control)
      expect(Object.keys(CAPABILITY_ROUTE)).not.toContain(control)
    }
  })

  it('mirrors the F-029 S4b sales policy ids, routes and labels, each with one Ayarlar entry before Sistem Yönetimi', () => {
    const pairs = [
      [CAPABILITY.settingsSalesDeliveryTolerance, SETTINGS_CAPABILITY.salesDeliveryTolerance],
      [CAPABILITY.settingsSalesApprovalThresholds, SETTINGS_CAPABILITY.salesApprovalThresholds],
    ] as const
    const entries = SETTINGS_SCREENS
    for (const [shellId, settingsId] of pairs) {
      expect(shellId).toBe(settingsId)
      expect(CAPABILITY_ROUTE[shellId]).toBe(SETTINGS_ROUTE[settingsId])
      expect(CAPABILITY_NAV_LABEL[shellId]).toBe(SETTINGS_NAV_LABEL[settingsId])
      expect(NAV_CAPABILITIES.filter((item) => item === shellId)).toHaveLength(1)
      expect(entries).toContain(shellId)
      expect(entries.indexOf(shellId)).toBeLessThan(entries.indexOf(CAPABILITY.identityAssignmentsList))
    }
    expect(SETTINGS_CAPABILITY.salesDeliveryTolerance).toBe('settings.sales-delivery-tolerances.manage')
    expect(SETTINGS_CAPABILITY.salesApprovalThresholds).toBe('settings.sales-approval-thresholds.manage')
  })

  it('mirrors the KIM-D34 login attempt limit, KIM-D37 unit conversion and F-029 unit profile ids, routes and labels, one entry each', () => {
    const pairs = [
      [CAPABILITY.settingsLoginRateLimit, SETTINGS_CAPABILITY.loginRateLimit],
      [CAPABILITY.settingsUnitConversionPolicy, SETTINGS_CAPABILITY.unitConversionPolicy],
      [CAPABILITY.settingsUnitProfiles, SETTINGS_CAPABILITY.unitProfiles],
      [CAPABILITY.settingsMoneyProfiles, SETTINGS_CAPABILITY.moneyProfiles],
      [CAPABILITY.settingsSalesContractDiscountLimit, SETTINGS_CAPABILITY.salesContractDiscountLimit],
      [CAPABILITY.settingsCollateralTypes, SETTINGS_CAPABILITY.collateralTypes],
      [CAPABILITY.settingsFinanceOpeningPeriod, SETTINGS_CAPABILITY.financeOpeningPeriod],
      [CAPABILITY.settingsManufacturingScrapCost, SETTINGS_CAPABILITY.manufacturingScrapCost],
      [CAPABILITY.settingsNotificationRetention, SETTINGS_CAPABILITY.notificationRetention],
      [CAPABILITY.settingsWorkApprovalDuration, SETTINGS_CAPABILITY.workApprovalDuration],
      [CAPABILITY.settingsAiGateway, SETTINGS_CAPABILITY.aiGateway],
      [CAPABILITY.settingsLegalDeadlineCalendar, SETTINGS_CAPABILITY.legalDeadlineCalendar],
      [CAPABILITY.settingsLegalDeadlines, SETTINGS_CAPABILITY.legalDeadlines],
      [CAPABILITY.settingsDocumentNumberSeries, SETTINGS_CAPABILITY.documentNumberSeries],
      [CAPABILITY.settingsManufacturingParameters, SETTINGS_CAPABILITY.manufacturingParameters],
      [CAPABILITY.settingsManufacturingTolerances, SETTINGS_CAPABILITY.manufacturingTolerances],
    ] as const
    const settingsEntries = SETTINGS_SCREENS
    const workEntries = NAV_GROUPS.find((group) => group.id === 'work')?.entries ?? []
    // Menü dilimi 6a: the upcoming legal deadlines are daily work, drawn in Çalışma Merkezi; the rest stay in Ayarlar.
    for (const [shellId, settingsId] of pairs) {
      expect(shellId).toBe(settingsId)
      expect(CAPABILITY_ROUTE[shellId]).toBe(SETTINGS_ROUTE[settingsId])
      expect(CAPABILITY_NAV_LABEL[shellId]).toBe(SETTINGS_NAV_LABEL[settingsId])
      expect(NAV_CAPABILITIES.filter((item) => item === shellId)).toHaveLength(1)
      const placedIn = shellId === CAPABILITY.settingsLegalDeadlines ? workEntries : settingsEntries
      expect(placedIn.filter((item) => item === shellId)).toHaveLength(1)
      expect([...settingsEntries, ...workEntries].filter((item) => item === shellId)).toHaveLength(1)
    }
    // Units come before rates inside Ana Veriler; the sign-in limit is a Sistem Yönetimi entry; opening stock stays last.
    expect(settingsEntries.indexOf(CAPABILITY.settingsUnitConversionPolicy)).toBeLessThan(
      settingsEntries.indexOf(CAPABILITY.settingsExchangeRates),
    )
    expect(settingsEntries.indexOf(CAPABILITY.settingsUnitProfiles)).toBeGreaterThan(
      settingsEntries.indexOf(CAPABILITY.settingsUnitConversionPolicy),
    )
    expect(settingsEntries.indexOf(CAPABILITY.settingsUnitProfiles)).toBeLessThan(settingsEntries.indexOf(CAPABILITY.settingsExchangeRates))
    expect(settingsEntries.indexOf(CAPABILITY.settingsLoginRateLimit)).toBeGreaterThan(
      settingsEntries.indexOf(CAPABILITY.identityAssignmentsList),
    )
    // Menü dilimi 6b: the opening balances close the "İlk kurulum ve veri aktarımı" section.
    expect(settingsEntries.slice(-6)).toEqual(['inventory.opening-stock.record', 'inventory.opening-stock.approve', 'inventory.opening-cost-files.preview',
      'cari.opening-batches.prepare', 'cari.opening-batches.approve', 'finance.opening-balances.list'])
    expect(SETTINGS_CAPABILITY.loginRateLimit).toBe('settings.login-rate-limit.manage')
    expect(SETTINGS_CAPABILITY.unitConversionPolicy).toBe('settings.unit-conversion-policies.manage')
    expect(SETTINGS_CAPABILITY.unitProfiles).toBe('settings.unit-profiles.manage')
  })

  it('mirrors the URT-D89 work center capacity id, route and label, one Ana Veriler entry after the work centers', () => {
    const shellId = CAPABILITY.settingsWorkCenterCapacity
    const entries = SETTINGS_SCREENS
    expect(shellId).toBe(SETTINGS_CAPABILITY.workCenterCapacity)
    expect(CAPABILITY_ROUTE[shellId]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.workCenterCapacity])
    expect(CAPABILITY_NAV_LABEL[shellId]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.workCenterCapacity])
    expect(NAV_CAPABILITIES.filter((item) => item === shellId)).toHaveLength(1)
    expect(entries.filter((item) => item === shellId)).toHaveLength(1)
    expect(entries.indexOf(shellId)).toBe(entries.indexOf('organization.work-centers.list') + 1)
    expect(entries.indexOf(shellId)).toBeLessThan(entries.indexOf(CAPABILITY.identityAssignmentsList))
    // Menü dilimi 6b: the opening balances close the "İlk kurulum ve veri aktarımı" section.
    expect(entries.slice(-6)).toEqual(['inventory.opening-stock.record', 'inventory.opening-stock.approve', 'inventory.opening-cost-files.preview',
      'cari.opening-batches.prepare', 'cari.opening-batches.approve', 'finance.opening-balances.list'])
    expect(SETTINGS_CAPABILITY.workCenterCapacity).toBe('settings.work-center-capacities.manage')
  })

  it('mirrors the API-98/B-14 reference list ids, routes and labels, one entry each in its Ayarlar category (menü 6d)', () => {
    const entries = SETTINGS_SCREENS
    const pairs = [
      [CAPABILITY.settingsPurchasingReferenceLists, SETTINGS_CAPABILITY.purchasingReferenceLists],
      [CAPABILITY.settingsProductionReferenceLists, SETTINGS_CAPABILITY.productionReferenceLists],
    ] as const
    for (const [shellId, settingsId] of pairs) {
      expect(shellId).toBe(settingsId)
      expect(CAPABILITY_ROUTE[shellId]).toBe(SETTINGS_ROUTE[settingsId])
      expect(CAPABILITY_NAV_LABEL[shellId]).toBe(SETTINGS_NAV_LABEL[settingsId])
      expect(NAV_CAPABILITIES.filter((item) => item === shellId)).toHaveLength(1)
      expect(entries.filter((item) => item === shellId)).toHaveLength(1)
    }
    // Menü dilimi 6d: the expense and service types sit in "Satın alma ve depo", the paint colours and scrap types in
    // "Üretim" (UX report §2.2), each once.
    const categoryOf = (id: string) => SETTINGS_CATEGORIES.filter((category) => category.entries.some((entry) => entry === id))
      .map((category) => category.id)
    expect(categoryOf(CAPABILITY.settingsPurchasingReferenceLists)).toEqual(['purchasing-warehouse'])
    expect(categoryOf(CAPABILITY.settingsProductionReferenceLists)).toEqual(['manufacturing'])
    // Menü dilimi 6b: the opening balances close the "İlk kurulum ve veri aktarımı" section.
    expect(entries.slice(-6)).toEqual(['inventory.opening-stock.record', 'inventory.opening-stock.approve', 'inventory.opening-cost-files.preview',
      'cari.opening-batches.prepare', 'cari.opening-batches.approve', 'finance.opening-balances.list'])
    expect(SETTINGS_CAPABILITY.purchasingReferenceLists).toBe('settings.reference-lists.manage')
    expect(SETTINGS_CAPABILITY.productionReferenceLists).toBe('settings.production-reference-lists.manage')
  })

  it('mirrors the İP-15 cost center id, route and label, one entry in the Ayarlar Finans category', () => {
    expect(CAPABILITY.settingsCostCenters).toBe(SETTINGS_CAPABILITY.costCenters)
    expect(SETTINGS_CAPABILITY.costCenters).toBe('settings.cost-centers.manage')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsCostCenters]).toBe('/ayarlar/masraf-merkezleri')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsCostCenters]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.costCenters])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsCostCenters]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.costCenters])
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsCostCenters)).toHaveLength(1)
    expect(SETTINGS_SCREENS.filter((item) => item === CAPABILITY.settingsCostCenters)).toHaveLength(1)
    const categories = SETTINGS_CATEGORIES.filter((category) =>
      category.entries.some((entry) => entry === CAPABILITY.settingsCostCenters)).map((category) => category.id)
    expect(categories).toEqual(['finance'])
  })

  it('mirrors the İP-15 employee advance policy id, route and label, one entry in the Ayarlar Finans category', () => {
    expect(CAPABILITY.settingsEmployeeAdvancePolicy).toBe(SETTINGS_CAPABILITY.employeeAdvancePolicy)
    expect(SETTINGS_CAPABILITY.employeeAdvancePolicy).toBe('settings.employee-advance-policy.manage')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsEmployeeAdvancePolicy]).toBe('/ayarlar/calisan-avansi')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsEmployeeAdvancePolicy]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.employeeAdvancePolicy])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsEmployeeAdvancePolicy]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.employeeAdvancePolicy])
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsEmployeeAdvancePolicy)).toHaveLength(1)
    const categories = SETTINGS_CATEGORIES.filter((category) =>
      category.entries.some((entry) => entry === CAPABILITY.settingsEmployeeAdvancePolicy)).map((category) => category.id)
    expect(categories).toEqual(['finance'])
  })

  it('mirrors the İP-15 fixed asset class list id, route and label, one entry in the Ayarlar Finans category', () => {
    expect(CAPABILITY.settingsFixedAssetClasses).toBe(SETTINGS_CAPABILITY.fixedAssetClasses)
    expect(SETTINGS_CAPABILITY.fixedAssetClasses).toBe('settings.fixed-asset-classes.manage')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsFixedAssetClasses]).toBe('/ayarlar/demirbas-siniflari')
    expect(CAPABILITY_ROUTE[CAPABILITY.settingsFixedAssetClasses]).toBe(SETTINGS_ROUTE[SETTINGS_CAPABILITY.fixedAssetClasses])
    expect(CAPABILITY_NAV_LABEL[CAPABILITY.settingsFixedAssetClasses]).toBe(SETTINGS_NAV_LABEL[SETTINGS_CAPABILITY.fixedAssetClasses])
    expect(NAV_CAPABILITIES.filter((item) => item === CAPABILITY.settingsFixedAssetClasses)).toHaveLength(1)
    expect(SETTINGS_SCREENS.filter((item) => item === CAPABILITY.settingsFixedAssetClasses)).toHaveLength(1)
    const categories = SETTINGS_CATEGORIES.filter((category) =>
      category.entries.some((entry) => entry === CAPABILITY.settingsFixedAssetClasses)).map((category) => category.id)
    expect(categories).toEqual(['finance'])
  })
})
