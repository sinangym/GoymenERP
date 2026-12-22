# AG-006 — Kayıt kapsamı ve fiyat görme: uç tablosu ve tasarım önerisi (22 Aralık 2026)

Durum: **çekirdek ve satış teklifi yazıldı; öbür modüller bağlanmadı.** Taban `7040b66cf6d22e2faa124efeea4e60d0d8696d9d`. Dayanak: ROL-D60, T6, T7, KLN-D150.

## Tablo nasıl çıkarıldı

- Uçlar ve fiyat alanları `contracts/openapi/goymen-erp-v1.json` içindeki 200 yanıtlarından betikle; uç dosyası `WithName` eşlemesiyle;
  kayıt sahibi alanı ve izin, modül kodundan servis düzeyinde okunarak yazıldı. Hiçbir uç çalıştırılmadı.
- "doğrulanmadı": uç başına kod okuması yapılmadı. "eşlenmedi": uç adı kaynakta sabitle verildiği için dosya otomatik bulunmadı.
- `x + y` okuma izninde ikinci izin yalnız tutarın açılması için gerekli olabilir.
- Ayarlar, kimlik, şirket kurulumu, yapay zekâ, denetim ve ürün tanım uçları (104 GET) ticari kayıt taşımadığı için tabloya alınmadı.

## Bulgular

1. "Kendi / tümü" kapsamı hiçbir listede yok: bugün okuma izni olan herkes şirketin bütün kayıtlarını görür.
2. Satış ve satın almada fiyat gizleme büyük ölçüde sunucuda **var** (`sales.orders.price.read`, `purchasing.orders.price.read`).
   Eksik olan, KLN-D150 sipariş listesi tutar sütunu ve alt toplamıdır. Yeni fiyat izni gerekmez.
3. Finansın bir bölümünde ayrı tutar izni var; banka/masraf ödemesi, virman, kredi, limit ve teminatta tutar okuma izniyle birlikte gelir.
4. Sorumlu temsilci alanı yalnız satış siparişinde var (`SalesOwnerUserId`). Satın alma siparişinde hazırlayan var, sorumlu yok. Caride ikisi de yok.
5. Liste dışı sızma yolları da aynı süzgeci ister: PDF, Excel, raporlar, kontrol merkezi, onay kutusu, kayıt yorumları (`WorkCollaborationHostV1`),
   lojistik iş listeleri, stok tahsisinde sipariş bağlantısı, yapay zekâ okuma araçları (kapalı) ve kayıt kimliğiyle çalışan komutlar.

## Uç tablosu

### Satış (69 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/sales/dispatches` | Liste | SalesEndpoints.Dispatches | üst sipariş (irsaliye Lojistik) | — | — | sales.drafts.read |
| `/sales/invoice-candidates` | Detay | SalesEndpoints.Dispatches | üst sipariş | exchangeRate, rate | doğrulanmadı | sales.invoices.read |
| `/sales/dispatches/{dispatchNoteId}/weighing-difference` | Detay | SalesEndpoints.Dispatches | üst sipariş (irsaliye Lojistik) | — | — | sales.drafts.read |
| `/sales/control-center` | Liste | SalesEndpoints.ControlCenter | satırın siparişi/faturası | — | — | sales.invoices.read |
| `/sales/reports/open-orders` | Liste | SalesEndpoints.Reports | satırın siparişi/teklifi | — | — | sales.reports.read |
| `/sales/reports/lost-opportunities` | Liste | SalesEndpoints.Reports | satırın siparişi/teklifi | amount, amountScale, netAmount, priceUnitNotOrderUnitLineCount … | sunucuda gizleniyor | sales.reports.read |
| `/sales/reports/price-variance` | Liste | SalesEndpoints.Reports | satırın siparişi/teklifi | differenceAmount, invoiceNetUnitPrice, orderNetUnitPrice, unitPriceDifference | izin yoksa değer/yanıt verilmiyor | sales.reports.read |
| `/sales/tax-options` | Detay | SalesEndpoints.Tax | — | vatRates, vatRatesReason, vatRatesState | doğrulanmadı | doğrulanmadı |
| `/sales/references/products` | Liste | SalesProductCandidateEndpoints | — | — | — | doğrulanmadı |
| `/sales/quotes/{id}/pdf` | PDF | SalesQuotePdfEndpoints | Quotes.CreatedBy | — | dosyada fiyat izne bağlı | sales.quotes.read |
| `/sales/references/accounts` | Liste | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/currency` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/product` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/contact-information` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/account-default-currency` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/currencies` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/references/sales-owners` | Detay | SalesEndpoints | — | — | — | doğrulanmadı |
| `/sales/drafts` | Liste | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | discountPercent, unitPrice | sunucuda gizleniyor | sales.drafts.read |
| `/sales/drafts/{id}/revisions` | Liste | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | discountPercent, unitPrice | sunucuda gizleniyor | sales.drafts.read |
| `/sales/drafts/{id}/line-pricing` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | amount, costBasis, discountAmount, discountCheck … | sunucuda gizleniyor | sales.drafts.read |
| `/sales/drafts/{id}/kilogram-prices` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | actualPrice, documentActualPrice, documentTheoreticalPrice, invoicedAmount … | izin yoksa değer/yanıt verilmiyor | sales.drafts.read |
| `/sales/drafts/{id}/lines/{lineId}/margin-explanation` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | amount, margin | izin yoksa değer/yanıt verilmiyor | sales.drafts.read |
| `/sales/drafts/{id}/lines/{lineId}/price-references` | Liste | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | floorUnitPrice, unitPrice | fiyat yazma izni şart | sales.orders.price.write |
| `/sales/drafts/{id}/totals` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | amountOutOfRangeLineCount, amountScale, grossAmount, netAmount … | sunucuda gizleniyor | sales.drafts.read |
| `/sales/drafts/{id}/subcontract-tax-options` | Detay | SalesEndpoints.SubcontractTax | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | vatRates, vatRatesReason, vatRatesState | doğrulanmadı | sales.drafts.read |
| `/sales/drafts/{id}/tax` | Detay | SalesEndpoints.Tax | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | rateState | doğrulanmadı | sales.drafts.read |
| `/sales/drafts/{id}/pdf` | PDF | eşlenmedi | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | dosyada fiyat izne bağlı | sales.drafts.read |
| `/sales/drafts/{id}/contract-pdf` | PDF | eşlenmedi | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | dosyada fiyat izne bağlı | sales.drafts.read |
| `/sales/drafts/{id}/signed-approvals` | Liste | SalesEndpoints.SignedApprovals | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/header` | Detay | SalesEndpoints.HeaderRevision | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/delivery-schedules` | Liste | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/delivery-progress` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/loading-progress` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/customer-returns` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/status` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | priceBasisRevision | doğrulanmadı | sales.drafts.read |
| `/sales/drafts/{id}/invoices` | Liste | SalesEndpoints.Invoices | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.invoices.read + sales.drafts.read |
| `/sales/drafts/{id}/risk-exceptions` | Liste | SalesEndpoints.RiskExceptions | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/over-delivery-requests` | Liste | SalesEndpoints.ApprovalRequests | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | requestedTotal | doğrulanmadı | sales.drafts.read |
| `/sales/drafts/{id}/risk-check` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | amount, amounts, creditLimit, inLimitCurrency … | sunucuda gizleniyor | sales.drafts.read |
| `/sales/drafts/{id}/risk-warnings` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/cancellation-impact` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/cancellation` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/force-close-impact` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/force-close` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/source-plan` | Detay | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/close` | Detay | SalesEndpoints.UserClosure | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/drafts/{id}/remainder-changes` | Liste | SalesEndpoints | Drafts.CreatedBy + SalesOwnerUserId (sorumlu) | — | — | sales.drafts.read |
| `/sales/requests` | Liste | SalesEndpoints.Requests | Requests.CreatedBy | — | — | sales.requests.read |
| `/sales/requests/{id}` | Detay | SalesEndpoints.Requests | Requests.CreatedBy | — | — | sales.requests.read |
| `/sales/quotes/{id}/expired-conversion-requests` | Liste | SalesEndpoints.ApprovalRequests | Quotes.CreatedBy | requestedTotal | doğrulanmadı | sales.quotes.read |
| `/sales/quotes` | Liste | SalesEndpoints.Quotes | Quotes.CreatedBy | — | — | sales.quotes.read |
| `/sales/quotes/loss-reasons` | Detay | SalesEndpoints.Quotes | Quotes.CreatedBy | — | — | sales.quotes.read |
| `/sales/quotes/validity-suggestion` | Detay | SalesEndpoints.Quotes | Quotes.CreatedBy | — | — | sales.quotes.read |
| `/sales/quotes/{id}` | Detay | SalesEndpoints.Quotes | Quotes.CreatedBy | discountPercent, unitPrice | sunucuda gizleniyor | sales.quotes.read |
| `/sales/invoices` | Liste | SalesEndpoints.Invoices | Invoices.CreatedBy | functionalPayableAmount, payableAmount | sunucuda gizleniyor | sales.invoices.read |
| `/sales/invoices/service-line-candidates` | Liste | SalesEndpoints.Invoices | üst sipariş | — | — | sales.invoices.read |
| `/sales/invoices/export` | Excel | SalesEndpoints.Invoices | Invoices.CreatedBy | — | 403 (fiyat izni şart) | sales.invoices.export + sales.orders.price.read |
| `/sales/invoices/{id}` | Detay | SalesEndpoints.Invoices | Invoices.CreatedBy | actualPrice, amount, amountScale, amounts … | sunucuda gizleniyor | sales.invoices.read |
| `/sales/official-cancellations/candidates` | Liste | SalesEndpoints.OfficialCancellation | üst fatura | — | — | doğrulanmadı |
| `/sales/invoices/{id}/official-cancellation` | Detay | eşlenmedi | Invoices.CreatedBy | — | — | sales.invoices.read |
| `/sales/subcontract-service-invoices/{id}/official-cancellation` | Detay | eşlenmedi | CreatedBy | — | — | doğrulanmadı |
| `/sales/subcontract-service-invoices/by-order/{salesOrderId}` | Liste | SalesEndpoints.SubcontractLifecycle | CreatedBy | — | — | doğrulanmadı |
| `/sales/subcontract-service-invoices/{id}` | Detay | SalesEndpoints.SubcontractServiceInvoices | CreatedBy | amount, amountScale, amounts, exchangeRate … | sunucuda gizleniyor | doğrulanmadı |
| `/sales/customer-returns` | Liste | SalesEndpoints.CustomerReturns | CreatedBy | lineTotalAmount | izin yoksa değer/yanıt verilmiyor | sales.returns.read + price.read |
| `/sales/customer-returns/{id}` | Detay | SalesEndpoints.CustomerReturns | CreatedBy | amountScale, amounts, derivedPayableAmount, driftAmount … | sunucuda gizleniyor | sales.returns.read + price.read |
| `/sales/customer-returns/{id}/installments` | Detay | SalesEndpoints.CustomerReturns | CreatedBy | advanceAmount, amount, appliedAmount, originalAmount … | izin yoksa değer/yanıt verilmiyor | sales.returns.read + price.read |
| `/sales/contracts` | Liste | SalesEndpoints.Contracts | Contracts.CreatedBy | amount, discountApprovalRequired, discountLimitDefined, discountLimitPercent … | sunucuda gizleniyor | sales.contracts.read |
| `/sales/contracts/{id}` | Detay | SalesEndpoints.Contracts | Contracts.CreatedBy | amount, discountApprovalRequired, discountLimitDefined, discountLimitPercent … | sunucuda gizleniyor | sales.contracts.read |

### Satın alma (52 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/purchasing/orders/{id}/pdf` | PDF | PurchaseOrderPdfEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | dosyada fiyat izne bağlı | purchasing.orders.read |
| `/purchasing/references/currencies` | Liste | PurchasingEndpoints | — | — | — | doğrulanmadı |
| `/purchasing/goods-receipt-label-codes/availability` | Liste | PurchasingEndpoints.GoodsReceiptBatches | — | — | — | doğrulanmadı |
| `/purchasing/goods-receipt-labels` | Liste | PurchasingEndpoints.GoodsReceiptBatches | — | — | — | doğrulanmadı |
| `/purchasing/references/products` | Liste | eşlenmedi | — | — | — | doğrulanmadı |
| `/purchasing/unordered-acceptances/product-candidates` | Liste | eşlenmedi | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/requests` | Liste | PurchasingEndpoints | CreatedBy + SubmittedBy | — | — | doğrulanmadı |
| `/purchasing/requests/{id}` | Detay | PurchasingEndpoints | CreatedBy + SubmittedBy | — | — | doğrulanmadı |
| `/purchasing/orders` | Liste | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | pricePending | doğrulanmadı | purchasing.orders.read |
| `/purchasing/orders/{id}` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | deferralAmount, discountAmount, discountPercent, invoicedAmount … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/orders/{id}/totals` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | grossAmount, netAmount, netUnitPrice, payableAmount … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/orders/{id}/exchange-rate` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | rate | doğrulanmadı | purchasing.orders.read |
| `/purchasing/orders/{id}/cancel-impact` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/future-allocations` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/lines/{lineId}/schedule-history` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/lines/{lineId}/goods-receipt-options` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipts/{acceptanceId}/quantity-comparison` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipts/{acceptanceId}` | Detay | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipts` | Liste | PurchasingEndpoints | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipt-batches/{batchId}` | Detay | PurchasingEndpoints.GoodsReceiptBatches | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipt-batches` | Liste | PurchasingEndpoints.GoodsReceiptBatches | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipts/{acceptanceId}/supplier-return-cost-sources` | Detay | PurchasingEndpoints.SupplierReturns | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/goods-receipts/{acceptanceId}/supplier-return-lineage-preview` | Detay | PurchasingEndpoints.SupplierReturns | PurchaseOrders.CreatedBy + CurrentPreparedBy | costSource | doğrulanmadı | purchasing.orders.read |
| `/purchasing/orders/{id}/supplier-returns` | Liste | PurchasingEndpoints.SupplierReturns | RequestedBy; üst sipariş | costAllocation, costAllocationSources, costBasis, supplierAmountTry … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/orders/{id}/supplier-returns/{returnId}` | Detay | PurchasingEndpoints.SupplierReturns | RequestedBy; üst sipariş | costAllocation, costAllocationSources, costBasis, supplierAmountTry … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/orders/{id}/supplier-confirmations` | Liste | PurchasingEndpoints.SupplierConfirmations | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/supplier-revisions` | Detay | PurchasingEndpoints.SupplierRevisions | PurchaseOrders.CreatedBy + CurrentPreparedBy | — | — | purchasing.orders.read |
| `/purchasing/orders/{id}/mixed-approval-preview` | Detay | PurchasingEndpoints.MixedOrders | PurchaseOrders.CreatedBy + CurrentPreparedBy | amount, deferralAmount, discountAmount, discountPercent … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/orders/{id}/service-price-revision-preview` | Detay | PurchasingEndpoints.MixedOrders | PurchaseOrders.CreatedBy + CurrentPreparedBy | amount, deferralAmount, discountAmount, discountPercent … | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/invoices` | Liste | PurchasingEndpoints.Invoices | ayrı alan bulunmadı (ActorId işlem satırında) | amounts, functionalAmounts, kgPrice, officialRate … | izin yoksa değer/yanıt verilmiyor | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}/lines/{lineId}/receipt-candidates` | Liste | PurchasingEndpoints.Invoices | ayrı alan bulunmadı (ActorId işlem satırında) | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}/lines/{lineId}/additional-cost-candidates` | Liste | PurchasingEndpoints.Invoices | ayrı alan bulunmadı (ActorId işlem satırında) | availableNetAmount, netAmount | izin yoksa değer/yanıt verilmiyor | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}` | Detay | PurchasingEndpoints.Invoices | ayrı alan bulunmadı (ActorId işlem satırında) | amounts, functionalAmounts, kgPrice, officialRate … | izin yoksa değer/yanıt verilmiyor | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}/unordered-match-options` | Liste | PurchasingEndpoints.Invoices.UnorderedMatching | ayrı alan bulunmadı (ActorId işlem satırında) | amounts, functionalAmounts | izin yoksa değer/yanıt verilmiyor | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}/unordered-service-match-options` | Liste | PurchasingEndpoints.Invoices.UnorderedMatching | ayrı alan bulunmadı (ActorId işlem satırında) | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/duplicate-check` | Detay | PurchasingEndpoints.InvoiceDuplicates | ayrı alan bulunmadı (ActorId işlem satırında) | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoices/{id}/duplicates` | Detay | PurchasingEndpoints.InvoiceDuplicates | ayrı alan bulunmadı (ActorId işlem satırında) | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoice-imports` | Liste | PurchasingEndpoints.InvoiceImports | ActorId | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/invoice-imports/{id}` | Detay | PurchasingEndpoints.InvoiceImports | ActorId | — | — | purchasing.invoices.read + orders.price.read |
| `/purchasing/unordered-acceptances/{acceptanceId}/lines/{acceptanceLineId}/physical-options` | Detay | PurchasingEndpoints.UnorderedAcceptances.Physical | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/unordered-acceptances/form-suppliers` | Liste | eşlenmedi | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/unordered-acceptances/form-services` | Liste | eşlenmedi | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/unordered-acceptances/form-units` | Liste | eşlenmedi | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/unordered-acceptances/{acceptanceId}/lines/{acceptanceLineId}` | Detay | PurchasingEndpoints.UnorderedAcceptances | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/unordered-service-controls/{acceptanceId}/{lineId}` | Detay | PurchasingEndpoints.UnorderedServiceControls | ActorId işlem satırında | — | — | doğrulanmadı |
| `/purchasing/service-orders/references` | Detay | PurchasingEndpoints.ServiceOrders | ayrı alan bulunmadı (ActorId işlem satırında) | — | — | purchasing.orders.read |
| `/purchasing/service-orders` | Detay | PurchasingEndpoints.ServiceOrders | ayrı alan bulunmadı (ActorId işlem satırında) | amount, unitPrice | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/service-orders/{id}` | Detay | PurchasingEndpoints.ServiceOrders | ayrı alan bulunmadı (ActorId işlem satırında) | amount, unitPrice | sunucuda gizleniyor | purchasing.orders.read |
| `/purchasing/service-orders/{id}/tax-options` | Detay | PurchasingEndpoints.ServiceOrders | ayrı alan bulunmadı (ActorId işlem satırında) | vatRates | doğrulanmadı | purchasing.orders.read |
| `/purchasing/additional-costs/sources/{kind}/{orderId}` | Detay | PurchasingEndpoints.AdditionalCosts | üst sipariş | — | — | purchasing.orders.read + orders.price.read |
| `/purchasing/additional-costs/sources/{kind}/{orderId}/costs` | Detay | PurchasingEndpoints.AdditionalCosts | üst sipariş | grossAmount, netAmount, vatAmount | izin yoksa değer/yanıt verilmiyor | purchasing.orders.read + orders.price.read |
| `/purchasing/additional-costs/references` | Detay | PurchasingEndpoints.AdditionalCosts | — | vatRates | izin yoksa değer/yanıt verilmiyor | purchasing.orders.read + orders.price.read |

### Finans (96 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/finance/collaterals/bank-candidates` | Liste | FinanceEndpoints.CollateralPolicies | — | — | — | finance.collaterals.read |
| `/finance/manual-receipts/draft-context` | Detay | FinanceEndpoints | CreatedBy | — | — | finance.manual-receipt.draft.read + amount.read |
| `/finance/manual-receipts/reversal-proposals/pending` | Liste | FinanceEndpoints | CreatedBy | — | — | finance.manual-receipt.draft.read + amount.read |
| `/finance/manual-receipts/reversal-proposals/{proposalId}` | Detay | FinanceEndpoints | CreatedBy | — | — | finance.manual-receipt.draft.read + amount.read |
| `/finance/manual-bank-payments/reversal-proposals/pending` | Liste | FinanceEndpoints | PreparedBy | — | — | finance.manual-bank-payment.draft.read |
| `/finance/manual-bank-payments/reversal-proposals/{proposalId}` | Detay | FinanceEndpoints | PreparedBy | — | — | finance.manual-bank-payment.draft.read |
| `/finance/manual-receipts` | Liste | FinanceEndpoints | CreatedBy | amount | sunucuda gizleniyor | finance.manual-receipt.draft.read + amount.read |
| `/finance/manual-receipts/{sourceId}` | Detay | FinanceEndpoints | CreatedBy | amount, availableAmount | sunucuda gizleniyor | finance.manual-receipt.draft.read + amount.read |
| `/finance/bank-accounts` | Liste | FinanceEndpoints | — | — | — | finance.bank-account.read |
| `/finance/manual-bank-payments` | Liste | FinanceEndpoints | PreparedBy | amount | okuma izniyle birlikte gelir | finance.manual-bank-payment.draft.read |
| `/finance/manual-bank-payments/{paymentId}` | Detay | FinanceEndpoints | PreparedBy | amount | okuma izniyle birlikte gelir | finance.manual-bank-payment.draft.read |
| `/finance/expense-payments` | Liste | FinanceEndpoints | PreparedBy | amount | okuma izniyle birlikte gelir | finance.expense-payment.draft.read |
| `/finance/expense-payments/expense-items` | Liste | FinanceEndpoints | PreparedBy | — | — | finance.expense-payment.draft.read |
| `/finance/expense-payments/draft-context` | Detay | FinanceEndpoints | PreparedBy | — | — | finance.expense-payment.draft.read |
| `/finance/expense-payments/{paymentId}` | Detay | FinanceEndpoints | PreparedBy | amount | okuma izniyle birlikte gelir | finance.expense-payment.draft.read |
| `/finance/cash-transfers` | Liste | FinanceEndpoints | — | amount, comparisonRate, exactComparisonRate, exactTransactionRate … | okuma izniyle birlikte gelir | finance.cash-transfers.read |
| `/finance/cash-transfers/account-context` | Detay | FinanceEndpoints | — | — | — | finance.cash-transfers.read |
| `/finance/cash-transfers/{transferId}` | Detay | FinanceEndpoints | — | amount, comparisonRate, exactComparisonRate, exactTransactionRate … | okuma izniyle birlikte gelir | finance.cash-transfers.read |
| `/finance/allocations` | Liste | FinanceEndpoints | CreatedBy | amount, exchangeRate, itemAmount | okuma izniyle birlikte gelir | finance.allocation.read |
| `/finance/allocations/{allocationId}` | Detay | FinanceEndpoints | CreatedBy | amount, exchangeRate, itemAmount | okuma izniyle birlikte gelir | finance.allocation.read |
| `/finance/payment-allocations` | Liste | FinanceEndpoints | CreatedBy | amount, exchangeRate, itemAmount | okuma izniyle birlikte gelir | finance.allocation.read |
| `/finance/payment-allocations/{allocationId}` | Detay | FinanceEndpoints | CreatedBy | amount, exchangeRate, itemAmount | okuma izniyle birlikte gelir | finance.allocation.read |
| `/finance/customer-instruments` | Liste | FinanceEndpoints | — | amount | sunucuda gizleniyor | finance.customer-instrument.read + amount.read |
| `/finance/customer-instruments/overdue-endorsements` | Liste | FinanceEndpoints | — | amount | sunucuda gizleniyor | finance.customer-instrument.read + amount.read |
| `/finance/customer-instruments/{instrumentId}/allocations` | Liste | FinanceEndpoints | — | amount, exchangeRate, itemAmount, originalAmount … | sunucuda gizleniyor | finance.customer-instrument.read + amount.read |
| `/finance/customer-instruments/risk` | Detay | FinanceEndpoints | — | amount | sunucuda gizleniyor | finance.customer-instrument.read + amount.read |
| `/finance/party-ledger` | Detay | FinanceEndpoints | cari bazlı; sahip yok | amount, closingBalance, creditTotal, debitTotal … | sunucuda gizleniyor | finance.party-ledger.read + amount.read |
| `/finance/party-balance` | Detay | FinanceEndpoints | cari bazlı; sahip yok | amount, balance, creditTotal, debitTotal | sunucuda gizleniyor | finance.party-ledger.read + amount.read |
| `/finance/customer-instruments/{instrumentId}` | Detay | FinanceEndpoints | — | amount | sunucuda gizleniyor | finance.customer-instrument.read + amount.read |
| `/finance/given-instruments` | Liste | FinanceEndpoints.GivenInstruments | — | amount | sunucuda gizleniyor | finance.given-instrument.read + amount.read |
| `/finance/given-instruments/{instrumentId}` | Detay | FinanceEndpoints.GivenInstruments | — | amount | sunucuda gizleniyor | finance.given-instrument.read + amount.read |
| `/finance/bank-accounts/master` | Liste | FinanceEndpoints | — | — | — | finance.bank-account.read |
| `/finance/bank-accounts/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.bank-account.read |
| `/finance/cash-accounts` | Liste | FinanceEndpoints | — | — | — | finance.cash-account.read |
| `/finance/cash-accounts/{accountId}` | Detay | FinanceEndpoints | — | — | — | finance.cash-account.read |
| `/finance/cash-accounts/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.cash-account.read |
| `/finance/treasury-balances/{kind}/{accountId}` | Detay | FinanceEndpoints.TreasuryBalances | — | balance | okuma izniyle birlikte gelir | finance.treasury-balance.read |
| `/finance/credit-limits` | Liste | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | finance.credit-limits.read |
| `/finance/credit-limits/accounts/{companyAccountId}` | Detay | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | finance.credit-limits.read |
| `/finance/credit-limits/accounts/{companyAccountId}/history` | Liste | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | finance.credit-limits.read |
| `/finance/credit-limits/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.credit-limits.read |
| `/finance/collaterals/accounts/{companyAccountId}` | Detay | FinanceEndpoints | — | amount, amounts | okuma izniyle birlikte gelir | finance.collaterals.read |
| `/finance/collaterals/accounts/{companyAccountId}/history` | Liste | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | finance.collaterals.read |
| `/finance/collaterals/type-candidates` | Liste | FinanceEndpoints | — | ratePercent | okuma izniyle birlikte gelir | finance.collaterals.read |
| `/finance/collaterals/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.collaterals.read |
| `/finance/opening-balances/period` | Detay | FinanceEndpoints | — | — | — | finance.opening-balances.read |
| `/finance/opening-balances` | Liste | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | finance.opening-balances.read |
| `/finance/opening-balances/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.opening-balances.read |
| `/finance/credit-accounts` | Liste | FinanceEndpoints | — | amount, planTotals, principalAmount, purchaseOptionAmount … | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-accounts/currency-candidates` | Liste | FinanceEndpoints | — | — | — | finance.credits.read |
| `/finance/credit-accounts/{creditAccountId}` | Detay | FinanceEndpoints | — | amount, planTotals, principalAmount, purchaseOptionAmount … | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-movements` | Liste | FinanceEndpoints.CreditMovements | — | amount, expectedCreditVersion, functionalAmount | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-bank-limits` | Liste | FinanceEndpoints.CreditLimits | — | amount, exceedsLimit, expectedCreditVersion, expectedCurrentLimitId … | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/party-credit-panel/parties/{partyId}/accounts/{companyAccountId}` | Detay | FinanceEndpoints | cari bazlı; sahip yok | amount, amounts, creditLimit | ayrı amount.read | credit-limits/collaterals/open-items read + amount.read |
| `/finance/official-invoice-import-batches/pending` | Liste | FinanceEndpoints | — | — | — | doğrulanmadı |
| `/finance/official-invoice-import-batches/{batchId}` | Detay | FinanceEndpoints | — | amount, differenceFunctionalAmount, expectedPayableFunctionalAmount, payableFunctionalAmount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/official-invoice-imports/approved-sources` | Liste | FinanceEndpoints | — | amount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/official-invoice-imports/{batchId}` | Detay | FinanceEndpoints | — | availableAmount, effectivePayableFunctionalAmount, originalAmount, outstandingAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/official-sales-invoices` | Liste | FinanceEndpoints | — | differenceFunctionalAmount, expectedPayableFunctionalAmount, payableAmount, payableFunctionalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/official-sales-invoices/{invoiceId}` | Detay | FinanceEndpoints | — | differenceFunctionalAmount, expectedPayableFunctionalAmount, payableAmount, payableFunctionalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/official-sales-invoices/currency-candidates` | Liste | FinanceEndpoints.OfficialInvoiceCandidates | — | — | — | doğrulanmadı |
| `/finance/credit-limit-opening-batches/review-queue` | Liste | FinanceEndpoints.CreditLimitOpeningBatches | SubmittedBy | totalLimit | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-limit-opening-batches/{batchId}/pending-lines` | Liste | FinanceEndpoints.CreditLimitOpeningBatches | SubmittedBy | limitAmount | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-limit-opening-batches/{batchId}` | Detay | eşlenmedi | SubmittedBy | totalLimit | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-limit-opening-batches/{batchId}/lines` | Liste | eşlenmedi | SubmittedBy | limitAmount, previousLimitAmount, total | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-limit-opening-batches/{batchId}/review` | Detay | eşlenmedi | SubmittedBy | totalLimit | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/credit-limit-opening-batches/{batchId}/review/lines` | Liste | eşlenmedi | SubmittedBy | limitAmount, previousLimitAmount, total | okuma izniyle birlikte gelir | finance.credits.read |
| `/finance/open-item-opening-batches/review-queue` | Liste | FinanceEndpoints.OpenItemOpeningBatches | SubmittedBy | totalOutstanding | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/open-item-opening-batches/{batchId}/pending-lines` | Liste | FinanceEndpoints.OpenItemOpeningBatches | SubmittedBy | outstandingAmount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/open-item-opening-batches/{batchId}` | Detay | eşlenmedi | SubmittedBy | totalOutstanding | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/open-item-opening-batches/{batchId}/lines` | Liste | eşlenmedi | SubmittedBy | exchangeRate, functionalAmount, mikroFunctionalAmount, originalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/open-item-opening-batches/{batchId}/review` | Detay | eşlenmedi | SubmittedBy | totalOutstanding | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/open-item-opening-batches/{batchId}/review/lines` | Liste | eşlenmedi | SubmittedBy | exchangeRate, functionalAmount, mikroFunctionalAmount, originalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/review-queue` | Liste | FinanceEndpoints.InstrumentOpeningBatches | SubmittedBy | totalAmount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/{batchId}/pending-lines` | Liste | FinanceEndpoints.InstrumentOpeningBatches | SubmittedBy | amount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/{batchId}` | Detay | eşlenmedi | SubmittedBy | totalAmount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/{batchId}/lines` | Liste | eşlenmedi | SubmittedBy | amount, exchangeRate, functionalAmount, mikroFunctionalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/{batchId}/review` | Detay | eşlenmedi | SubmittedBy | totalAmount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/instrument-opening-batches/{batchId}/review/lines` | Liste | eşlenmedi | SubmittedBy | amount, exchangeRate, functionalAmount, mikroFunctionalAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/finance/party-balance-transfers/preview` | Detay | FinanceEndpoints.PartyBalanceTransfers | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/party-balance-transfers/{transferId}` | Detay | FinanceEndpoints.PartyBalanceTransfers | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/payment-allocations/candidates/{paymentId}` | Detay | FinanceEndpoints.PartyBalanceTransfers | CreatedBy | amount, availableAmount, exchangeRate, itemAmount | ayrı amount.read | allocation.read + bank-payment.read + party-ledger.amount.read |
| `/finance/party-offsets/pending` | Liste | FinanceEndpoints.PartyOffsets | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/party-offsets/{offsetId}` | Liste | FinanceEndpoints.PartyOffsets | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/party-offsets/reversals/pending` | Liste | FinanceEndpoints.PartyOffsets | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/bank-statement-imports` | Detay | FinanceEndpoints.BankStatements | — | — | — | finance.bank-statements.read |
| `/finance/bank-statement-imports/{importId}` | Detay | FinanceEndpoints.BankStatements | — | amount, balance | okuma izniyle birlikte gelir | finance.bank-statements.read |
| `/finance/cash-exchanges/book-values` | Liste | FinanceEndpoints.CashExchangeBookValues | — | amount, comparisonRate, exactComparisonRate, exactTransactionRate … | okuma izniyle birlikte gelir | finance.cash-transfers.read (metot düzeyinde doğrulanmadı) |
| `/finance/cash-exchanges/book-values/{transferId}` | Detay | FinanceEndpoints.CashExchangeBookValues | — | amount, comparisonRate, exactComparisonRate, exactTransactionRate … | okuma izniyle birlikte gelir | finance.cash-transfers.read (metot düzeyinde doğrulanmadı) |
| `/finance/open-items` | Liste | FinanceOpenItemReadEndpoints | CreatedBy (sistem kaydı olabilir) | amount, initialAmount, outstandingAmount | sunucuda gizleniyor | finance.open-items.read + amount.read |
| `/finance/open-items/{openItemId}` | Detay | FinanceOpenItemReadEndpoints | CreatedBy (sistem kaydı olabilir) | amount, initialAmount, outstandingAmount | sunucuda gizleniyor | finance.open-items.read + amount.read |
| `/finance/party-accounts` | Detay | FinanceOpenItemReadEndpoints | cari bazlı; sahip yok | amount | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/party-accounts/{partyId}/{companyAccountId}` | Detay | FinanceOpenItemReadEndpoints | cari bazlı; sahip yok | amount, balance, creditTotal, debitTotal … | sunucuda gizleniyor | finance.party-ledger.read + amount.read |
| `/finance/fx-valuation` | Detay | FinanceOpenItemReadEndpoints | — | amount, invoiceRate, rateUnavailableCount, totalGain … | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/realized-exchange-differences` | Detay | FinanceRealizedExchangeReportEndpoints | — | amount, invoiceRate, settlementRate | ayrı amount.read | finance.party-ledger.read + amount.read |
| `/finance/realized-exchange-differences/export` | Excel | FinanceRealizedExchangeReportEndpoints | — | — | — | finance.party-ledger.read + amount.read |

### Lojistik (18 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/logistics/dispatch-notes` | Liste | LogisticsEndpoints | üst talimat/sipariş | — | — | logistics.loading-instructions.read |
| `/logistics/loading-instructions/{instructionId}/dispatch-notes/{dispatchNoteId}/pdf` | PDF | LogisticsDispatchPdfEndpoints | CreatedBy; üst sipariş | — | — | logistics.loading-instructions.read |
| `/logistics/loading-instructions` | Liste | LogisticsEndpoints | CreatedBy; üst sipariş | — | — | logistics.loading-instructions.read |
| `/logistics/loading-instructions/approved-order-lines` | Liste | LogisticsEndpoints | CreatedBy; üst sipariş | — | — | logistics.loading-instructions.read |
| `/logistics/loading-instructions/{id}` | Detay | LogisticsEndpoints | CreatedBy; üst sipariş | — | — | logistics.loading-instructions.read |
| `/logistics/operations-work/sales` | Liste | LogisticsEndpoints | üst sipariş | — | — | logistics.operations-work.sales.read |
| `/logistics/operations-work/purchase` | Liste | LogisticsEndpoints | üst sipariş | — | — | logistics.operations-work.purchase.read |
| `/logistics/subcontract-deliveries` | Liste | LogisticsSubcontractDeliveryEndpoints | üst sipariş | — | — | doğrulanmadı |
| `/logistics/subcontract-deliveries/sales-lines` | Liste | LogisticsSubcontractDeliveryEndpoints | üst sipariş | — | — | doğrulanmadı |
| `/logistics/subcontract-deliveries/candidates/{salesOrderId}/{salesOrderLineId}` | Liste | LogisticsSubcontractDeliveryEndpoints | üst sipariş | — | — | doğrulanmadı |
| `/logistics/subcontract-deliveries/{instructionId}` | Detay | LogisticsSubcontractDeliveryEndpoints | üst sipariş | — | — | doğrulanmadı |
| `/logistics/plan-excess` | Liste | LogisticsEndpoints.PlanExcess | — | — | — | doğrulanmadı |
| `/logistics/transfer-departures/candidates` | Liste | LogisticsTransferDepartureEndpoints | — | — | — | doğrulanmadı |
| `/logistics/transfer-departures/{transferId}` | Detay | LogisticsTransferDepartureEndpoints | — | — | — | doğrulanmadı |
| `/logistics/transfer-outgoing-documents/by-transfer/{transferId}` | Detay | LogisticsTransferOutgoingDocumentEndpoints | CreatedBy | — | — | doğrulanmadı |
| `/logistics/dispatch-notes/{dispatchNoteId}/weighing-difference` | Detay | LogisticsWeighingDifferenceEndpoints | üst talimat/sipariş | approvalRatePercent | doğrulanmadı | logistics.weighing-differences.read |
| `/logistics/customer-returns/{customerReturnId}` | Detay | LogisticsCustomerReturnEndpoints | RequestedBy | — | — | logistics.customer-returns.read |
| `/logistics/orders/{salesOrderId}/customer-returns` | Detay | LogisticsCustomerReturnEndpoints | RequestedBy; üst sipariş | — | — | logistics.customer-returns.read |

### Cari (22 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/counterparties` | Liste | CounterpartyEndpoints | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/company-account-link-candidates` | Liste | CounterpartyEndpoints | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}` | Detay | CounterpartyEndpoints | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/company-account/deactivation-warning` | Liste | CounterpartyEndpoints.Deactivation | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/group-deactivation-preview` | Liste | CounterpartyEndpoints.Deactivation | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/contact-information` | Detay | CounterpartyEndpoints.ContactInformation | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/ibans` | Detay | CounterpartyEndpoints.PartyIbans | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/tax-identity` | Detay | CounterpartyEndpoints.TaxIdentity | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/trade-name` | Detay | CounterpartyEndpoints.TradeName | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/group-company-link` | Detay | CounterpartyEndpoints.GroupCompanyLink | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/legal-name` | Detay | CounterpartyEndpoints.LegalName | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/merge` | Detay | CounterpartyEndpoints.Merge | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/customer-groups` | Liste | CounterpartyEndpoints.CustomerGroups | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/company-account/customer-group` | Detay | CounterpartyEndpoints.CustomerGroups | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/company-account/e-document` | Detay | CounterpartyEndpoints.EDocumentProfile | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/{partyId}/identity-history` | Detay | CounterpartyEndpoints.IdentityHistory | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/opening-batches/review-queue` | Liste | CounterpartyEndpoints.OpeningBatches | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/opening-batches/{batchId}/pending-lines` | Liste | CounterpartyEndpoints.OpeningBatches | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/opening-batches/{batchId}` | Detay | eşlenmedi | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/opening-batches/{batchId}/review` | Detay | eşlenmedi | YOK (AG-046 şeması gerekir) | — | — | counterparty.parties.read |
| `/counterparties/opening-batches/{batchId}/lines` | Liste | eşlenmedi | YOK (AG-046 şeması gerekir) | total | doğrulanmadı | counterparty.parties.read |
| `/counterparties/opening-batches/{batchId}/review/lines` | Liste | eşlenmedi | YOK (AG-046 şeması gerekir) | total | doğrulanmadı | counterparty.parties.read |

### Fiyat listesi (3 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/price-lists` | Liste | eşlenmedi | CreatedBy | — | — | product.price-lists.read |
| `/price-lists/product-options` | Liste | eşlenmedi | CreatedBy | — | — | product.price-lists.read |
| `/price-lists/{priceListId}` | Detay | eşlenmedi | CreatedBy | floorUnitPrice, unitPrice | okuma izniyle birlikte gelir | product.price-lists.read |

### Ürün (6 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/products` | Liste | ProductEndpoints | YOK | evaluation | doğrulanmadı | doğrulanmadı |
| `/products/code-groups` | Detay | ProductEndpoints | YOK | — | — | doğrulanmadı |
| `/products/reference-options` | Detay | ProductEndpoints | YOK | — | — | doğrulanmadı |
| `/products/duplicate-candidates` | Detay | ProductEndpoints | YOK | evaluation | doğrulanmadı | doğrulanmadı |
| `/products/{id}/history` | Detay | ProductEndpoints | YOK | — | — | doğrulanmadı |
| `/products/{id}` | Detay | ProductEndpoints | YOK | evaluation, price | doğrulanmadı | doğrulanmadı |

### Stok (37 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/inventory/labels/{labelId}/detail` | Detay | eşlenmedi | — | balances | doğrulanmadı | inventory.labels.read + balances.read |
| `/inventory/references/parent-rolls` | Liste | eşlenmedi | — | — | — | doğrulanmadı |
| `/inventory/positions` | Liste | eşlenmedi | — | — | — | inventory.labels.read + balances.read |
| `/inventory/movements` | Liste | eşlenmedi | — | — | — | inventory.labels.read + balances.read |
| `/inventory/negative-stock-attempts` | Liste | eşlenmedi | — | — | — | doğrulanmadı |
| `/inventory/shortage-warnings` | Liste | eşlenmedi | — | — | — | doğrulanmadı |
| `/inventory/labels/{labelId}/trace` | Detay | eşlenmedi | — | — | — | inventory.labels.read + balances.read |
| `/inventory/label-trace/search` | Liste | eşlenmedi | — | — | — | doğrulanmadı |
| `/inventory/labels/{labelId}/pdf-template` | Detay | InventoryEndpoints.LabelPdf | — | — | — | inventory.labels.read + balances.read |
| `/inventory/references/products` | Liste | InventoryReferenceEndpoints | — | — | — | doğrulanmadı |
| `/inventory/references/locations` | Liste | InventoryReferenceEndpoints | — | — | — | doğrulanmadı |
| `/inventory/references/product-families` | Liste | InventoryReferenceEndpoints | — | — | — | doğrulanmadı |
| `/inventory/labels/{labelId}/stock-counts` | Liste | eşlenmedi | — | costStatus | doğrulanmadı | inventory.labels.read + balances.read |
| `/inventory/labels/{labelId}/stock-scraps` | Liste | eşlenmedi | — | — | — | inventory.labels.read + balances.read |
| `/inventory/opening-batches/review-queue` | Liste | InventoryEndpoints.OpeningBatches | SubmittedBy | — | — | doğrulanmadı |
| `/inventory/opening-batches/{batchId}/pending-lines` | Liste | InventoryEndpoints.OpeningBatches | SubmittedBy | — | — | doğrulanmadı |
| `/inventory/opening-batches/{batchId}` | Detay | eşlenmedi | SubmittedBy | — | — | doğrulanmadı |
| `/inventory/opening-batches/{batchId}/review` | Detay | eşlenmedi | SubmittedBy | — | — | doğrulanmadı |
| `/inventory/transfers` | Liste | InventoryEndpoints.TransferList | — | — | — | inventory.balances.read |
| `/inventory/transfers/{transferId}` | Detay | InventoryEndpoints.Transfers | — | — | — | inventory.balances.read |
| `/inventory/transfers/scale-check-review` | Liste | InventoryEndpoints.Transfers | — | — | — | inventory.balances.read |
| `/inventory/transfers/{transferId}/receipt-facts` | Detay | InventoryEndpoints.Transfers | — | — | — | inventory.balances.read |
| `/inventory/transfers/{transferId}/reversal-facts` | Detay | InventoryEndpoints.TransferReverse | — | — | — | inventory.balances.read |
| `/inventory/sales-orders/{salesOrderId}/lines/{salesOrderLineId}/future-allocations` | Liste | InventoryEndpoints.FutureAllocations | — | — | — | doğrulanmadı |
| `/inventory/sales-orders/{salesOrderId}/lines/{salesOrderLineId}/future-supply-options` | Liste | InventoryEndpoints.FutureSupplyOptions | — | — | — | doğrulanmadı |
| `/inventory/transfer-plan-candidates` | Liste | InventoryTransferPlanCandidateEndpoints | — | limit | doğrulanmadı | doğrulanmadı |
| `/inventory/transfer-plan-candidates/destinations` | Liste | InventoryTransferPlanCandidateEndpoints | — | limit | doğrulanmadı | doğrulanmadı |
| `/inventory/transfer-receipt-work/candidates` | Liste | InventoryEndpoints.TransferReceiptWorkCandidates | — | limit | doğrulanmadı | doğrulanmadı |
| `/inventory/transfers/{transferId}/receipt-work` | Detay | InventoryEndpoints.TransferReceiptDocuments | — | — | — | inventory.balances.read |
| `/inventory/labels/{labelId}` | Detay | InventoryEndpoints | — | — | — | inventory.labels.read + balances.read |
| `/inventory/labels/{labelId}/balances` | Detay | InventoryEndpoints | — | — | — | inventory.labels.read + balances.read |
| `/inventory/physical-allocations` | Liste | InventoryEndpoints | — | — | — | doğrulanmadı |
| `/inventory/physical-allocations/suggestions` | Liste | InventoryEndpoints | — | — | — | doğrulanmadı |
| `/inventory/labels/{labelId}/physical-allocations` | Liste | InventoryEndpoints | — | — | — | inventory.labels.read + balances.read |
| `/inventory/opening-counts/{countId}` | Detay | InventoryEndpoints | SubmittedBy | — | — | doğrulanmadı |
| `/inventory/subcontract-allocations/release-candidates` | Liste | InventorySubcontractAllocationReleaseEndpoints | — | — | — | doğrulanmadı |
| `/inventory/transfer-receipt-documents/by-transfer/{transferId}` | Liste | InventoryEndpoints.TransferReceiptDocuments | — | — | — | doğrulanmadı |

### Üretim (23 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/manufacturing/references/paint-selections` | Detay | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/references/output-products` | Liste | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/references/output-locations` | Liste | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/plans` | Liste | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/plans/{planId}/input-availability` | Detay | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/plans/{planId}/due-date-suggestion` | Detay | ManufacturingEndpoints | PreparedBy/CreatedBy | safetyMarginDays, safetyMarginHours, totalWorkingMinutes | okuma izniyle birlikte gelir | manufacturing.plans.read |
| `/manufacturing/plans/{planId}/priority` | Detay | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/plans/{planId}/work-center-queue` | Liste | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/plans/{planId}/revisions` | Detay | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/plans/{planId}` | Detay | ManufacturingEndpoints | PreparedBy/CreatedBy | — | — | manufacturing.plans.read |
| `/manufacturing/orders` | Liste | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/orders/{orderId}` | Detay | ManufacturingEndpoints | — | costStatus | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/orders/{orderId}/mass-balance` | Detay | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/orders/{orderId}/mass-balance/explanation` | Detay | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/orders/{orderId}/lineage` | Detay | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/orders/{orderId}/cost-trace` | Detay | ManufacturingEndpoints | — | cost, costBasis, costPerKgTl, rawMaterialCostPerKgTl | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/orders/{orderId}/non-kg-inputs` | Detay | ManufacturingEndpoints | — | — | — | doğrulanmadı |
| `/manufacturing/orders/{orderId}/production-cost-usd` | Detay | ManufacturingEndpoints | — | amountUsd, costPerKgUsd, distributedTotalUsd, inputTotalUsd … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/orders/{orderId}/cost-generations` | Detay | ManufacturingEndpoints | — | costDifferenceEventId, originalTlAmount, usdUnitCostPerKg | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/orders/{orderId}/production-cost` | Detay | ManufacturingEndpoints | — | amountTl, costBasis, costPerKgTl, distributedTotalTl … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/orders/{orderId}/production-cost/explanation` | Detay | ManufacturingEndpoints | — | amountTl, costBasis, displayedCostPerKgTl, exchangeRate … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/manufacturing/reports/output-above-input-closures` | Liste | ManufacturingEndpoints | — | cost | okuma izniyle birlikte gelir | manufacturing.orders.read |
| `/manufacturing/scrap-prices` | Liste | ManufacturingEndpoints | — | scrapPriceId | okuma izniyle birlikte gelir | manufacturing.scrap-prices.read |

### Muhasebe (28 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/accounting/posting-account-mappings/workspace` | Detay | AccountingEndpoints.PostingMappingWorkspace | — | — | — | accounting.posting-mappings.read |
| `/accounting/fiscal-classifications/workspace` | Detay | AccountingEndpoints.PostingMappingWorkspace | — | — | — | doğrulanmadı |
| `/accounting/credit-movement-proposals` | Liste | AccountingEndpoints.CostDifferences | — | amount, functionalAmount | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/manufacturing-cost-differences` | Liste | AccountingEndpoints.CostDifferences | — | credit, debit, originalTlAmount, tlUnitCostPerKg … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/accounting/finance-journal-sources` | Liste | AccountingEndpoints.FinanceSources | — | amount, sourceAmount, targetAmount | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/periods/{periodId}/lifecycle` | Detay | AccountingEndpoints.PeriodLifecycle | — | — | — | accounting.periods.read |
| `/accounting/periods` | Liste | AccountingEndpoints | — | — | — | accounting.periods.read |
| `/accounting/periods/{periodId}` | Detay | AccountingEndpoints | — | — | — | accounting.periods.read |
| `/accounting/journals` | Liste | AccountingEndpoints | — | totalCredit, totalDebit | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/journals/{journalId}` | Detay | AccountingEndpoints | — | credit, debit, totalCredit, totalDebit | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/trial-balance` | Detay | AccountingEndpoints | — | balance, balanceSide, credit, currencyTotals … | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/account-plan` | Detay | AccountingEndpoints | — | — | — | doğrulanmadı |
| `/accounting/approved-source-catalog/packages/{packageId}` | Detay | AccountingEndpoints | — | — | — | doğrulanmadı |
| `/accounting/posting-account-mappings/active` | Detay | AccountingEndpoints | — | — | — | accounting.posting-mappings.read |
| `/accounting/posting-account-mappings/{mappingVersion}` | Detay | AccountingEndpoints | — | — | — | accounting.posting-mappings.read |
| `/accounting/normal-journal-draft-sources/{sourceId}` | Detay | AccountingEndpoints | — | amount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/accounting/normal-journal-drafts/{draftId}` | Detay | AccountingEndpoints | — | amount | okuma izniyle birlikte gelir | doğrulanmadı |
| `/accounting/normal-journal-drafts/{draftId}/accounts` | Detay | AccountingEndpoints | — | — | — | doğrulanmadı |
| `/accounting/posting-queues` | Detay | AccountingEndpoints | — | linesAwaitingAmount | okuma izniyle birlikte gelir | accounting.posting-queues.read |
| `/accounting/fiscal-corrections/sources` | Liste | AccountingEndpoints.FiscalCorrections | — | — | — | doğrulanmadı |
| `/accounting/fiscal-corrections/pending` | Liste | AccountingEndpoints.FiscalCorrections | — | — | — | doğrulanmadı |
| `/accounting/fiscal-corrections/{id}` | Detay | AccountingEndpoints.FiscalCorrections | — | — | — | doğrulanmadı |
| `/accounting/source-vouchers` | Liste | AccountingEndpoints.SourceVouchers | — | exchangeRate, functionalAmount | okuma izniyle birlikte gelir | accounting.journals.read |
| `/accounting/invoice-line-cogs/source` | Detay | AccountingEndpoints.InvoiceLineCogs | — | — | — | doğrulanmadı |
| `/accounting/invoice-line-cogs/options` | Detay | AccountingEndpoints.InvoiceLineCogs | — | — | — | doğrulanmadı |
| `/accounting/invoice-line-cogs/{invoiceId}/lines/{invoiceLineId}` | Detay | AccountingEndpoints.InvoiceLineCogs | — | amount, currentJournalTotal, exactSignedAmount, exactSignedAmountText … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/accounting/inventory-cost-proposals/{kind}` | Liste | AccountingEndpoints.InventoryCosts | — | capturedCostFingerprints, exactSignedAmount, exactSignedAmountText, exactTlAmount … | okuma izniyle birlikte gelir | doğrulanmadı |
| `/accounting/inventory-cost-proposals/{kind}/options` | Detay | AccountingEndpoints.InventoryCosts | — | — | — | doğrulanmadı |

### Rapor (3 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/reporting/reports` | Detay | ReportingEndpoints | — | — | — | doğrulanmadı |
| `/reporting/reports/{reportId}` | Detay | ReportingEndpoints | — | — | — | doğrulanmadı |
| `/reporting/saved-views` | Liste | ReportingEndpoints | — | — | — | doğrulanmadı |

### Onay/iş (24 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/work/approvals` | Liste | WorkApprovalEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/approvals/{kind}/{approvalId}` | Detay | WorkApprovalEndpoints | kaynak modülün kaydı | amount, differenceFunctionalAmount, expectedPayableFunctionalAmount, payableFunctionalAmount | doğrulanmadı | doğrulanmadı |
| `/work/queue` | Liste | WorkQueueEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/inbox` | Liste | WorkInboxEndpoints | kaynak modülün kaydı | limit | doğrulanmadı | doğrulanmadı |
| `/work/exception-home` | Liste | WorkExceptionHomeEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/deadlines` | Liste | WorkDeadlineEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/notifications` | Liste | WorkNotificationEndpoints | kaynak modülün kaydı | costKind | doğrulanmadı | doğrulanmadı |
| `/work/morning-summary` | Detay | WorkMorningSummaryEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/owner-service-follow-ups` | Liste | WorkOwnerFollowUpEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/owner-follow-ups` | Liste | WorkOwnerFollowUpEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/accounting-correction-follow-ups` | Liste | WorkOwnerFollowUpEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/approval-rules` | Detay | WorkApprovalRuleEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/delegations/people` | Liste | WorkDelegationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/delegations` | Liste | WorkDelegationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/decisions/{kind}/{id}` | Detay | WorkDecisionEndpoints | kaynak modülün kaydı | amount, amountScale, amountText, amounts … | sunucuda gizleniyor | doğrulanmadı |
| `/work/records/{recordType}/{recordId}/notes` | Liste | WorkCollaborationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/tasks/mine` | Liste | WorkCollaborationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/records/{recordType}/{recordId}/tasks` | Liste | WorkCollaborationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/inbox-notifications` | Liste | WorkCollaborationEndpoints | kaynak modülün kaydı | costKind | doğrulanmadı | doğrulanmadı |
| `/work/people` | Detay | WorkCollaborationEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/approval-follow-ups` | Liste | WorkApprovalFollowUpEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/assistant-memory/mine/status` | Detay | WorkAssistantMemoryEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/assistant-memory/mine/entries` | Liste | WorkAssistantMemoryEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |
| `/work/assistant-memory/oversight/users/{userId}/entries` | Liste | WorkAssistantMemoryEndpoints | kaynak modülün kaydı | — | — | doğrulanmadı |

### Arama (1 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/search` | Liste | GlobalSearchEndpoints | — | — | — | doğrulanmadı |

### Belge (5 GET ucu)

| Uç | Tür | Uç dosyası | Kayıt sahibi | Fiyat/tutar alanı | Fiyat bugün | Okuma izni |
|---|---|---|---|---|---|---|
| `/documents` | Liste | DocumentEndpoints | — | — | — | doğrulanmadı |
| `/documents/link-candidates` | Liste | DocumentEndpoints | — | — | — | doğrulanmadı |
| `/documents/{id}/content` | PDF | DocumentEndpoints | — | — | — | doğrulanmadı |
| `/documents/{id}/versions` | Liste | DocumentEndpoints | — | — | — | doğrulanmadı |
| `/documents/{id}/versions/{versionNo}/content` | PDF | DocumentEndpoints | — | — | — | doğrulanmadı |

## En küçük tasarım (öneri)

- Ortak çekirdek, tek yeni dosya: `BuildingBlocks/Security/RecordVisibilityV1.cs`. Sonuç üç değerden biridir: `None`, `Own(ActorId)`, `All`.
  Okuma izni yoksa `None`; okuma izni varsa `Own`; ayrıca modülün "tüm kayıtlar" izni şirket genelinde varsa `All`.
  Ad merkezi katalogda **yokken** ayrım yürürlükte değildir (`NotActivated`: bugünkü davranış). Ad kataloğa girince kendiliğinden
  başlar; o andan sonra şirket geneli yetki dışındaki her cevap `Own` olur. Yetki okuması hata verirse hata yükselir, kapsam uydurulmaz.
  Rol adı içermez, veritabanı ve şema gerektirmez. Host açılışta `RecordVisibilityV1.NotActivatedNames(...)` ile görünür uyarı yazmalıdır
  (host dosyası ortak; yazılmadı).
- Süzgeç SQL sorgusunda, sayfalama ve sayımdan **önce** uygulanır. Kimlikle istenen gizli kayıt, olmayan kayıtla aynı 404'ü alır.
- Kapsam, mevcut okuma çitinde olduğu gibi yanıt verilmeden önce yeniden ölçülür.
- Kimlikle çalışan komutlar da aynı kontrolü geçer; yoksa 409/422 yanıtı gizli kaydın varlığını sızdırır.
- Önerilen izin adları (kayıt ve atama yapılmadı): `sales.records.all.read`, `purchasing.records.all.read`.
  Finans için ayrım kurulmaz: rol taslağında satış temsilcisi ve satın almacı hiçbir `finance.*` okuma izni almaz.

**Devreye alma etkisi:** "tüm kayıtlar" izni atanmadan kod yayına girerse müdür, muhasebe, GM ve admin de yalnız kendi kayıtlarını görür.
Atama aynı sürümde, insan kapısından geçerek yapılmalıdır.

## Örnek modül: satış teklifi

Açık dallarda ve taranan açık PR'larda teklif dosyalarına dokunan yok; liste, detay, PDF ve fiyat gizleme aynı yerde. `Sales/**` yazma yasağında olduğu için izin gerekir.

| Dosya | Değişiklik |
|---|---|
| `BuildingBlocks/Security/RecordVisibilityV1.cs` (yeni) | ortak çekirdek |
| `Sales.Application/Contracts/SalesDraftServiceContracts.cs` | "tüm kayıtlar" izin bağı |
| `Sales.Application/Contracts/SalesQuoteContractsV1.cs` | liste süzgeci parametresi |
| `Sales.Application/SalesDraftService.Quotes.cs` | liste, detay, revizyon, kayıp, siparişe çevirme |
| `Sales.Application/SalesDraftService.ApprovalRequests.cs` | teklifin süre aşımı talepleri |
| `Sales.Infrastructure/Persistence/SalesStore.Quotes.cs` | `CreatedBy` süzgeci (şema değişmez) |
| `tests/GoymenERP.Sales.UnitTests/*Quote*`, `tests/GoymenERP.Api.IntegrationTests/SalesQuoteSqlServer*` | 2 temsilci × 1 müdür × 2 şirket |

## Şema

AG-006 için migration gerekmez. AG-046 için Cari'de `CompanyPartyAccounts.ResponsibleUserId` (boş olabilir) gerekir; dosyalar:
`Counterparty.Domain/Accounts/CompanyPartyAccount.cs`, `CounterpartyDbContext.cs`, yeni migration + Designer + snapshot, yeni komut dosyası
`CounterpartyCommandService.Responsible.cs`, `CounterpartyReadService.cs`, yeni uç dosyası, testler. `CounterpartyModuleExtensions.cs` #1469'da kilitli.

## Ortak kayıt ihtiyacı (sahibi oturum yazar)

1. `ErpPermissions.cs` + modül izin bildirimleri: iki yeni ad, `CompanyWideOnly`.
2. Rol–yetki taslağı satırları (atama yok).
3. Recovery envanteri, mimari parmak izi ve `tools/relational_inventory/sales.txt` yenilemesi.
4. Kapsam listeyi değiştirdiği için OpenAPI şeması değişmez; KLN-D150 tutar sütunu şemayı değiştirir.

## Rol taslağı için öneri (atama yapılmadı)

| Ad | Önerilen roller | Neden |
|---|---|---|
| `sales.records.all.read` | GM, SATM, MUH, MUHM, OPM, DEPO, KNT | ROL-D60; OPM, DEPO ve KNT sevk listelerini bütün siparişler için kullanır, satış fiyatı izinleri yoktur |
| `purchasing.records.all.read` | GM, ALMM, MUH, MUHM, OPM, DEPO | ROL-D60; DEPO bütün siparişlerin malını kabul eder, OPM kabul farkını onaylar |

SYS bugün satış ve satın alma okuma izni almaz; "tümü" izni tek başına hiçbir kayıt açmaz.

**Çelişki:** taslakta satış temsilcisi `sales.orders.over-delivery.approve` ve `sales.orders.risk-exception.approve` için `K` alır; kendi
kaydını onaylayamaz, ROL-D60 ile başkasının siparişini de göremez. Bu iki hücre ayrım başlayınca işlevsiz kalır.

## Modül bağlama listesi

Her modülde kalıp aynıdır: (1) bindings kaydına `RecordsAllReadPermission`; (2) serviste `RecordVisibilityV1.MeasureAsync(...)`; (3) listede
sonucu store sorgusuna **zorunlu parametre** olarak ver, sayfa ve sayımdan önce `Where`; (4) tek kayıtta `Sees(...)` yanlışsa mevcut
`not_found` 404; (5) yazmada kontrolü sürüm ve durum kurallarından önce yap; (6) anahtar tekrarında da kontrol et. Örnek: `SalesDraftService.Quotes.cs`.

### Satış — sipariş, talep, sözleşme, rapor, onay kutusu (BAĞLANDI)

Sahip: siparişte `CreatedBy` veya `Header.SalesOwnerUserId`; teklif, talep ve sözleşmede `CreatedBy`. Kural tek yerdedir:
serviste `SalesRecordOwnersV1`, SQL'de `SalesRecordVisibilityQueries.VisibleTo`. `sales.records.all.read` kataloğa girene kadar
davranış bugünküyle aynıdır.

| Yer | Nasıl |
|---|---|
| Sipariş listesi, talep listesi, sözleşme listesi | store'a zorunlu `RecordVisibilityV1`; sayfa süzgeçten sonra kesilir |
| Sipariş detayı ve bütün alt okumaları (toplam, vergi, kg fiyatı, PDF fiyatları, durum, iade, teslim, yükleme, risk) | `FindVisibleDraftAsync`; gizli kayıt yok kaydıyla aynı 404 |
| Siparişe yazan bütün komutlar | `RequireVisibleDraftAsync`, anahtar tekrarından ve iş kuralından önce |
| Talep onayı, başkasının talebinden teklif | `RequireVisibleRequestAsync`; teklifte gizli talep "bilinmeyen talep" cevabı alır |
| Risk istisnası, imzalı onay, sözleşme iskontosu | her serviste aynı kapı |
| Seçili karar okumaları (taban fiyat, iskonto, fazla teslim, kalan, talep, teklif, risk, sözleşme) | gizli kayıt `NotFound` |
| Açık sipariş ve kayıp teklif raporu | süzgeç gruplama, sayım ve toplamdan önce |
| Onay kutusu | sorguda süzülür; "daha var" bilgisi de gizli kaydı belli etmez |
| Genel arama (`SalesOrderGlobalSearchSource`) | ilk listede yoktu, eklendi |

Bilerek süzülmeyen yerler:

- `ApprovalRequests` lojistik kapısı ve `ShipmentRiskGate`: sistem okuması.
- `RiskCheck` müşteri toplamı: müşterinin **bütün** açık siparişlerini saymak zorunda. Önceki listede "süz" yazması hataydı;
  süzülürse risk limiti eksik hesaplanır.
- Zamanında teslim raporu (`ListPromisedDraftsAsync`) ve modüller arası okuma portları: sahibi başka modüldür, kendi yetkisini ölçer.
- `SalesControlCenterService`: yalnız fatura ve sevkiyat okur, Q-14 ile birlikte yapılır.

### Sevk, fatura, iade (E)

Bağlı belgenin görünürlüğü Q-14'e bağlıdır. Çekirdek ikisini de taşır; varsayılan dar olandır (B).
A: `Sees(belge.CreatedBy, sipariş.CreatedBy, sipariş.SalesOwnerUserId)`. B: `Sees(belge.CreatedBy)`.

| Dosya | Yöntem | Çağrı |
|---|---|---|
| `SalesStore.Invoices.cs` 150 · `SalesInvoiceService.cs` 211, 218, 233 | liste, detay, siparişin faturaları | store parametresi; detayda `Sees` |
| `SalesInvoiceService.Export.cs` 21 | Excel | listeyle aynı süzülmüş sorgu |
| `SalesInvoiceService.cs` 260–286 · `.Finalize.cs` 19, 124 · `.Match.cs` 16 | kimlikle komutlar | `Sees`, sürüm kontrolünden önce |
| `SalesInvoiceService.SubcontractList.cs` 7 · `.SubcontractService.cs` 216 · `.SubcontractLifecycle.cs` 17–108 | fason fatura | aynı |
| `SalesStore.CustomerReturns.cs` 138 · `SalesCustomerReturnService.cs` 134–158, 250, 341, 354 | iade | aynı |
| `SalesDispatchReadService.cs` 48, 152, 209 | irsaliye listesi, tartım farkı, fatura adayları | siparişin sahibi (471 `ReadOrderReferencesAsync` cevabı); sayfayı süzgeçten sonra kes |
| `LogisticsInstructionService.cs` 281, 303, 347 · `.DispatchNotes.cs` 127 · `.PendingShipments.cs` 14 · `.PlanExcess.cs` 8 | lojistik listeleri | sipariş sahibi Satış'tan okuma portuyla gelir; Satış tablosuna doğrudan bakılmaz |
| `LogisticsCustomerReturnService.cs` 92, 103 · `LogisticsOperationsWorkService.cs` | iade ve operasyon işleri | aynı port |
| `GoymenERP.Api/WorkRuntime/WorkCollaborationHostV1.cs` 53–173 | kayıt yorumları | modülün detay servisinden geçer; o servis bağlanınca kapanır, ayrı kural yazma |

### Satın alma — sipariş, talep, mal kabul, tedarikçi teyidi, onay kutusu (BAĞLANDI)

Sahip: sipariş `CreatedBy` veya `CurrentPreparedBy` (tedarikçi değişikliğini yapan); talep `CreatedBy`; mal kabul partisi, etiket ve tedarikçi
teyidi siparişinin sahibiyle görünür. Ad `purchasing.records.all.read`; kataloğa girene kadar davranış değişmez.

| Yer | Nasıl |
|---|---|
| `PurchasingService.RecordVisibility.cs` | bir siparişi veya talebi adıyla isteyen her işlemin başındaki kapı; anahtar tekrarından, sürümden ve durumdan önce; gizli kayıt = olmayan kayıt (404) |
| `ListOrdersAsync`, `ListRequestsAsync`, `SearchLabelsAsync`, `ListRequestSourcingAsync` | zorunlu `RecordVisibilityV1`; süzgeç SQL'de, sayfadan önce; kapsam okuma sırasında değişirse 403 |
| Talepten sipariş açma | başkasının talebi, olmayan taleple aynı cevap (409 `invalid_reference`) |
| Talebin siparişleri | sipariş edilen ve taslak miktar şirketin toplamıdır; yalnız okuyanın kendi siparişleri adıyla listelenir (ASSUMPTION-AG006-1; Orchestration kabul etti, geri alınabilir) |
| `PurchaseSupplierConfirmationServiceV1` | önizleme, kayıt ve listede aynı kapı |
| `PurchasingWorkInboxFence` + sipariş, talep, mal kabul partisi kaynakları | liste, "daha var" ve karar okuması |

Bilerek süzülmeyen: başka modüllerin sistem okumaları (açık satır, gelecek tedarik, maliyet) ve Stok'un etiket izi (`InventoryLabelTraceHostSources`:
Stok izniyle Stok kaydı okunur, sipariş gösterilmez).

Bağlanmayan:

| Dosya | Neden |
|---|---|
| `.SupplierReturn*.cs` ve `PurchaseSupplierReturnCostExceptionWorkInboxSourceV1` | AG-080 aynı dosyalarda; en son yazılacak |
| `PurchaseIncomingInvoiceWorkflow.cs`, `PurchaseServiceOrderServiceV1.cs`, `PurchaseAdditionalCostServiceV1.cs` ve bunların onay kutusu kaynakları | Q-14 cevabı |

Ad kataloğa girince 8 birim testinin "hangi izin ölçüldü" listesi güncellenmeli (onay kutusu kaynakları 7, karma fiyat 1); davranış farkı görülmedi.

Satır numaraları taban `7040b66c` + `ec0c82a8` içindir. Liste kod aramasıyla çıkarıldı; her satır çalıştırılarak doğrulanmadı.
