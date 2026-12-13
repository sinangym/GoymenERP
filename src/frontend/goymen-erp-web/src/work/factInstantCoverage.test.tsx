/**
 * Screen review G7 (#1338 review P3-1): every instant a Work decision panel shows is marked, not just the one a page test
 * happens to assert. For each panel the fixture is walked for its instant fields (the contract names them `…AtUtc`,
 * plus the access grant's `validFromUtc`/`validUntilUtc`); each one present must be on the panel as
 * `<time dateTime="exact server value">` and its raw text must not appear.
 */
import { cleanup, render } from '@testing-library/react'
import type { ReactElement } from 'react'
import { afterEach, describe, expect, it } from 'vitest'
import { expectFactShown } from './factInstantTesting'
import { decodeWorkDecisionPreview, exactNativeClrAmount, isWorkPackageEffectiveDate, type WorkDecisionKind, type WorkDecisionPreview } from './workDecisionApi'
import { decodeWorkSalesCustomerReturnPreview } from './workSalesCustomerReturnDecision'
import { approvedSourceCatalogFixture } from './approvedSourceCatalogDecisionFixture'
import { identityAccessGrantHuman } from './identityAccessGrantDecisionFixture'
import { inventoryCostCancellationFixture } from './inventoryCostCancellationDecisionFixture'
import { inventoryCostFixture } from './inventoryCostDecisionFixture'
import { invoiceLineCogsFixture } from './invoiceLineCogsDecisionFixture'
import { manufacturingCostFixture } from './manufacturingCostDifferenceDecisionFixture'
import { normalJournalFixture } from './normalJournalDecisionFixture'
import { organizationCompanyTaxIdHuman } from './organizationCompanyTaxIdDecisionFixture'
import { postingMappingFixture } from './postingAccountMappingDecisionFixture'
import { salesContractDiscountHuman } from './salesContractDiscountDecisionFixture'
import { salesCustomerReturnHuman, salesCustomerReturnId } from './salesCustomerReturnDecisionFixture'
import { salesDiscountHuman } from './salesDiscountDecisionFixture'
import { salesOverDeliveryRequestHuman } from './salesOverDeliveryRequestDecisionFixture'
import { salesPriceFloorHuman } from './salesPriceFloorDecisionFixture'
import { salesQuoteConversionHuman } from './salesQuoteConversionDecisionFixture'
import { salesRemainderChangeHuman } from './salesRemainderChangeDecisionFixture'
import { salesRequestHuman } from './salesRequestDecisionFixture'
import { salesRiskExceptionHuman } from './salesRiskExceptionDecisionFixture'
import { sourceVoucherHuman, sourceVoucherReversalHuman } from './sourceVoucherDecisionFixture'
import { WorkApprovedSourceCatalogFacts } from './WorkApprovedSourceCatalogFacts'
import { WorkIdentityAccessGrantFacts } from './WorkIdentityAccessGrantFacts'
import { WorkInventoryCostCancellationFacts } from './WorkInventoryCostCancellationFacts'
import { WorkInventoryCostFacts } from './WorkInventoryCostFacts'
import { WorkInvoiceLineCogsFacts } from './WorkInvoiceLineCogsFacts'
import { WorkManufacturingCostDifferenceFacts } from './WorkManufacturingCostDifferenceFacts'
import { WorkNormalJournalFacts } from './WorkNormalJournalFacts'
import { WorkOrganizationCompanyTaxIdFacts } from './WorkOrganizationCompanyTaxIdFacts'
import { WorkPostingAccountMappingFacts } from './WorkPostingAccountMappingFacts'
import { WorkSalesContractDiscountFacts } from './WorkSalesContractDiscountFacts'
import { WorkSalesCustomerReturnFacts } from './WorkSalesCustomerReturnFacts'
import { WorkSalesDiscountFacts } from './WorkSalesDiscountFacts'
import { WorkSalesOverDeliveryRequestFacts } from './WorkSalesOverDeliveryRequestFacts'
import { WorkSalesPriceFloorFacts } from './WorkSalesPriceFloorFacts'
import { WorkSalesQuoteConversionFacts } from './WorkSalesQuoteConversionFacts'
import { WorkSalesRemainderChangeFacts } from './WorkSalesRemainderChangeFacts'
import { WorkSalesRequestFacts } from './WorkSalesRequestFacts'
import { WorkSalesRiskExceptionFacts } from './WorkSalesRiskExceptionFacts'
import { WorkSourceVoucherFacts } from './WorkSourceVoucherFacts'

const COMPANY = 'aaaaaaaa-0000-4000-8000-000000000001'
const INSTANT_FIELD = /AtUtc$|^valid(?:From|Until)Utc$/

/** Every non-null value of an instant field, anywhere in the panel's data. */
function instantsOf(value: unknown, found: string[] = []): string[] {
  if (Array.isArray(value)) for (const item of value) instantsOf(item, found)
  else if (typeof value === 'object' && value !== null) {
    for (const [key, field] of Object.entries(value)) {
      if (INSTANT_FIELD.test(key) && typeof field === 'string') found.push(field)
      else instantsOf(field, found)
    }
  }
  return found
}

/** A wire fixture as WorkDecisionPage reads it: through the same decoder. */
function decoded(raw: { readonly companyId: string; readonly kind: string; readonly itemId: string }): WorkDecisionPreview {
  const preview = decodeWorkDecisionPreview(raw, raw.companyId, raw.kind as WorkDecisionKind, raw.itemId)
  if (preview === null) throw new Error(`fixture of ${raw.kind} did not decode`)
  return preview
}

afterEach(cleanup)

/** The normal journal fixture is a Draft; an approved one carries its approver, approval instant, period and posting. */
function approvedNormalJournal() {
  const id = 'cccccccc-0000-4000-8000-000000000001'
  const raw = normalJournalFixture(COMPANY, id)
  return { ...raw, pending: false, normalJournalDraft: { ...raw.normalJournalDraft, draft: { ...raw.normalJournalDraft.draft,
    status: 'Approved', approvedByUserId: 'aaaaaaaa-0000-4000-8000-000000000074', approvedAtUtc: '2026-11-27T09:30:00.0000001+00:00',
    periodId: 'aaaaaaaa-0000-4000-8000-000000000075', postedJournalId: id } } }
}

/** The return fixture is wire-shaped; its own test reads it through the return decoder the same way. */
function customerReturn() {
  const human = decodeWorkSalesCustomerReturnPreview(salesCustomerReturnHuman('Approved'), COMPANY, salesCustomerReturnId,
    isWorkPackageEffectiveDate, exactNativeClrAmount)
  if (human === null) throw new Error('customer return fixture did not decode')
  return human
}

type Case = readonly [string, () => { readonly element: ReactElement; readonly data: unknown }]
const panel = <T,>(human: () => T, Facts: (props: { readonly human: T }) => ReactElement) =>
  () => { const data = human(); return { element: <Facts human={data} />, data } }
const fromPreview = <K extends keyof WorkDecisionPreview>(
  raw: () => { readonly companyId: string; readonly kind: string; readonly itemId: string }, key: K,
  Facts: (props: { readonly human: NonNullable<WorkDecisionPreview[K]> }) => ReactElement) => () => {
  const human = decoded(raw())[key]
  if (human === null || human === undefined) throw new Error(`fixture has no ${String(key)}`)
  return { element: <Facts human={human as NonNullable<WorkDecisionPreview[K]>} />, data: human }
}

const cases: readonly Case[] = [
  ['sales contract discount', panel(() => salesContractDiscountHuman(COMPANY), WorkSalesContractDiscountFacts)],
  ['sales customer return (approved)', panel(() => customerReturn(), WorkSalesCustomerReturnFacts)],
  ['sales discount (decided)', panel(() => salesDiscountHuman(COMPANY, true, '9007199254740993', false), WorkSalesDiscountFacts)],
  ['sales over-delivery (approved)', panel(() => salesOverDeliveryRequestHuman('9007199254740993', 'Approved'), WorkSalesOverDeliveryRequestFacts)],
  ['sales price floor (decided)', panel(() => salesPriceFloorHuman(COMPANY, true, '9007199254740993', false), WorkSalesPriceFloorFacts)],
  ['sales quote conversion (approved)', panel(() => salesQuoteConversionHuman(COMPANY, 'Approved'), WorkSalesQuoteConversionFacts)],
  ['sales remainder change (approved)', panel(() => salesRemainderChangeHuman('9007199254740993', 'Approved'), WorkSalesRemainderChangeFacts)],
  ['sales request (approved)', panel(() => salesRequestHuman(COMPANY, 'Approved'), WorkSalesRequestFacts)],
  ['sales risk exception (approved)', panel(() => salesRiskExceptionHuman(COMPANY, '9007199254740993', 'Approved'), WorkSalesRiskExceptionFacts)],
  ['identity access grant', panel(() => identityAccessGrantHuman(), WorkIdentityAccessGrantFacts)],
  ['company tax id', panel(() => organizationCompanyTaxIdHuman(COMPANY), WorkOrganizationCompanyTaxIdFacts)],
  ['source voucher', panel(() => sourceVoucherHuman(COMPANY), WorkSourceVoucherFacts)],
  ['source voucher (approved, reversal decided)', panel(() => sourceVoucherReversalHuman(COMPANY, true), WorkSourceVoucherFacts)],
  ['approved source catalog (active)', fromPreview(() => approvedSourceCatalogFixture(COMPANY, 'cccccccc-0000-4000-8000-000000000051', '3', '2', 'Superseded'), 'approvedSourceCatalog', WorkApprovedSourceCatalogFacts)],
  ['inventory cost cancellation (approved)', fromPreview(() => inventoryCostCancellationFixture(COMPANY), 'inventoryCostCancellation', WorkInventoryCostCancellationFacts)],
  ['inventory cost (posted)', fromPreview(() => inventoryCostFixture(COMPANY), 'inventoryCost', WorkInventoryCostFacts)],
  ['invoice line cogs (approved)', fromPreview(() => invoiceLineCogsFixture(COMPANY, true, '9223372036854775807'), 'invoiceLineCogs', WorkInvoiceLineCogsFacts)],
  ['manufacturing cost difference (posted)', fromPreview(() => manufacturingCostFixture(COMPANY, '9223372036854775807', 'Posted'), 'manufacturingCostDifference', WorkManufacturingCostDifferenceFacts)],
  ['normal journal', fromPreview(() => normalJournalFixture(COMPANY, 'cccccccc-0000-4000-8000-000000000001'), 'normalJournalDraft', WorkNormalJournalFacts)],
  ['normal journal (approved)', fromPreview(() => approvedNormalJournal(), 'normalJournalDraft', WorkNormalJournalFacts)],
  ['posting account mapping (active)', fromPreview(() => postingMappingFixture(COMPANY, '9007199254740993', '9223372036854775806', 'Superseded'), 'postingAccountMapping', WorkPostingAccountMappingFacts)],
]

describe('every instant a Work decision panel shows is marked (G7)', () => {
  it.each(cases)('%s', (_name, build) => {
    const { element, data } = build()
    const { container } = render(element)
    const instants = instantsOf(data)
    expect(instants.length).toBeGreaterThan(0)
    for (const value of instants) expectFactShown(container, value)
  })
})
