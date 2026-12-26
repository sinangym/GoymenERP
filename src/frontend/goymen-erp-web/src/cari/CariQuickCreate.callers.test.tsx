/**
 * The two order forms share ONE quick-create component. Their own tests replace it with a stub, so this file mounts
 * the real routes with the REAL component and stubs only the network (synthetic data).
 */
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { CAPABILITY } from '../shell/capabilities'
import { SALES_CAPABILITY, SALES_ROUTE } from '../sales/capabilities'
import { ORDER_DRAFT_TEXT } from '../sales/salesText'
import { PURCHASING_CAPABILITY, PURCHASING_ROUTE } from '../purchasing/capabilities'
import { ORDER_CREATE_TEXT } from '../purchasing/purchasingText'
import { PARTY_ROLE_FLAG } from './contract'
import { QUICK_CARI_TEXT as T } from './quickCreateText'
import { A_ID, ACC_A, ACC_A2, ALL_CARI_CAPABILITIES, installFetch, json, LEGAL_NAME, mutationView, PARTY, preferCompany, problem, renderAt } from './commandPageHarness'

const CODE = 'CAR-000001'
const forms = [
  { name: 'satış siparişi / yeni müşteri', capability: SALES_CAPABILITY.draftsCreate, path: SALES_ROUTE.create, role: PARTY_ROLE_FLAG.Customer, roleLabel: 'Müşteri',
    // Paket 1 (e): each form names the shared opener in its own words.
    opener: ORDER_DRAFT_TEXT.newCustomer,
    selected: () => screen.getByRole('combobox', { name: ORDER_DRAFT_TEXT.field.customer }).getAttribute('data-value') },
  { name: 'alış siparişi / yeni tedarikçi', capability: PURCHASING_CAPABILITY.orderCreate, path: PURCHASING_ROUTE[PURCHASING_CAPABILITY.orderCreate], role: PARTY_ROLE_FLAG.Supplier, roleLabel: 'Tedarikçi',
    opener: ORDER_CREATE_TEXT.newSupplier,
    selected: () => (screen.getByLabelText(ORDER_CREATE_TEXT.supplierAccount) as HTMLSelectElement).value },
] as const

/** The owner's account read for either form, answering only the searched code; `account` is what the owner offers. */
function install(role: number, capability: string, account: string) {
  const offered = { id: account, companyId: A_ID, roles: role, isActive: true, version: '1', externalIntegrationCode: null, externalPurchaseIntegrationCode: null }
  const searched = (url: string) => new URL(url, 'http://test.local').searchParams.get('q') === CODE
  const log = installFetch({
    capabilities: [...ALL_CARI_CAPABILITIES, CAPABILITY.cariPartiesCreate, capability],
    create: (call) => json(mutationView({ companyAccounts: [{ ...offered, id: ACC_A, roles: (call.body as { roles: number }).roles }] }), 201),
    counterparties: (call) => json({ items: searched(call.url) ? [{ ...mutationView({ companyAccounts: [{ ...offered, version: 1 }] }), version: 1 }] : [], nextCursor: null, hasMore: false, totalCount: null, countScope: null }),
  })
  const cari = globalThis.fetch
  const reads: { readonly company: string | null; readonly url: string }[] = []
  vi.stubGlobal('fetch', vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input), company = (init?.headers as Record<string, string> | undefined)?.['X-Company-Id'] ?? null
    if (searched(url)) reads.push({ company, url })
    if (url.includes('/sales/references/accounts')) return json({ companyId: A_ID, accounts: searched(url) ? [{ partyId: PARTY, companyAccountId: account, label: `${CODE} — ${LEGAL_NAME}` }] : [], nextCursor: null })
    // Every other owner read of the two forms is out of this file's subject and answers "unavailable".
    if (/\/(sales|purchasing|work|settings|documents|product|ai|finance)\//.test(url)) return problem(503, null)
    return cari(input, init)
  }))
  return { log, reads }
}

async function createFrom(form: (typeof forms)[number]) {
  renderAt(form.path)
  await userEvent.click(await screen.findByRole('button', { name: form.opener }, { timeout: 8000 }))
  const dialog = screen.getByRole('dialog', { name: T.title })
  expect((within(dialog).getByRole('checkbox', { name: form.roleLabel }) as HTMLInputElement).checked).toBe(true)
  await userEvent.selectOptions(within(dialog).getByLabelText('Cari türü'), '1')
  await userEvent.type(within(dialog).getByLabelText('Hukuki ad'), LEGAL_NAME)
  const submit = within(dialog).getByRole('button', { name: 'Cari oluştur' }) as HTMLButtonElement
  await waitFor(() => expect(submit.disabled).toBe(false))
  await userEvent.click(submit)
  return dialog
}

beforeEach(() => preferCompany(A_ID))
afterEach(() => { cleanup(); localStorage.clear(); sessionStorage.clear(); vi.unstubAllGlobals(); vi.restoreAllMocks() })

describe.each(forms)('real quick-create inside the real form: $name', (form) => {
  it('creates once in the open company with the form\'s own role and selects exactly the created account', async () => {
    const { log, reads } = install(form.role, form.capability, ACC_A)
    const dialog = await createFrom(form)
    await within(dialog).findByText(T.selected)
    expect(log.creates()).toHaveLength(1)
    expect(log.creates()[0]).toMatchObject({ companyId: A_ID, body: { roles: form.role } })
    expect(reads.length).toBeGreaterThan(0)
    expect(reads.every((read) => read.company === A_ID)).toBe(true)
    expect(form.selected()).toBe(`${PARTY}|${ACC_A}`)
  }, 20_000)

  it('does not select when the owner offers another account of the same party', async () => {
    install(form.role, form.capability, ACC_A2)
    const dialog = await createFrom(form)
    await within(dialog).findByText(T.notEligible)
    expect(form.selected() || null).toBeNull()
  }, 20_000)
})
