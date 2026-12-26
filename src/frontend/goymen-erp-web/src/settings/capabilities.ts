/**
 * SAT-D61…D70 — the Ayarlar screen of the Sales discount limit groups, their limits and the person → group bindings.
 *
 * Mirrors `SettingsShellCapabilityProvider` exactly (provider 1.6: eleven route capabilities, each on its own server permission,
 * and the exchange rate screen's three command controls). The first,
 * `settings.sales-discount-limits.manage`, company-wide, in one company (not Critical; granted to no role — SAT-D65/D69,
 * a human gate). Listing the id here grants nothing: an ungranted capability closes the route onto the neutral
 * not-found block and draws no sidebar entry. Every request is re-authorized server-side regardless.
 */

export const SETTINGS_CAPABILITY = {
  financePolicies: 'settings.finance-policies.prepare',
  cashDifferencePolicies: 'settings.cash-count-difference-policies.prepare',
  bankInstitutions: 'settings.bank-institutions.prepare',
  collateralRatePolicies: 'settings.collateral-rate-policies.prepare',
  salesSubcontractTax: 'settings.sales-subcontract-tax-default.manage',
  purchasingSubcontractTax: 'settings.purchasing-subcontract-tax-default.manage',
  warehouseTransferScale: 'settings.warehouse-transfer-scale.manage',
  purchaseInvoiceVariance: 'settings.purchase-invoice-variance-policies.manage',
  /** AG-177 (ALS-D114, provider 1.23) AY-FTE-01: the overdelivery thresholds of the goods receipt. */
  goodsReceiptOverdelivery: 'settings.goods-receipt-overdelivery-policies.manage',
  /** SAT-D344 (provider 1.24) AY-SKF-01: the sales weighing-difference rate. */
  weighingDifference: 'settings.weighing-difference-policies.manage',
  salesContractDiscountLimit: 'settings.sales-contract-discount-limit.manage',
  collateralTypes: 'settings.collateral-types.manage',
  financeOpeningPeriod: 'settings.finance-opening-period.manage',
  manufacturingScrapCost: 'settings.manufacturing-scrap-cost.manage',
  notificationRetention: 'settings.notification-retention.manage',
  /** W1-A (YOL-D18) AY-OS-01: the two approval duration class lengths. */
  workApprovalDuration: 'settings.work-approval-duration.manage',
  /**
   * WP-A5 (AI-20, provider 1.21) AY-YZG-01: route `/ayarlar/yapay-zeka-ag-gecidi`, the AI management screen on
   * `settings.ai-gateway.manage` (company-wide, not Critical, granted to no role here).
   */
  aiGateway: 'settings.ai-gateway.manage',
  /** WP15 (1.16) AY-YST-01: the versioned legal deadline calendar (values wait for the financial advisor). */
  legalDeadlineCalendar: 'settings.legal-deadline-calendar.manage',
  /** WP15 (1.16) AY-YS-01: the upcoming legal deadline counters (Work deadline view). */
  legalDeadlines: 'settings.legal-deadlines.read',
  documentNumberSeries: 'settings.document-number-series.manage',
  manufacturingParameters: 'settings.manufacturing-parameter-profiles.read',
  manufacturingTolerances: 'settings.manufacturing-tolerance-profiles.read',
  /** Route `/ayarlar/iskonto-limitleri`; it carries its sidebar label. */
  salesDiscountLimits: 'settings.sales-discount-limits.manage',
  /**
   * MOD-03 (SAT-D83, provider 1.1): route `/ayarlar/vergi`, the tax master on its own name `settings.tax-master.manage`
   * (company-wide, not Critical, granted to no role here).
   */
  taxMaster: 'settings.tax-master.manage',
  /**
   * F-025 / B-11 (provider 1.2): route `/ayarlar/kurlar`, the exchange rate days on the read name
   * `settings.exchange-rates.read` (company-wide, not Critical, granted to no role here).
   */
  exchangeRates: 'settings.exchange-rates.read',
  /**
   * F-029 S4b, SAT-D5 (provider 1.3): route `/ayarlar/teslim-toleransi`, the delivery tolerance timeline on its own name
   * `settings.sales-delivery-tolerances.manage` (company-wide, not Critical, granted to no role here).
   */
  salesDeliveryTolerance: 'settings.sales-delivery-tolerances.manage',
  /**
   * F-029 S4b, SAT-D6 (provider 1.3): route `/ayarlar/onay-esikleri`, the approval amount thresholds per currency on its
   * own name `settings.sales-approval-thresholds.manage` (company-wide, not Critical, granted to no role here).
   */
  salesApprovalThresholds: 'settings.sales-approval-thresholds.manage',
  /**
   * KIM-D34 (provider 1.4): route `/ayarlar/giris-deneme-siniri`, the group-wide login attempt limit on its own name
   * `settings.login-rate-limit.manage` (company-wide, not Critical, granted to no role here).
   */
  loginRateLimit: 'settings.login-rate-limit.manage',
  /**
   * F-004, KIM-D37 (provider 1.4): route `/ayarlar/birim-cevrim-politikasi`, the company's unit conversion policy on its
   * own name `settings.unit-conversion-policies.manage` (company-wide, not Critical, granted to no role here).
   */
  unitConversionPolicy: 'settings.unit-conversion-policies.manage',
  /**
   * F-029 S1/S2, URN-D2…D5 (provider 1.5): route `/ayarlar/birim-profilleri`, the company's unit profiles on its own name
   * `settings.unit-profiles.manage` (company-wide, not Critical, granted to no role here).
   */
  unitProfiles: 'settings.unit-profiles.manage',
  moneyProfiles: 'settings.money-profiles.manage',
  /**
   * URT-D89 (provider 1.5): route `/ayarlar/is-merkezi-kapasitesi`, the company's work center capacities (input kg/hour and
   * the optional safety buffer) on its own name `settings.work-center-capacities.manage` (company-wide, not Critical,
   * granted to no role here; the production manager is a persona note only).
   */
  workCenterCapacity: 'settings.work-center-capacities.manage',
  /**
   * API-98, KIM-D49 (provider 1.6): route `/ayarlar/referans-listeleri`, the company's expense type and service type lists on
   * their own name `settings.reference-lists.manage` (company-wide, not Critical, granted to no role here; the purchasing
   * manager and Admin are the decided editors, a note for the human grant only).
   */
  purchasingReferenceLists: 'settings.reference-lists.manage',
  /**
   * B-14, KIM-D51 (provider 1.6): route `/ayarlar/uretim-referans-listeleri`, the company's paint color and scrap kind lists
   * on their own name `settings.production-reference-lists.manage` (company-wide, not Critical, granted to no role here).
   */
  productionReferenceLists: 'settings.production-reference-lists.manage',
  /**
   * İP-15, FNS-D145 (provider 1.23): route `/ayarlar/masraf-merkezleri`, the company's two-level cost centers on their own
   * name `settings.cost-centers.manage` (company-wide, not Critical, granted to no role here; the holder is NEEDS-SINAN).
   */
  costCenters: 'settings.cost-centers.manage',
  /**
   * İP-15 3b-1 (S28.2, provider 1.25): route `/ayarlar/calisan-avansi`, the employee advance policy on its own name
   * `settings.employee-advance-policy.manage` (company-wide, not Critical, granted to no role here).
   */
  employeeAdvancePolicy: 'settings.employee-advance-policy.manage',
  /**
   * İP-15, FNS-D152 (provider 1.24): route `/ayarlar/demirbas-siniflari`, the company's fixed asset class list on its own
   * name `settings.fixed-asset-classes.manage` (company-wide, not Critical, granted to no role here).
   */
  fixedAssetClasses: 'settings.fixed-asset-classes.manage',
} as const

/**
 * The exchange rate screen's command controls (provider 1.2 control capabilities under `exchangeRates`, each on the read
 * name plus its own command name). They gate buttons only, never a route; the server re-authorizes every command.
 * Reverification runs on the import name (the server's `SettingsExchangeRateEndpoints`).
 */
export const SETTINGS_EXCHANGE_RATE_CONTROL = {
  correct: 'settings.exchange-rates.correct',
  markHalfDay: 'settings.exchange-rates.half-day.mark',
  import: 'settings.exchange-rates.import',
  /** The independent second approval; the server also checks that the caller is the person the duties name. */
  approve: 'settings.exchange-rates.approve',
  approvalDuties: 'settings.exchange-rates.approval-duties.manage',
  /** FNS-D298 (provider 1.26): the first setup of the duties and their recovery, started by one person and approved by another. */
  dutiesSetupStart: 'settings.exchange-rates.approval-duties.setup-start',
  dutiesSetupApprove: 'settings.exchange-rates.approval-duties.setup-approve',
} as const

/**
 * WP-A5 (provider 1.21): the AI management screen's read-only event list control — the screen's name plus
 * `platform.security-events.read`. It gates the event section only; the server re-authorizes the read.
 */
export const SETTINGS_AI_GATEWAY_CONTROL = {
  events: 'settings.ai-gateway.events.read',
} as const

export type SettingsCapabilityId = (typeof SETTINGS_CAPABILITY)[keyof typeof SETTINGS_CAPABILITY]

export const SETTINGS_FINANCE_POLICY_CONTROL = {
  publish: 'settings.finance-policies.publish',
  publishCritical: 'settings.finance-policies.publish-critical',
} as const

export const SETTINGS_MANUFACTURING_PROFILE_CONTROL = {
  parameters: { prepare: 'settings.manufacturing-parameter-profiles.prepare', publish: 'settings.manufacturing-parameter-profiles.publish' },
  tolerances: { prepare: 'settings.manufacturing-tolerance-profiles.prepare', publish: 'settings.manufacturing-tolerance-profiles.publish' },
} as const

export const SETTINGS_ROUTE: Record<SettingsCapabilityId, string> = {
  [SETTINGS_CAPABILITY.financePolicies]: '/ayarlar/finans-onay-politikalari',
  [SETTINGS_CAPABILITY.cashDifferencePolicies]: '/ayarlar/kasa-sayim-fark-politikalari',
  [SETTINGS_CAPABILITY.bankInstitutions]: '/ayarlar/banka-kurumlari',
  [SETTINGS_CAPABILITY.collateralRatePolicies]: '/ayarlar/teminat-oran-politikalari',
  [SETTINGS_CAPABILITY.salesSubcontractTax]: '/ayarlar/satis-fason-vergi-varsayilani',
  [SETTINGS_CAPABILITY.purchasingSubcontractTax]: '/ayarlar/alis-fason-vergi-varsayilani',
  [SETTINGS_CAPABILITY.warehouseTransferScale]: '/ayarlar/depo-transfer-tartisi',
  [SETTINGS_CAPABILITY.purchaseInvoiceVariance]: '/ayarlar/alis-fatura-fark-toleransi',
  [SETTINGS_CAPABILITY.goodsReceiptOverdelivery]: '/ayarlar/fazla-teslim-esikleri',
  [SETTINGS_CAPABILITY.weighingDifference]: '/ayarlar/satis-kantar-farki-orani',
  [SETTINGS_CAPABILITY.salesContractDiscountLimit]: '/ayarlar/sozlesme-iskonto-siniri',
  [SETTINGS_CAPABILITY.collateralTypes]: '/ayarlar/teminat-turleri',
  [SETTINGS_CAPABILITY.financeOpeningPeriod]: '/ayarlar/finans-acilis-donemi',
  [SETTINGS_CAPABILITY.manufacturingScrapCost]: '/ayarlar/fire-maliyet-katilimi',
  [SETTINGS_CAPABILITY.notificationRetention]: '/ayarlar/bildirim-etkinlik-suresi',
  [SETTINGS_CAPABILITY.workApprovalDuration]: '/ayarlar/onay-sureleri',
  [SETTINGS_CAPABILITY.aiGateway]: '/ayarlar/yapay-zeka-ag-gecidi',
  [SETTINGS_CAPABILITY.legalDeadlineCalendar]: '/ayarlar/yasal-sure-takvimi',
  [SETTINGS_CAPABILITY.legalDeadlines]: '/ayarlar/yasal-sureler',
  [SETTINGS_CAPABILITY.documentNumberSeries]: '/ayarlar/belge-numara-serileri',
  [SETTINGS_CAPABILITY.manufacturingParameters]: '/ayarlar/uretim-parametre-profilleri',
  [SETTINGS_CAPABILITY.manufacturingTolerances]: '/ayarlar/uretim-tolerans-profilleri',
  [SETTINGS_CAPABILITY.salesDiscountLimits]: '/ayarlar/iskonto-limitleri',
  [SETTINGS_CAPABILITY.taxMaster]: '/ayarlar/vergi',
  [SETTINGS_CAPABILITY.exchangeRates]: '/ayarlar/kurlar',
  [SETTINGS_CAPABILITY.salesDeliveryTolerance]: '/ayarlar/teslim-toleransi',
  [SETTINGS_CAPABILITY.salesApprovalThresholds]: '/ayarlar/onay-esikleri',
  [SETTINGS_CAPABILITY.loginRateLimit]: '/ayarlar/giris-deneme-siniri',
  [SETTINGS_CAPABILITY.unitConversionPolicy]: '/ayarlar/birim-cevrim-politikasi',
  [SETTINGS_CAPABILITY.unitProfiles]: '/ayarlar/birim-profilleri',
  [SETTINGS_CAPABILITY.moneyProfiles]: '/ayarlar/para-profilleri',
  [SETTINGS_CAPABILITY.workCenterCapacity]: '/ayarlar/is-merkezi-kapasitesi',
  [SETTINGS_CAPABILITY.purchasingReferenceLists]: '/ayarlar/referans-listeleri',
  [SETTINGS_CAPABILITY.productionReferenceLists]: '/ayarlar/uretim-referans-listeleri',
  [SETTINGS_CAPABILITY.costCenters]: '/ayarlar/masraf-merkezleri',
  [SETTINGS_CAPABILITY.employeeAdvancePolicy]: '/ayarlar/calisan-avansi',
  [SETTINGS_CAPABILITY.fixedAssetClasses]: '/ayarlar/demirbas-siniflari',
}

export const SETTINGS_NAV_LABEL: Record<SettingsCapabilityId, string> = {
  [SETTINGS_CAPABILITY.financePolicies]: 'Finans onay politikaları',
  [SETTINGS_CAPABILITY.cashDifferencePolicies]: 'Kasa sayım fark politikaları',
  [SETTINGS_CAPABILITY.bankInstitutions]: 'Banka kurumları',
  [SETTINGS_CAPABILITY.collateralRatePolicies]: 'Teminat oran politikaları',
  [SETTINGS_CAPABILITY.salesSubcontractTax]: 'Satış fason vergi varsayılanı',
  [SETTINGS_CAPABILITY.purchasingSubcontractTax]: 'Alış fason vergi varsayılanı',
  [SETTINGS_CAPABILITY.warehouseTransferScale]: 'Depo transfer tartısı',
  [SETTINGS_CAPABILITY.purchaseInvoiceVariance]: 'Alış faturası fark toleransı',
  [SETTINGS_CAPABILITY.goodsReceiptOverdelivery]: 'Fazla teslim eşikleri',
  [SETTINGS_CAPABILITY.weighingDifference]: 'Satış kantar farkı oranı',
  [SETTINGS_CAPABILITY.salesContractDiscountLimit]: 'Sözleşme iskonto sınırı',
  [SETTINGS_CAPABILITY.collateralTypes]: 'Teminat türleri ve oranları',
  [SETTINGS_CAPABILITY.financeOpeningPeriod]: 'Finans açılış dönemi',
  [SETTINGS_CAPABILITY.manufacturingScrapCost]: 'Fire maliyete katılımı',
  [SETTINGS_CAPABILITY.notificationRetention]: 'Bildirim etkinlik süresi',
  [SETTINGS_CAPABILITY.workApprovalDuration]: 'Onay süreleri',
  [SETTINGS_CAPABILITY.aiGateway]: 'Yapay zekâ yönetimi',
  [SETTINGS_CAPABILITY.legalDeadlineCalendar]: 'Yasal süre takvimi',
  [SETTINGS_CAPABILITY.legalDeadlines]: 'Yaklaşan yasal süreler',
  [SETTINGS_CAPABILITY.documentNumberSeries]: 'Belge numara serileri',
  [SETTINGS_CAPABILITY.manufacturingParameters]: 'Üretim parametre profilleri',
  [SETTINGS_CAPABILITY.manufacturingTolerances]: 'Üretim tolerans profilleri',
  [SETTINGS_CAPABILITY.salesDiscountLimits]: 'İskonto limitleri',
  [SETTINGS_CAPABILITY.taxMaster]: 'Vergi (KDV / tevkifat)',
  [SETTINGS_CAPABILITY.exchangeRates]: 'Kurlar',
  [SETTINGS_CAPABILITY.salesDeliveryTolerance]: 'Teslim toleransı',
  [SETTINGS_CAPABILITY.salesApprovalThresholds]: 'Onay tutar eşikleri',
  [SETTINGS_CAPABILITY.loginRateLimit]: 'Giriş deneme sınırı',
  [SETTINGS_CAPABILITY.unitConversionPolicy]: 'Birim çevrim politikası',
  [SETTINGS_CAPABILITY.unitProfiles]: 'Birim profilleri',
  [SETTINGS_CAPABILITY.moneyProfiles]: 'Para profilleri',
  [SETTINGS_CAPABILITY.workCenterCapacity]: 'İş merkezi kapasitesi',
  [SETTINGS_CAPABILITY.purchasingReferenceLists]: 'Masraf ve hizmet tipleri',
  [SETTINGS_CAPABILITY.productionReferenceLists]: 'Boya rengi ve hurda türü',
  [SETTINGS_CAPABILITY.costCenters]: 'Masraf merkezleri',
  [SETTINGS_CAPABILITY.employeeAdvancePolicy]: 'Çalışan avansı',
  [SETTINGS_CAPABILITY.fixedAssetClasses]: 'Demirbaş sınıfları',
}
