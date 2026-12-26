import { decimalInputText } from '../ui/decimalInput'
import type { DocumentDraft } from '../ai/documentDraftContract'
import { isDateOnly, parseQuantityInput } from './wirePrimitives'
import { LIMITS } from './contract'
import { addLine, browserIds, isOrderDraftPristine, setLineProduct, updateLine, type OrderDraftFormValues, type OrderDraftOptions } from './orderDraftForm'

export function verifiedDocumentDate(draft: DocumentDraft): string | null {
  const field = draft.documentDate
  return field.status === 'verified' && field.value !== null && isDateOnly(field.value) ? field.value : null
}
/** All-or-nothing, human-triggered line preparation from this date's actual owner candidates; no money/default units. */
export function prepareSalesDocumentLines(draft: DocumentDraft, values: OrderDraftFormValues, options: OrderDraftOptions, newId = browserIds): OrderDraftFormValues | null {
  if (draft.draftKind !== 'sales-order' || draft.openIn.screenCode !== 'sales.drafts.create'
    || verifiedDocumentDate(draft) !== values.businessDate || draft.quarantineFindings.length !== 0
    || draft.counterparty.matchedPartyId === null || values.partyId !== draft.counterparty.matchedPartyId
    || !options.accounts.some(account => account.partyId === values.partyId && account.companyAccountId === values.companyAccountId)
    || draft.currency.status !== 'verified' || !options.currencies.some(currency => currency.currencyId === values.currencyId && currency.label === draft.currency.value)
    || draft.lines.length === 0 || draft.lines.length > LIMITS.lines
    || !isOrderDraftPristine({ ...values, businessDate: '', partyId: '', companyAccountId: '', currencyId: '' })) return null
  const selected = draft.lines.map(line => {
    const product = options.products.find(candidate => candidate.productId === line.matchedProductId && candidate.productVersion === line.matchedProductVersion)
    const units = product?.orderUnits.filter(unit => unit.code === line.unit.value) ?? []
    const unit = units.length === 1 ? units[0] : undefined
    return product && line.productCode.status === 'verified' && line.productCode.value === product.code
      && ![line.section, line.wallThickness, line.length].some(field => field.status === 'invalid')
      && unit !== undefined && line.unit.status === 'verified' && line.quantity.status === 'verified'
      && line.quantity.value !== null && parseQuantityInput(line.quantity.value).ok ? { product, unit, quantity: line.quantity.value } : null
  })
  if (selected.some(line => line === null)) return null
  let result: OrderDraftFormValues = { ...values, lines: [] }
  for (const line of selected) {
    if (line === null) return null
    const id = newId()
    result = addLine(result, id)
    result = setLineProduct(result, id, line.product.productId)
    result = updateLine(result, id, { orderUnitId: line.unit.unitId, quantityText: decimalInputText(line.quantity) })
  }
  return result
}
