import { incomingInvoiceFixture, invoiceTestId as id } from './incomingInvoiceFixtures.testSupport'
import type { CommercialBinding, CommercialPreview } from './unorderedCommercialApi'
export function commercialFixture(): { binding: CommercialBinding; preview: CommercialPreview } {
  const original = incomingInvoiceFixture(), line = { ...original.lines[0], linePurpose: 'resale' }
  const invoice = { ...original, version: '9007199254740993', lines: [line] }
  return { binding: { company: invoice.companyId, actor: 'reviewer', invoice, line }, preview: {
    companyId: invoice.companyId, invoice: { id: invoice.id, version: invoice.version, lineId: line.id, productId: line.productId,
      productVersion: '7', supplierPartyId: invoice.supplierPartyId, companyAccountId: invoice.companyAccountId, unitId: line.unitId,
      linePurpose: line.linePurpose, quantity: '2', currencyId: invoice.currencyId, functionalCurrencyId: invoice.functionalCurrencyId,
      moneyScale: invoice.moneyScale, functionalScale: invoice.functionalScale, officialRate: invoice.officialRate,
      amounts: line.amounts, functionalAmounts: line.functionalAmounts, documentId: invoice.documentId, documentVersion: invoice.documentVersion,
      documentSha256: 'a'.repeat(64), ettn: invoice.ettn, officialNumber: invoice.officialNumber, invoiceDate: invoice.invoiceDate,
      unitProfileId: id(30), unitProfileVersion: '9007199254740995', quantityScale: 6, preparedBy: 'invoice-maker' },
    receipt: { acceptanceId: id(31), acceptanceLineId: id(32), acceptanceVersion: '9007199254740997', receiptId: id(33), lotId: id(34),
      labelId: id(35), labelVersion: '1', movementId: id(36), locationId: id(37), unitId: line.unitId,
      unitProfileId: id(30), unitProfileVersion: '9007199254740995', acceptedQuantity: '2', measuredQuantityKg: '2', baseQuantity: null,
      pieceCount: null, occurrencePreparedBy: 'occurrence-maker', physicalPreparedBy: 'physical-maker' } } }
}
