import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { CogsMappingPage } from './CogsMappingPage'
import { decodePostingMappingWorkspace } from './postingMappingApi'
import { POSTING_MAPPING_TEXT as T } from './postingMappingText'
import { isVatRate, missingMappings, parentAccountWarnings, type MappingDraftRow } from './postingMappingRows'
import fullSet from './postingMappingFullSet.fixture.json'

const state = vi.hoisted(() => ({ company: 'e0419000-0000-4000-8000-000000000001', actor: 'e0419000-0000-4000-8000-000000000002' }))
const maker = 'e0419000-0000-4000-8000-000000000003'
vi.mock('../shell/shellContext', () => ({ useShellState: () => ({ routeEntryGeneration: 1,
  activeContext: { companyId: state.company, userId: state.actor, scopeMode: 'single' } }) }))
vi.mock('../shell/shellState', () => ({ contextKey: () => state.company, contextKeyString: (key: string) => key }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => 'SENTETIK', report: vi.fn() }) }))

const accountId = (code: string) => `e0419000-0000-4000-8000-000000000${code}`
const codes = [...new Set(fullSet.map(row => row.account))].sort()
const accounts = codes.map(code => ({ accountId: accountId(code), code, name: `SENTETIK ${code}` }))
const draft = ({ account, ...row }: typeof fullSet[number]): MappingDraftRow => ({ ...row, accountId: accountId(account) })
const row = (patch: Partial<MappingDraftRow> & { readonly mappingKey: string; readonly accountCode?: string }) => ({ purpose: 'sales-invoice', itemType: null,
  linePurpose: null, isExport: null, vatRateCode: null, accountId: accountId(patch.accountCode ?? '120'), accountCode: '120', ...patch })
const mapping = (rows: unknown[], patch: Record<string, unknown> = {}) => ({ companyId: state.company, mappingVersion: 1, effectiveFrom: '2026-11-17',
  status: 'Active', version: 2, accountPlanSourceVersion: 'SENTETIK-plan', accountPlanSourceSha256: 'a'.repeat(64), preparedByUserId: maker,
  preparedAtUtc: '2026-11-17T09:00:00Z', activatedByUserId: state.actor, activatedAtUtc: '2026-11-17T10:00:00Z', rows, ...patch })
const workspace = (patch: Record<string, unknown> = {}) => ({ companyId: state.company, latestMappingVersion: 0, accountPlanState: 'Available',
  accountPlanSourceVersion: 'SENTETIK-plan', accountPlanSourceSha256: 'a'.repeat(64), accounts,
  cogsDefaults: [{ mappingKey: 'trade-goods', accountCode: '621', accountId: accountId('621') }, { mappingKey: 'manufactured', accountCode: '620', accountId: accountId('620') }],
  active: null, prepared: [], ...patch })
const withActive = (rows: unknown[]) => workspace({ latestMappingVersion: 1, active: mapping(rows) })
const waiting = (reasonCode: string, documentKind = 'sales-invoice', index = 1) => ({ sourceDocumentId: `e0419000-0000-4000-8000-0000000001${index}0`, documentKind,
  invoiceId: accountId('120'), finalizedVersion: 1, reasonCode, attemptCount: 1, firstAttemptedAtUtc: '2026-12-22T09:00:00Z', lastAttemptedAtUtc: '2026-12-22T09:00:00Z' })
const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
function serve(space: () => unknown, documents: () => Response, write: (body: { rows: MappingDraftRow[] } & Record<string, unknown>) => Response = () => json({}, 503)) {
  const writes: { rows: MappingDraftRow[] }[] = []
  vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
    if (init?.method === 'POST') { const body = JSON.parse(init.body as string); writes.push(body); return write(body) }
    return url.endsWith('/source-vouchers') ? documents() : json(space()) }))
  return writes
}
const none = () => json({ companyId: state.company, items: [], waiting: [] })
const mount = () => render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><CogsMappingPage canPrepare canActivate /></QueryClientProvider>)
const adder = () => within(screen.getByRole('group', { name: T.add }))
const choose = (label: string, value: string) => fireEvent.change(adder().getByLabelText(label), { target: { value } })
const addButton = () => adder().getByRole('button', { name: T.addButton }) as HTMLButtonElement
function enter(entry: MappingDraftRow) {
  choose(T.purpose, entry.purpose === 'purchase-invoice' ? 'purchase' : entry.linePurpose === 'sales-return' ? 'sales-return' : 'sale'); choose(T.key, entry.mappingKey)
  if (entry.purpose === 'purchase-invoice' && entry.linePurpose !== null) choose(T.linePurpose, entry.linePurpose)
  if (entry.itemType !== null) choose(T.itemType, entry.itemType)
  if (entry.vatRateCode !== null) choose(T.vatRateInput, entry.vatRateCode)
  choose(T.account, entry.accountId); fireEvent.click(addButton())
}
const submit = () => screen.getByRole('button', { name: T.prepare }) as HTMLButtonElement
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

describe('posting mapping rows', () => {
  it('enters the full accountant set and sends exactly the rows the SQL acceptance test activates', async () => {
    const rows = fullSet.map(draft)
    const writes = serve(workspace, none, body => json(mapping(body.rows.map(item => ({ ...item, accountCode: item.accountId.slice(-3) })),
      { status: 'Prepared', version: 1, preparedByUserId: state.actor, activatedByUserId: null, activatedAtUtc: null, effectiveFrom: '2026-11-01' }), 201))
    mount(); await screen.findByRole('group', { name: T.add })
    for (const entry of rows.filter(item => item.purpose !== 'cost-of-goods-sold')) enter(entry)
    fireEvent.change(screen.getByLabelText(T.trade), { target: { value: accountId('621') } })
    expect(submit().disabled).toBe(true)
    fireEvent.change(screen.getByLabelText(T.manufactured), { target: { value: accountId('620') } })
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2026-11-01' } }); fireEvent.click(submit())
    expect(await screen.findByText(T.done)).toBeTruthy()
    expect(writes).toEqual([{ expectedLatestMappingVersion: 0, effectiveFrom: '2026-11-01', rows }])
    expect(submit().disabled).toBe(true)
  })
  it('never fills or suggests an invoice account and offers no selector that cannot match its line', async () => {
    serve(workspace, none); mount(); await screen.findByRole('group', { name: T.add })
    choose(T.key, 'withholding-receivable')
    expect((adder().getByLabelText(T.account) as HTMLSelectElement).value).toBe(''); expect(addButton().disabled).toBe(true)
    for (const label of [T.itemType, T.vatRateInput, T.isExport, T.linePurpose]) expect(adder().queryByLabelText(label)).toBeNull()
  })
  it('refuses the same row twice and a rate the invoice would not carry', async () => {
    serve(() => withActive([row({ mappingKey: 'vat-output', vatRateCode: '20' })]), none); mount(); await screen.findByRole('group', { name: T.add })
    choose(T.key, 'vat-output'); choose(T.account, accountId('391')); choose(T.vatRateInput, '20')
    expect(adder().getByRole('alert').textContent).toBe(T.duplicate); expect(addButton().disabled).toBe(true)
    choose(T.vatRateInput, '%20'); expect(adder().getByText(T.vatRateBad)).toBeTruthy(); expect(addButton().disabled).toBe(true)
    choose(T.vatRateInput, '10'); expect(addButton().disabled).toBe(false)
    expect(['0', '1', '20', '100', '7.5'].every(isVatRate)).toBe(true); expect(['', '020', '20.0', '7,5', '101', '-1', '1e1'].some(isVatRate)).toBe(false)
  })
  it('keeps untouched rows, tells a sale from its return, and changes or removes only the chosen row', async () => {
    const active = [row({ mappingKey: 'revenue' }), row({ mappingKey: 'revenue', linePurpose: 'sales-return' }), row({ mappingKey: 'receivable' }),
      row({ purpose: 'cost-of-goods-sold', mappingKey: 'trade-goods' }), row({ purpose: 'cost-of-goods-sold', mappingKey: 'manufactured' })]
    const writes = serve(() => withActive(active), none); mount()
    const table = within(await screen.findByRole('table', { name: T.invoiceRows }))
    expect(table.getByRole('cell', { name: 'Satış iadesi' })).toBeTruthy()
    fireEvent.change(table.getByLabelText('Hesap: Satış iadesi · Gelir'), { target: { value: accountId('610') } })
    fireEvent.click(table.getByRole('button', { name: 'Çıkar: Satış faturası · Alacak' }))
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2027-01-01' } }); fireEvent.click(submit())
    await waitFor(() => expect(writes).toHaveLength(1))
    const sent = active.map(({ accountCode: _code, ...item }) => item)
    expect(writes[0].rows).toEqual([sent[0], { ...sent[1], accountId: accountId('610') }, sent[3], sent[4]])
  })
  it('blocks a kept account that left the active plan until another one is chosen', async () => {
    serve(() => withActive([row({ mappingKey: 'receivable', accountId: maker })]), none); mount()
    expect(await screen.findByText(T.accountOutside)).toBeTruthy()
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2027-01-01' } })
    choose(T.key, 'revenue'); choose(T.account, accountId('600')); fireEvent.click(addButton())
    expect(submit().disabled).toBe(true)
    fireEvent.change(screen.getByLabelText('Hesap: Satış faturası · Alacak'), { target: { value: accountId('120') } })
    expect(submit().disabled).toBe(false)
  })
  it('keeps the entered rows after a version conflict and sends them on the new version', async () => {
    let latest = 0
    const writes = serve(() => workspace({ latestMappingVersion: latest }), none, () => { latest = 1; return json({ code: 'accounting_posting_mapping_version_conflict' }, 409) })
    mount(); await screen.findByRole('group', { name: T.add })
    enter(row({ mappingKey: 'receivable' })); fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2027-01-01' } })
    fireEvent.click(submit()); expect((await screen.findByRole('alert')).textContent).toContain(T.conflict)
    await waitFor(() => { fireEvent.click(submit()); expect(writes.at(-1)).toMatchObject({ expectedLatestMappingVersion: 1 }) })
    expect(writes.at(-1)?.rows).toEqual(writes[0].rows)
  })
  it('says why the server refused to activate an export row', async () => {
    const prepared = mapping([row({ mappingKey: 'revenue', isExport: true })], { status: 'Prepared', version: 1, activatedByUserId: null, activatedAtUtc: null })
    serve(() => workspace({ latestMappingVersion: 1, prepared: [prepared] }), none, () => json({ code: 'accounting_posting_mapping_export_scenario_not_published' }, 409))
    mount(); fireEvent.click(await screen.findByRole('button', { name: T.activate }))
    expect((await screen.findByRole('alert')).textContent).toBe(`${T.exportRefused} (409)`)
  })
  it('freezes the rows while the outcome of a 503 is unknown', async () => {
    serve(workspace, none); mount(); await screen.findByRole('group', { name: T.add })
    enter(row({ mappingKey: 'receivable' })); fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2027-01-01' } })
    fireEvent.click(submit()); expect(await screen.findByRole('button', { name: T.retry })).toBeTruthy(); expect(submit().matches(':disabled')).toBe(true)
  })
  it('warns the person who enters and the person who activates about export and withheld returns', async () => {
    const prepared = mapping([row({ mappingKey: 'revenue', isExport: true }), row({ mappingKey: 'withholding-receivable', linePurpose: 'sales-return' })],
      { status: 'Prepared', version: 1, activatedByUserId: null, activatedAtUtc: null })
    serve(() => workspace({ latestMappingVersion: 1, prepared: [prepared] }), none); mount(); await screen.findByRole('group', { name: T.add })
    expect(screen.getAllByRole('note').map(note => note.textContent)).toEqual([T.exportWarning, T.returnWithholdingWarning])
    choose(T.key, 'revenue'); choose(T.isExport, 'yes'); expect(adder().getByRole('note').textContent).toBe(T.exportWarning)
    choose(T.purpose, 'sales-return'); choose(T.key, 'withholding-receivable'); expect(adder().getByRole('note').textContent).toBe(T.returnWithholdingWarning)
  })
  it('warns about a parent account when it is entered and when it is activated, without blocking it', async () => {
    const plan = [...accounts, { accountId: maker, code: '120.01', name: 'SENTETIK alt' }]
    const prepared = mapping([row({ mappingKey: 'receivable' })], { status: 'Prepared', version: 1, activatedByUserId: null, activatedAtUtc: null })
    serve(() => workspace({ accounts: plan, latestMappingVersion: 1, prepared: [prepared] }), none); mount(); await screen.findByRole('group', { name: T.add })
    expect(screen.getByRole('note').textContent).toBe('120: Bu bir ana hesap; alt hesabı var.')
    expect((screen.getByRole('button', { name: T.activate }) as HTMLButtonElement).disabled).toBe(false)
    choose(T.key, 'receivable'); choose(T.account, maker); expect(adder().queryByRole('note')).toBeNull()
    choose(T.account, accountId('120')); expect(adder().getByRole('note').textContent).toBe(T.parentAccount('120')); expect(addButton().disabled).toBe(false)
  })
  it('takes only a code continued after a separator as a parent, whatever the separator is', () => {
    const plan = ['12', '120', '120-01', '153 01', '153', '1530'].map((code, index) => ({ accountId: `${index}`, code }))
    expect(parentAccountWarnings(plan, plan)).toEqual([T.parentAccount('120'), T.parentAccount('153')])
  })
})
describe('mappings the waiting documents ask for', () => {
  it('names the missing row and never reads an unreadable list as nothing missing', async () => {
    serve(workspace, () => json({ companyId: state.company, items: [], waiting: [waiting('withholding_counter_pending'), waiting('withholding_counter_pending', 'sales-invoice', 2)] })); mount()
    expect(await screen.findByText('Satış: etkin eşlemede satırı yok: Tevkifat alacağı. (2 belge)')).toBeTruthy()
    cleanup(); serve(workspace, () => json({}, 403)); mount()
    expect(await screen.findByText(T.missingUnavailable)).toBeTruthy(); expect(screen.queryByText(T.missingNone)).toBeNull()
  })
  it('claims only what the active rows show', () => {
    const text = (reason: string, kind: string, active: ReturnType<typeof row>[]) => missingMappings([waiting(reason, kind)], active).map(item => item.text)
    expect(text('mapping_pending', 'sales-return-invoice', [row({ mappingKey: 'receivable' }), row({ mappingKey: 'revenue', linePurpose: 'sales-return' })]))
      .toEqual(['Satış iadesi: etkin eşlemede satırı yok: Alacak, Hesaplanan KDV.'])
    expect(text('mapping_pending', 'sales-invoice', ['receivable', 'revenue', 'vat-output'].map(mappingKey => row({ mappingKey })))).toEqual([`Satış: ${T.missingSelector}`])
    expect(text('withholding_counter_pending', 'sales-invoice', [row({ mappingKey: 'withholding-receivable' })])).toEqual([`Satış: ${T.missingRetry}`])
    expect(text('return_residue_pending', 'sales-return-invoice', [])).toEqual([])
  })
})

describe('finance mapping rows', () => {
  const cashId = 'e0419000-0000-4000-8000-0000000000c1'; const itemId = 'e0419000-0000-4000-8000-0000000000e1'
  const cash = { account: { id: cashId, companyId: state.company, currencyId: accountId('120'), displayName: 'SENTETIK Merkez kasa', status: 'Approved', isActive: true,
    rejectionReason: null, pendingChange: null, version: '1' }, isOwnProposal: false, isOwnPendingChange: false }
  const finance = () => within(screen.getByRole('group', { name: T.addFinance }))
  const pick = (label: string, value: string) => fireEvent.change(finance().getByLabelText(label), { target: { value } })
  const kind = (text: string) => pick(T.financeKind, (finance().getByRole('option', { name: text }) as HTMLOptionElement).value)
  const add = () => finance().getByRole('button', { name: T.addFinanceButton }) as HTMLButtonElement
  function serveFinance(space: () => unknown, lists: Record<string, () => Response>) {
    const writes: { rows: MappingDraftRow[] }[] = []
    vi.stubGlobal('fetch', vi.fn(async (url: string, init?: RequestInit) => {
      if (init?.method === 'POST') { writes.push(JSON.parse(init.body as string)); return json({}, 503) }
      const list = Object.entries(lists).find(([path]) => url.endsWith(path))
      return list ? list[1]() : url.endsWith('/source-vouchers') ? none() : json(space()) }))
    return writes
  }
  it('maps one named cash account and one named expense item, and sends their exact ids', async () => {
    const writes = serveFinance(workspace, { '/finance/cash-accounts': () => json({ companyId: state.company, items: [cash] }),
      '/expense-items': () => json({ companyId: state.company, items: [{ id: itemId, code: 'KIRA', displayName: 'SENTETIK Kira' }] }) })
    mount(); await screen.findByRole('group', { name: T.addFinance })
    kind('Kasa ve banka · Kasa'); await finance().findByRole('option', { name: 'SENTETIK Merkez kasa' })
    pick(T.account, accountId('120')); expect(add().disabled).toBe(true)
    pick(T.financeTarget, cashId); fireEvent.click(add())
    expect((await screen.findByRole('table', { name: T.invoiceRows })).textContent).toContain('SENTETIK Merkez kasa')
    kind('Kasa ve banka · Kasa'); await finance().findByRole('option', { name: 'SENTETIK Merkez kasa' }); pick(T.financeTarget, cashId); pick(T.account, accountId('600'))
    expect(finance().getByRole('alert').textContent).toBe(T.duplicate); expect(add().disabled).toBe(true)
    kind('Masraf kalemi · Gider'); await finance().findByRole('option', { name: 'SENTETIK Kira' }); pick(T.financeTarget, itemId); pick(T.account, accountId('600')); fireEvent.click(add())
    kind('Cari ödeme · Cari'); expect(finance().queryByLabelText(T.financeTarget)).toBeNull(); pick(T.account, accountId('320')); fireEvent.click(add())
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2026-11-01' } }); fireEvent.click(submit())
    await waitFor(() => expect(writes).toHaveLength(1))
    const empty = { itemType: null, linePurpose: null, isExport: null, vatRateCode: null }
    expect(writes[0].rows).toEqual([{ purpose: 'treasury', mappingKey: 'cash', accountId: accountId('120'), ...empty, treasuryAccountId: cashId },
      { purpose: 'expense-item', mappingKey: 'expense', accountId: accountId('600'), ...empty, expenseItemId: itemId },
      { purpose: 'party-payment', mappingKey: 'party', accountId: accountId('320'), ...empty }])
  })
  it('offers the employee advance and both accounts of the weighing difference', async () => {
    const writes = serveFinance(workspace, {}); mount(); await screen.findByRole('group', { name: T.addFinance })
    kind('Çalışan avansı · Çalışan avansı'); pick(T.account, accountId('120')); fireEvent.click(add())
    kind('Kantar farkı · Kantar farkı stok'); pick(T.account, accountId('600')); fireEvent.click(add())
    kind('Kantar farkı · Kantar farkı karşı hesap'); pick(T.account, accountId('320')); fireEvent.click(add())
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2026-11-01' } }); fireEvent.click(submit())
    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0].rows.map(item => [item.purpose, item.mappingKey])).toEqual([['employee-advance', 'employee-advance'],
      ['weighing-difference', 'weighing-difference-stock'], ['weighing-difference', 'weighing-difference-counter']])
  })
  it('maps a stock role for one product group or for all of them', async () => {
    const familyId = 'f0741000-0000-4000-8000-000000000001'
    const writes = serveFinance(workspace, { '/inventory/references/product-families': () => json({ items: [{ familyId, code: 'SENTETIK', displayName: 'SENTETIK sac' }] }) })
    mount(); await screen.findByLabelText(T.effective)
    kind('Ürün stok hesabı · 150 Hammadde'); pick(T.account, accountId('120')); fireEvent.click(add())
    kind('Ürün stok hesabı · 150 Hammadde'); await finance().findByRole('option', { name: 'SENTETIK sac' }); pick(T.familyTarget, familyId); pick(T.account, accountId('320')); fireEvent.click(add())
    fireEvent.change(screen.getByLabelText(T.effective), { target: { value: '2026-11-01' } }); fireEvent.click(submit())
    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0].rows.filter(item => item.purpose === 'product-stock').map(item => [item.mappingKey, item.accountId, item.productFamilyId])).toEqual([['150', accountId('120'), undefined], ['150', accountId('320'), familyId]])
  })
  it('cannot add a cash row while the cash accounts cannot be read and keeps an existing one with its short reference', async () => {
    serveFinance(() => withActive([row({ purpose: 'treasury', mappingKey: 'cash', treasuryAccountId: cashId })]), { '/finance/cash-accounts': () => json({}, 403) })
    mount(); expect((await screen.findByRole('table', { name: T.invoiceRows })).textContent).toContain(T.treasuryRef('e0419000'))
    kind('Kasa ve banka · Kasa'); pick(T.account, accountId('120'))
    expect((await finance().findByRole('alert')).textContent).toBe(T.targetsUnavailable); expect(add().disabled).toBe(true)
  })
  it('refuses a workspace whose finance row is general, mixed or half named', async () => {
    const read = (patch: Record<string, unknown>) => decodePostingMappingWorkspace(withActive([{ ...row({ mappingKey: 'cash' }), purpose: 'treasury', treasuryAccountId: cashId, ...patch }]), state.company)
    expect(read({})).not.toBeNull()
    for (const patch of [{ treasuryAccountId: undefined }, { treasuryAccountId: null }, { itemType: 'Steel' }, { expenseItemId: itemId }, { costCenterDepartmentId: itemId },
      { purpose: 'sales-invoice', mappingKey: 'receivable' }, { purpose: 'party-payment', mappingKey: 'party' }, { mappingKey: 'party' }]) expect(read(patch)).toBeNull()
  })
})
