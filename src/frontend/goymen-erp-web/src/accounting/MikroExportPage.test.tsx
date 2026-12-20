/**
 * İP-17 K1c — Mikro aktarım screen through the real shell gate over SENTETIK fixtures: every read state, the queued row's
 * reason and completion link (shown only where the shell publishes the target), the return from the source (same
 * company, same journal, re-evaluated with its version), the user's own selection, the whole-package refusal and the new
 * selection. NOT real-API, real-SQL or browser acceptance.
 */

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE } from './capabilities'
import { COMPANY_A, COMPANY_B, READER_CAPABILITIES, installFetch, json, problem, renderAt, requestsFor } from './testHarness'
import { clearMikroPending } from './pendingMikroExportCommands'
import { decodeMikroRowDetail, decodeMikroRowDetailPage, refusedRowIndex } from './mikroExportContract'
import { MIKRO_REASON_LABEL, MIKRO_RESOLUTION_TEXT, MIKRO_TEXT } from './mikroExportText'
import { INTEGRATION_CODE_CAPABILITY } from '../cari/integrationCode'
import { CAPABILITY } from '../shell/capabilities'
import { RECEIPT_SOURCE_KIND } from './mikroExportContract'

const J1 = 'b1000000-0000-4000-8000-000000000001'
const J2 = 'b1000000-0000-4000-8000-000000000002'
const J3 = 'b1000000-0000-4000-8000-000000000003'
const QUEUED = 'b1000000-0000-4000-8000-0000000000aa'
const PARTY = 'b2000000-0000-4000-8000-000000000001'
const SOURCE = 'b3000000-0000-4000-8000-000000000001'
const ACCOUNT = 'b4000000-0000-4000-8000-000000000120'
const BATCH_SHA = 'ab'.repeat(32)

const READ = [ACCOUNTING_CAPABILITY.periodsList, ACCOUNTING_CAPABILITY.mikroExport]
const MANAGE = [...READ, ACCOUNTING_CAPABILITY.mikroExportManage]
const MANAGE_AND_CARI = [...MANAGE, INTEGRATION_CODE_CAPABILITY]

function row(journalId: string, status: string, overrides: Record<string, unknown> = {}) {
  return {
    journalId, sourceKind: 'sales-invoice', journalKind: 'Original', linkedJournalId: null, accountingDate: '2026-12-10', status,
    queueReason: status === 'Queued' ? 'counterparty_code_missing' : null, batchId: null, mikroVoucherNo: null, rejectionReason: null,
    version: '1', updatedAtUtc: '2026-12-10T09:00:00+00:00', ...overrides,
  }
}

function detail(journalId: string, status: string, overrides: Record<string, unknown> = {}, rowOverrides: Record<string, unknown> = {}) {
  const r = row(journalId, status, rowOverrides)
  return {
    row: r,
    resolution: status === 'Queued' ? 'counterparty-code' : null,
    source: { postingPurpose: 'invoice-source', sourceId: SOURCE, documentKind: 'sales-invoice', documentNo: `SENTETIK-${journalId.slice(-3)}`,
      sourceKind: null },
    partyVisible: true,
    party: status === 'Queued' ? { partyId: PARTY, role: 'sales' } : null,
    accountsVisible: true,
    accounts: status === 'Queued' ? [{ accountId: ACCOUNT, code: '120.01', name: 'SENTETIK alıcılar' }] : [],
    ...overrides,
  }
}

const page = (items: unknown[], nextOffset: number | null = null) => ({ items, nextOffset })

function batch(batchId: string, journals: string[]) {
  return {
    batchId, contractVersion: 'accounting-mikro-export-canonical.v1', canonicalSha256: BATCH_SHA, entryCount: journals.length,
    createdBy: 'b9000000-0000-4000-8000-000000000001', createdAtUtc: '2026-12-10T10:00:00+00:00',
    document: {
      contractVersion: 'accounting-mikro-export-canonical.v1', companyId: COMPANY_A, batchId,
      entries: journals.map(journalId => ({
        journalId, voucherKind: 'Original', linkedJournalId: null, sourceKind: 'sales-invoice', transactionDate: '2026-12-10',
        accountingDate: '2026-12-10', description: 'ERP sales-invoice SENTETIK', sourceDocumentNo: 'SENTETIK', functionalCurrencyId:
          'b5000000-0000-4000-8000-000000000001', documentCurrencyId: null, exchangeRate: null,
        lines: [{ lineNumber: 1, accountCode: '120.01', debit: '10', credit: '0', counterpartyMikroCode: 'SENTETIK-C', description: 'x' }],
      })),
    },
  }
}

function statusOf(url: string): string | null {
  return new URL(url, 'http://local').searchParams.get('status')
}

beforeEach(() => clearMikroPending())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('Mikro aktarım decoders', () => {
  it('accepts the exact wire shape and refuses an extra, a missing or a mistyped field', () => {
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued'))).not.toBeNull()
    expect(decodeMikroRowDetail({ ...detail(QUEUED, 'Queued'), extra: 1 })).toBeNull()
    const { accounts: _omitted, ...missing } = detail(QUEUED, 'Queued')
    expect(decodeMikroRowDetail(missing)).toBeNull()
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued', {}, { version: '01' }))).toBeNull()
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued', {}, { queueReason: null }))).toBeNull()
    expect(decodeMikroRowDetail(detail(J1, 'Ready', { resolution: 'none' }))).toBeNull()
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued', { partyVisible: false }))).toBeNull()
    expect(decodeMikroRowDetail({ ...detail(J1, 'Ready'), warnings: [] })).toBeNull()
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued', { resolution: 'account-plan', party: null },
      { queueReason: 'counterparty_role_undetermined' }))).not.toBeNull()
    expect(decodeMikroRowDetail(detail(QUEUED, 'Queued', {}, { queueReason: 'made_up' }))).toBeNull()
    expect(decodeMikroRowDetailPage(page([detail(J1, 'Ready')]), 'Queued')).toBeNull()
  })

  it('reads the refused row index from the field the server names', () => {
    expect(refusedRowIndex('rows[2].journalId')).toBe(2)
    expect(refusedRowIndex('expectedVersion')).toBeNull()
    expect(refusedRowIndex(null)).toBeNull()
  })
})

describe('Mikro aktarım screen', () => {
  it('stays closed and reads nothing while the capability is staged', async () => {
    const recorded = installFetch({ capabilities: READER_CAPABILITIES, respond: () => json(page([])) })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    expect((await screen.findAllByText(/bulunamadı/i)).length).toBeGreaterThan(0)
    expect(requestsFor(recorded, '/mikro-export')).toHaveLength(0)
  })

  it.each([
    [() => json(page([])), 'empty-no-data'],
    [() => problem(503), 'service-unavailable'],
    [() => json({ items: 'x', nextOffset: null }), 'malformed-response'],
    [() => problem(404), 'not-found'],
    [() => problem(409), 'conflict'],
  ] as const)('renders the %#th read answer as its own state', async (response, kind) => {
    installFetch({ capabilities: READ, respond: url => (url.includes('/row-details') ? response() : undefined) })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    await waitFor(() => expect(document.querySelector(`[data-state="${kind}"]`)).not.toBeNull())
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows a queued row with its reason, Cari, account and the completion link only for the Cari code editor', async () => {
    const respond = (url: string) => (url.includes('/row-details') && statusOf(url) === 'Queued' ? json(page([detail(QUEUED, 'Queued')])) : undefined)
    installFetch({ capabilities: MANAGE_AND_CARI, respond })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    const tableRow = await screen.findByText(MIKRO_REASON_LABEL.counterparty_code_missing)
    const tr = tableRow.closest('tr')!
    expect(within(tr).getByText(PARTY)).toBeTruthy()
    expect(within(tr).getByText(/120\.01/)).toBeTruthy()
    expect(within(tr).getByText(MIKRO_RESOLUTION_TEXT['counterparty-code'].owner)).toBeTruthy()
    expect(within(tr).getByRole('button', { name: MIKRO_TEXT.complete })).toBeTruthy()
    cleanup()

    // Without the Cari code control the action is not drawn; the reason why is.
    installFetch({ capabilities: MANAGE, respond })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    await screen.findByText(MIKRO_REASON_LABEL.counterparty_code_missing)
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.complete })).toBeNull()
    expect(screen.getByText(MIKRO_RESOLUTION_TEXT['counterparty-code'].noPath!)).toBeTruthy()
  })

  it.each([
    ['account_unmapped', 'account-plan'],
    ['counterparty_role_undetermined', 'account-plan'],
    ['counterparty_unresolved', 'none'],
    ['owner_undefined', 'owner-table'],
  ] as const)('draws no completion link for %s and says why', async (reason, resolution) => {
    const item = detail(QUEUED, 'Queued', { resolution, party: null }, { queueReason: reason })
    installFetch({ capabilities: MANAGE_AND_CARI, respond: url => (url.includes('/row-details') ? json(page([item])) : undefined) })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    await screen.findByText(MIKRO_REASON_LABEL[reason])
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.complete })).toBeNull()
    expect(screen.getByText(MIKRO_RESOLUTION_TEXT[resolution].noPath!)).toBeTruthy()
  })

  it('hides the Cari and the accounts the server leaves out and says which read is missing', async () => {
    const item = detail(QUEUED, 'Queued', { partyVisible: false, party: null, accountsVisible: false, accounts: [] })
    installFetch({ capabilities: MANAGE_AND_CARI, respond: url => (url.includes('/row-details') ? json(page([item])) : undefined) })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    expect(await screen.findByText(MIKRO_TEXT.partyHidden)).toBeTruthy()
    expect(screen.getByText(MIKRO_TEXT.accountsHidden)).toBeTruthy()
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.complete })).toBeNull()
  })

  it('goes to the Cari card and, coming back, re-evaluates the same journal of the same company with its version', async () => {
    let reevaluated = false
    const recorded = installFetch({
      capabilities: MANAGE_AND_CARI,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page(reevaluated ? [] : [detail(QUEUED, 'Queued')]))
        if (url.endsWith(`/rows/${QUEUED}/reevaluation`) && init?.method === 'POST') {
          reevaluated = true
          return json(row(QUEUED, 'Ready', { version: '2' }))
        }
        if (url.endsWith(`/rows/${QUEUED}`)) {
          return json(reevaluated ? detail(QUEUED, 'Ready', {}, { version: '2' }) : detail(QUEUED, 'Queued', {}, { version: '1' }))
        }
        return undefined
      },
    })
    const { router } = renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.complete }))
    await waitFor(() => expect(router.state.location.pathname).toBe(`/cari/${PARTY}`))

    await act(async () => {
      await router.navigate(-1)
    })
    const back = new URLSearchParams(router.state.location.search)
    expect([back.get('sekme'), back.get('fis'), back.get('sirket')]).toEqual(['kuyruk', QUEUED, COMPANY_A])
    // The return reads the journal; the re-evaluation is the user's click, never automatic (review B P3-3).
    const panel = await waitFor(() => {
      const element = document.querySelector('[data-return-status="Queued"]')
      expect(element).not.toBeNull()
      return element as HTMLElement
    })
    expect(requestsFor(recorded, `/rows/${QUEUED}/reevaluation`, 'POST')).toHaveLength(0)
    fireEvent.click(within(panel).getByRole('button', { name: MIKRO_TEXT.reevaluate }))
    expect(await screen.findByText(MIKRO_TEXT.returnReady)).toBeTruthy()
    const posts = requestsFor(recorded, `/rows/${QUEUED}/reevaluation`, 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0]!.body).toEqual({ expectedVersion: '1' })
    expect(posts[0]!.headers['Idempotency-Key']).toMatch(/^[0-9a-f-]{36}$/)
    expect(posts[0]!.headers['X-Company-Id']).toBe(COMPANY_A)
  })

  it('reaches a journal by id wherever it is in the list (no list position is needed)', async () => {
    const far = 'b1000000-0000-4000-8000-000000001001'
    const recorded = installFetch({
      capabilities: READ,
      respond: url => {
        if (url.includes('/row-details')) return json(page([detail(QUEUED, 'Queued')], 50))
        if (url.endsWith(`/rows/${far}`)) return json(detail(far, 'Queued', {}, { queueReason: 'account_unmapped' }))
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk&fis=${far}&sirket=${COMPANY_A}`)
    // Read only: the row is shown with its last evaluation and no write is sent.
    expect(await screen.findByText(MIKRO_TEXT.returnNoManage)).toBeTruthy()
    expect(requestsFor(recorded, `/rows/${far}`, 'GET')).toHaveLength(1)
    expect(recorded.filter(request => request.method === 'POST')).toHaveLength(0)
  })

  it('reads nothing for a return link that names no company (review B P3-3)', async () => {
    const recorded = installFetch({ capabilities: MANAGE, respond: url => (url.includes('/row-details') ? json(page([])) : undefined) })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk&fis=${QUEUED}`)
    expect(await screen.findByText(MIKRO_TEXT.returnNoCompany)).toBeTruthy()
    expect(requestsFor(recorded, `/rows/${QUEUED}`)).toHaveLength(0)
    expect(recorded.filter(request => request.method === 'POST')).toHaveLength(0)
  })

  it('refuses to act on a journal of another company without asking the server', async () => {
    const recorded = installFetch({ capabilities: MANAGE, respond: url => (url.includes('/row-details') ? json(page([])) : undefined) })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk&fis=${QUEUED}&sirket=${COMPANY_B}`)
    expect(await screen.findByText(MIKRO_TEXT.returnOtherCompany)).toBeTruthy()
    expect(requestsFor(recorded, `/rows/${QUEUED}`)).toHaveLength(0)
  })

  it('creates a package of exactly the selected Ready rows under one idempotency key', async () => {
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready'), detail(J2, 'Ready'), detail(J3, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          const body = JSON.parse(init.body as string) as { batchId: string }
          return json(batch(body.batchId, [J1, J2]), 201)
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-002') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.batchCreated(2))).toBeTruthy()
    const [post] = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect((post!.body as { rows: unknown[] }).rows).toEqual([{ journalId: J1, expectedVersion: '1' }, { journalId: J2, expectedVersion: '1' }])
    expect(post!.headers['Idempotency-Key']).toBeTruthy()
  })

  it('shows the row that lost its eligibility after the selection and asks for a new selection (no partial package)', async () => {
    let refused = false
    installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) {
          return json(page(refused ? [detail(J1, 'Ready'), detail(J2, 'Ready')] : [detail(J1, 'Ready'), detail(J2, 'Ready'), detail(J3, 'Ready')]))
        }
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          refused = true
          return problem(409, { code: 'mikro_export_row_not_ready', field: 'rows[2].journalId' })
        }
        if (url.endsWith(`/rows/${J3}`)) return json(detail(J3, 'Queued', {}, { queueReason: 'counterparty_code_missing', version: '2' }))
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    for (const label of ['SENTETIK-001', 'SENTETIK-002', 'SENTETIK-003']) {
      fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow(label) }))
    }
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.batchRefused)).toBeTruthy()
    const dropped = await waitFor(() => {
      const element = document.querySelector(`[data-dropped="${J3}"]`)
      expect(element).not.toBeNull()
      return element!
    })
    expect(dropped.textContent).toContain(MIKRO_REASON_LABEL.counterparty_code_missing)
    // The selection is cleared: a new one is required.
    await waitFor(() => expect(screen.getByText(MIKRO_TEXT.selectionCount(0))).toBeTruthy())
    expect((screen.getByRole('button', { name: MIKRO_TEXT.createBatch }) as HTMLButtonElement).disabled).toBe(true)
  })

  it('gives a dropped row its tab and its re-evaluation (review A P3-3)', async () => {
    let refused = false
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) {
          if (statusOf(url) === 'Queued') return json(page([detail(J2, 'Queued', {}, { version: '2' })]))
          return json(page(refused ? [detail(J1, 'Ready')] : [detail(J1, 'Ready'), detail(J2, 'Ready')]))
        }
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          refused = true
          return problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion', expectedVersion: '1', currentVersion: '2' })
        }
        if (url.endsWith(`/rows/${J1}/reevaluation`) && init?.method === 'POST') return json(row(J1, 'Queued', { version: '2' }))
        // J1 is still stored Ready but changed its version (the batch re-evaluation refused it); J2 left for the queue.
        if (url.endsWith(`/rows/${J1}`)) return json(detail(J1, 'Ready', {}, { version: '3' }))
        if (url.endsWith(`/rows/${J2}`)) return json(detail(J2, 'Queued', {}, { version: '2' }))
        return undefined
      },
    })
    const { router } = renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-002') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    const ready = await waitFor(() => {
      const element = document.querySelector(`[data-dropped="${J1}"]`)
      expect(element).not.toBeNull()
      return element as HTMLElement
    })
    const queued = document.querySelector(`[data-dropped="${J2}"]`) as HTMLElement
    // A dropped row still in this tab has no tab link but its re-evaluation; a queued one has both.
    expect(within(ready).queryByRole('button', { name: /sekmesine git/ })).toBeNull()
    expect(within(queued).getByRole('button', { name: MIKRO_TEXT.droppedGoToRow('SENTETIK-002', 'Kuyruk (eksik)') })).toBeTruthy()
    fireEvent.click(within(ready).getByRole('button', { name: MIKRO_TEXT.droppedReevaluateRow('SENTETIK-001') }))
    expect(await screen.findByText(MIKRO_TEXT.returnStillMissing)).toBeTruthy()
    const posts = requestsFor(recorded, `/rows/${J1}/reevaluation`, 'POST')
    expect(posts.map(post => post.body)).toEqual([{ expectedVersion: '3' }])
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.droppedGoToRow('SENTETIK-002', 'Kuyruk (eksik)') }))
    await waitFor(() => expect(new URLSearchParams(router.state.location.search).get('sekme')).toBe('kuyruk'))
    expect(await screen.findByText(MIKRO_REASON_LABEL.counterparty_code_missing)).toBeTruthy()
  })

  it('says that the dropped list may be incomplete when the selection is larger than the read-back bound (review A P3-3)', async () => {
    const ids = Array.from({ length: 51 }, (_, i) => `b1000000-0000-4000-8000-000000000${String(101 + i)}`)
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page(ids.map(id => detail(id, 'Ready'))))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          return problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion', expectedVersion: '1', currentVersion: '2' })
        }
        const id = ids.find(candidate => url.endsWith(`/rows/${candidate}`))
        return id === undefined ? undefined : json(detail(id, 'Ready'))
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-101') })
    for (const id of ids) fireEvent.click(screen.getByRole('checkbox', { name: MIKRO_TEXT.selectRow(`SENTETIK-${id.slice(-3)}`) }))
    expect(screen.getByText(MIKRO_TEXT.selectionCount(51))).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.droppedIncomplete(50, 51))).toBeTruthy()
    expect(recorded.filter(request => request.method === 'GET' && /\/rows\/b1/.test(request.url))).toHaveLength(50)
  })

  it('keeps a dropped row listed until its re-evaluation is applied (K1d review P3)', async () => {
    let refused = false
    let reevaluations = 0
    installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page(refused ? [] : [detail(J1, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          refused = true
          return problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion', expectedVersion: '1', currentVersion: '2' })
        }
        if (url.endsWith(`/rows/${J1}/reevaluation`) && init?.method === 'POST') {
          reevaluations++
          if (reevaluations === 1) return problem(403)
          if (reevaluations === 2) return problem(503)
          return json(row(J1, 'Queued', { version: '3' }))
        }
        if (url.endsWith(`/rows/${J1}`)) return json(detail(J1, 'Ready', {}, { version: '2' }))
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    const reevaluate = await screen.findByRole('button', { name: MIKRO_TEXT.droppedReevaluateRow('SENTETIK-001') })
    // Refused: the row stays with its re-evaluation.
    fireEvent.click(reevaluate)
    await waitFor(() => expect(reevaluations).toBe(1))
    await waitFor(() => expect((screen.getByRole('button', { name: MIKRO_TEXT.droppedReevaluateRow('SENTETIK-001') }) as HTMLButtonElement).disabled).toBe(false))
    expect(document.querySelector(`[data-dropped="${J1}"]`)).not.toBeNull()
    // Unknown: the row stays; the re-send is applied and only then the row leaves the list.
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.droppedReevaluateRow('SENTETIK-001') }))
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.resend }))
    expect(document.querySelector(`[data-dropped="${J1}"]`)).not.toBeNull()
    expect(await screen.findByText(MIKRO_TEXT.returnStillMissing)).toBeTruthy()
    await waitFor(() => expect(document.querySelector(`[data-dropped="${J1}"]`)).toBeNull())
    expect(reevaluations).toBe(3)
  })

  it.each([
    ['the refusal names no row and one selected journal cannot be read', 'expectedVersion', 1],
    ['the refusal names the row and that row cannot be read', 'rows[1].journalId', 0],
  ] as const)('says the dropped list may be incomplete with the real selection size when %s (K1d review P3)', async (_label, field, read) => {
    installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready'), detail(J2, 'Ready'), detail(J3, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          return field === 'expectedVersion'
            ? problem(409, { code: 'accounting_version_conflict', field, expectedVersion: '1', currentVersion: '2' })
            : problem(409, { code: 'mikro_export_row_not_ready', field })
        }
        if (url.endsWith(`/rows/${J2}`)) return problem(500)
        if (url.endsWith(`/rows/${J1}`)) return json(detail(J1, 'Ready'))
        if (url.endsWith(`/rows/${J3}`)) return problem(500)
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    for (const label of ['SENTETIK-001', 'SENTETIK-002']) {
      fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow(label) }))
    }
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.droppedIncomplete(read, 2))).toBeTruthy()
  })

  it('keeps the same key for an unknown outcome and re-sends exactly the same request', async () => {
    let calls = 0
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          calls++
          if (calls === 1) return problem(503)
          const body = JSON.parse(init.body as string) as { batchId: string }
          return json(batch(body.batchId, [J1]), 201, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.resend }))
    expect(await screen.findByText(new RegExp(MIKRO_TEXT.batchCreated(1)))).toBeTruthy()
    const posts = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts[1]!.body).toEqual(posts[0]!.body)
  })

  it('names the read permissions a 403 preparation step may lack', async () => {
    installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([]))
        if (url.includes('/rows/preparation') && init?.method === 'POST') return problem(403)
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.prepare }))
    expect(await screen.findByText(MIKRO_TEXT.prepareForbidden)).toBeTruthy()
  })

  it('shows a role-undetermined row in the queue with its reason and no completion link (Sinan karar 2)', async () => {
    const item = detail(QUEUED, 'Queued', { resolution: 'account-plan', party: null, accounts: [],
      source: { postingPurpose: 'finance-receipt', sourceId: SOURCE, documentKind: null, documentNo: null, sourceKind: null } },
    { queueReason: 'counterparty_role_undetermined', sourceKind: 'finance-receipt' })
    installFetch({ capabilities: MANAGE_AND_CARI, respond: url => (url.includes('/row-details') ? json(page([item])) : undefined) })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    const reason = await screen.findByText(MIKRO_REASON_LABEL.counterparty_role_undetermined)
    expect(reason.closest('td')!.getAttribute('data-reason')).toBe('counterparty_role_undetermined')
    expect(screen.getByText(MIKRO_RESOLUTION_TEXT['account-plan'].noPath!)).toBeTruthy()
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.complete })).toBeNull()
    expect(screen.getByRole('button', { name: MIKRO_TEXT.reevaluate })).toBeTruthy()
  })

  it('offers no write control to a reader', async () => {
    const recorded = installFetch({
      capabilities: READ,
      respond: url => (url.includes('/row-details') ? json(page(statusOf(url) === 'Queued' ? [detail(QUEUED, 'Queued')] : [detail(J1, 'Ready')])) : undefined),
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    await screen.findByText('SENTETIK-001')
    expect(screen.queryByRole('checkbox')).toBeNull()
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.prepare })).toBeNull()
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.createBatch })).toBeNull()
    fireEvent.click(screen.getByRole('tab', { name: 'Kuyruk (eksik)' }))
    await screen.findByText(MIKRO_REASON_LABEL.counterparty_code_missing)
    expect(screen.queryByRole('button', { name: MIKRO_TEXT.reevaluate })).toBeNull()
    expect(recorded.filter(request => request.method === 'POST')).toHaveLength(0)
  })

  it('opens a package of an InFile row from its server read', async () => {
    const batchId = 'b6000000-0000-4000-8000-000000000001'
    installFetch({
      capabilities: READ,
      respond: url => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'InFile', {}, { batchId, version: '2' })]))
        if (url.endsWith(`/batches/${batchId}`)) return json(batch(batchId, [J1]))
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=dosyada`)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.viewBatch }))
    expect(await screen.findByText(BATCH_SHA)).toBeTruthy()
  })

  it('keeps a selection made on a later page when a refresh drops that page and sends it in the package (review B P2-1)', async () => {
    const far = 'b1000000-0000-4000-8000-000000000051'
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) {
          const offset = new URL(url, 'http://local').searchParams.get('offset')
          return json(offset === '50' ? page([detail(far, 'Ready')]) : page([detail(J1, 'Ready')], 50))
        }
        if (url.includes('/rows/preparation') && init?.method === 'POST') {
          return json({ created: 0, ready: 0, queued: 0, reevaluated: 0, hasMore: false, nextAfterJournalId: null })
        }
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          const body = JSON.parse(init.body as string) as { batchId: string }
          return json(batch(body.batchId, [J1, far]), 201)
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.more }))
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-051') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.prepare }))
    await screen.findByText(new RegExp(MIKRO_TEXT.prepareDone))
    // The second page is gone from the list, the selection is not.
    await waitFor(() => expect(screen.queryByText('SENTETIK-051')).toBeNull())
    expect(screen.getByText(MIKRO_TEXT.selectionCount(2))).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.batchCreated(2))).toBeTruthy()
    const [post] = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect((post!.body as { rows: unknown[] }).rows).toEqual([{ journalId: J1, expectedVersion: '1' }, { journalId: far, expectedVersion: '1' }])
  })

  it('counts a selected journal that left Ready apart and lets it be taken out of the selection (review B P3-1)', async () => {
    let prepared = false
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page(prepared ? [detail(J2, 'Ready')] : [detail(J1, 'Ready'), detail(J2, 'Ready')]))
        if (url.includes('/rows/preparation') && init?.method === 'POST') {
          prepared = true
          return json({ created: 0, ready: 0, queued: 1, reevaluated: 1, hasMore: false, nextAfterJournalId: null })
        }
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          const body = JSON.parse(init.body as string) as { batchId: string }
          return json(batch(body.batchId, [J2]), 201)
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-002') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.prepare }))
    await screen.findByText(new RegExp(MIKRO_TEXT.prepareDone))
    // J1 is no longer in the Ready list: it stays counted, apart, and is named with a visible way out of the selection.
    const hidden = await screen.findByRole('list', { name: MIKRO_TEXT.hiddenSelection })
    expect(screen.getByText(MIKRO_TEXT.selectionCount(2))).toBeTruthy()
    expect(screen.getByText(MIKRO_TEXT.hiddenSelectionCount(1))).toBeTruthy()
    expect(within(hidden).getByText(new RegExp(MIKRO_TEXT.hiddenSelectedRow('SENTETIK-001').replace(/[()]/g, '\\$&')))).toBeTruthy()
    fireEvent.click(within(hidden).getByRole('button', { name: MIKRO_TEXT.unselectRow('SENTETIK-001') }))
    expect(await screen.findByText(MIKRO_TEXT.selectionCount(1))).toBeTruthy()
    expect(screen.queryByRole('list', { name: MIKRO_TEXT.hiddenSelection })).toBeNull()
    expect(screen.queryByText(MIKRO_TEXT.hiddenSelectionCount(1))).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.batchCreated(1))).toBeTruthy()
    const [post] = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect((post!.body as { rows: unknown[] }).rows).toEqual([{ journalId: J2, expectedVersion: '1' }])
  })

  it('reads the journal again from the return panel after an unknown re-evaluation and re-sends with the same key (review B P3-3)', async () => {
    let posts = 0
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([]))
        if (url.endsWith(`/rows/${QUEUED}/reevaluation`) && init?.method === 'POST') {
          posts++
          return posts === 1 ? problem(503) : json(row(QUEUED, 'Ready', { version: '2' }))
        }
        if (url.endsWith(`/rows/${QUEUED}`)) return json(detail(QUEUED, 'Queued', {}, { version: '1' }))
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk&fis=${QUEUED}&sirket=${COMPANY_A}`)
    const panel = () => document.querySelector('[data-return-journal]') as HTMLElement
    await waitFor(() => expect(document.querySelector('[data-return-status="Queued"]')).not.toBeNull())
    fireEvent.click(within(panel()).getByRole('button', { name: MIKRO_TEXT.reevaluate }))
    expect(await within(panel()).findByText(MIKRO_TEXT.returnUnknown)).toBeTruthy()
    // The button says what it does: it reads the journal again (it sends nothing).
    expect(within(panel()).queryByRole('button', { name: MIKRO_TEXT.resend })).toBeNull()
    const reads = requestsFor(recorded, `/rows/${QUEUED}`, 'GET').length
    fireEvent.click(within(panel()).getByRole('button', { name: MIKRO_TEXT.returnReread }))
    await waitFor(() => expect(requestsFor(recorded, `/rows/${QUEUED}`, 'GET')).toHaveLength(reads + 1))
    expect(requestsFor(recorded, `/rows/${QUEUED}/reevaluation`, 'POST')).toHaveLength(1)
    fireEvent.click(await within(panel()).findByRole('button', { name: MIKRO_TEXT.reevaluate }))
    expect(await screen.findByText(MIKRO_TEXT.returnReady)).toBeTruthy()
    const sent = requestsFor(recorded, `/rows/${QUEUED}/reevaluation`, 'POST')
    expect(sent).toHaveLength(2)
    expect(sent[1]!.headers['Idempotency-Key']).toBe(sent[0]!.headers['Idempotency-Key'])
    expect(sent.map(post => post.body)).toEqual([{ expectedVersion: '1' }, { expectedVersion: '1' }])
  })

  it('drops a later page answered after a tab switch instead of writing it into the new tab (review B P2-2)', async () => {
    let release: (() => void) | null = null
    installFetch({
      capabilities: READ,
      respond: url => {
        if (!url.includes('/row-details')) return undefined
        const query = new URL(url, 'http://local').searchParams
        if (query.get('status') === 'Ready' && query.get('offset') === '50') {
          return new Promise<Response>(resolve => { release = () => resolve(json(page([detail(J2, 'Ready')]))) })
        }
        return json(query.get('status') === 'Queued' ? page([detail(QUEUED, 'Queued')]) : page([detail(J1, 'Ready')], 50))
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.more }))
    fireEvent.click(screen.getByRole('tab', { name: 'Kuyruk (eksik)' }))
    await screen.findByText(MIKRO_REASON_LABEL.counterparty_code_missing)
    await waitFor(() => expect(release).not.toBeNull())
    await act(async () => { release!() })
    expect(screen.queryByText('SENTETIK-002')).toBeNull()
    expect(document.querySelector(`[data-journal="${J2}"]`)).toBeNull()
  })

  it('re-sends an unknown row re-evaluation with the same key and the frozen version (review B P3-1)', async () => {
    let calls = 0
    let version = '1'
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(QUEUED, 'Queued', {}, { version })]))
        if (url.endsWith(`/rows/${QUEUED}/reevaluation`) && init?.method === 'POST') {
          calls++
          if (calls === 1) {
            version = '2'
            return problem(503)
          }
          return json(row(QUEUED, 'Queued', { version: '2' }))
        }
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.reevaluate }))
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.resend }))
    await screen.findByText(MIKRO_TEXT.returnStillMissing)
    const posts = requestsFor(recorded, `/rows/${QUEUED}/reevaluation`, 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts.map(post => post.body)).toEqual([{ expectedVersion: '1' }, { expectedVersion: '1' }])
  })

  it('offers the re-send again after a remount while a package request is unknown (review B P3-2)', async () => {
    let calls = 0
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          calls++
          if (calls === 1) return problem(503)
          const body = JSON.parse(init.body as string) as { batchId: string }
          return json(batch(body.batchId, [J1]), 201, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })
        }
        return undefined
      },
    })
    const { router } = renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    await screen.findByRole('button', { name: MIKRO_TEXT.resend })
    await act(async () => { await router.navigate('/muhasebe/baska') })
    await act(async () => { await router.navigate(ACCOUNTING_ROUTE.mikroExport) })
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.resend }))
    expect(await screen.findByText(new RegExp(MIKRO_TEXT.batchCreated(1)))).toBeTruthy()
    const posts = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
    expect(posts[1]!.body).toEqual(posts[0]!.body)
  })

  it('finds the dropped rows by reading each selected journal when the refusal names no row (review B P3-4)', async () => {
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready'), detail(J2, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          return problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion', expectedVersion: '1', currentVersion: '2' })
        }
        if (url.endsWith(`/rows/${J1}`)) return json(detail(J1, 'Ready'))
        if (url.endsWith(`/rows/${J2}`)) return json(detail(J2, 'Ready', {}, { version: '3' }))
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-002') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    await waitFor(() => expect(document.querySelector(`[data-dropped="${J2}"]`)).not.toBeNull())
    expect(document.querySelector(`[data-dropped="${J1}"]`)).toBeNull()
    expect(requestsFor(recorded, `/rows/${J1}`, 'GET')).toHaveLength(1)
    expect(requestsFor(recorded, `/rows/${J2}`, 'GET')).toHaveLength(1)
    expect(screen.getByText(MIKRO_TEXT.selectionCount(0))).toBeTruthy()
  })

  it('sends nothing more after the screen closes while a package answer is still outstanding (review A P3-3)', async () => {
    let release: ((response: Response) => void) | null = null
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          return new Promise<Response>(resolve => { release = resolve })
        }
        if (url.includes('/rows/')) return json(detail(J1, 'Queued'))
        return undefined
      },
    })
    const { router } = renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    await waitFor(() => expect(release).not.toBeNull())
    await act(async () => { await router.navigate('/muhasebe/baska') })
    const before = recorded.length
    await act(async () => { release!(problem(409, { code: 'accounting_version_conflict', field: 'expectedVersion' })) })
    // The closed screen reads no row with its old company header after the answer.
    expect(recorded.slice(before).filter(request => request.url.includes('/mikro-export/'))).toHaveLength(0)
  })

  it('reports a 401 read to the auth boundary and shows no rows (review A P3-5)', async () => {
    installFetch({ capabilities: READ, respond: url => (url.includes('/row-details') ? problem(401) : undefined) })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    expect(await screen.findByText(/Oturum|giriş/i)).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('shows the 403 text when a re-evaluation is refused (review A P3-5)', async () => {
    installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(QUEUED, 'Queued')]))
        if (url.endsWith(`/rows/${QUEUED}/reevaluation`) && init?.method === 'POST') return problem(403)
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.reevaluate }))
    expect(await screen.findByText(MIKRO_TEXT.forbidden)).toBeTruthy()
  })

  it('shows the offline state when the read cannot leave the device (review A P3-5)', async () => {
    installFetch({ capabilities: READ, respond: url => {
      if (url.includes('/row-details')) throw new TypeError('offline')
      return undefined
    } })
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false)
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    await waitFor(() => expect(document.querySelector('[data-state="offline"]')).not.toBeNull())
  })

  it('refuses a package answer that belongs to another company (review A P3-5)', async () => {
    const batchId = 'b6000000-0000-4000-8000-000000000002'
    const foreign = batch(batchId, [J1])
    installFetch({
      capabilities: READ,
      respond: url => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'InFile', {}, { batchId, version: '2' })]))
        if (url.endsWith(`/batches/${batchId}`)) return json({ ...foreign, document: { ...foreign.document, companyId: COMPANY_B } })
        return undefined
      },
    })
    renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=dosyada`)
    fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.viewBatch }))
    await waitFor(() => expect(document.querySelector('[data-state="malformed-response"]')).not.toBeNull())
    expect(screen.queryByText(BATCH_SHA)).toBeNull()
  })

  it('treats a success whose replay headers disagree as unknown and keeps the key (review A P3-5)', async () => {
    let calls = 0
    const recorded = installFetch({
      capabilities: MANAGE,
      respond: (url, init) => {
        if (url.includes('/row-details')) return json(page([detail(J1, 'Ready')]))
        if (url.endsWith('/mikro-export/batches') && init?.method === 'POST') {
          calls++
          const body = JSON.parse(init.body as string) as { batchId: string }
          return calls === 1
            ? json(batch(body.batchId, [J1]), 201, { 'Idempotency-Replayed': 'true' })
            : json(batch(body.batchId, [J1]), 201, { 'Idempotency-Replayed': 'true', 'Idempotency-Original-Correlation-Id': 'c-1' })
        }
        return undefined
      },
    })
    renderAt(ACCOUNTING_ROUTE.mikroExport)
    fireEvent.click(await screen.findByRole('checkbox', { name: MIKRO_TEXT.selectRow('SENTETIK-001') }))
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.createBatch }))
    expect(await screen.findByText(MIKRO_TEXT.unknown)).toBeTruthy()
    expect(screen.queryByText(new RegExp(MIKRO_TEXT.batchCreated(1)))).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: MIKRO_TEXT.resend }))
    expect(await screen.findByText(new RegExp(MIKRO_TEXT.batchCreated(1)))).toBeTruthy()
    const posts = requestsFor(recorded, '/mikro-export/batches', 'POST')
    expect(posts[1]!.headers['Idempotency-Key']).toBe(posts[0]!.headers['Idempotency-Key'])
  })

  describe('Kaynak belgeyi aç (İP-17 K1d, Sinan S7)', () => {
    const unresolved = (sourceKind: string | null, reason = 'counterparty_unresolved') => detail(QUEUED, 'Queued', {
      resolution: 'none', party: null, accounts: [],
      source: { postingPurpose: 'finance-receipt', sourceId: SOURCE, documentKind: null, documentNo: null, sourceKind },
    }, { queueReason: reason, sourceKind: 'finance-receipt' })
    const serve = (item: unknown) => (url: string) => (url.includes('/row-details') ? json(page([item])) : undefined)

    it('opens the source receipt with the receipt detail capability and writes the way back first', async () => {
      installFetch({ capabilities: [...MANAGE, CAPABILITY.financeReceiptsDetail], respond: serve(unresolved(RECEIPT_SOURCE_KIND)) })
      const { router } = renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
      fireEvent.click(await screen.findByRole('button', { name: MIKRO_TEXT.openSource }))
      await waitFor(() => expect(router.state.location.pathname).toBe(`/finans/tahsilatlar/${SOURCE}`))
      await act(async () => { await router.navigate(-1) })
      const back = new URLSearchParams(router.state.location.search)
      expect([back.get('sekme'), back.get('fis'), back.get('sirket')]).toEqual(['kuyruk', QUEUED, COMPANY_A])
    })

    it('draws no "no authorized path" text in the row of the source link (K1d review P3)', async () => {
      installFetch({ capabilities: [...MANAGE, CAPABILITY.financeReceiptsDetail], respond: serve(unresolved(RECEIPT_SOURCE_KIND)) })
      renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
      await screen.findByRole('button', { name: MIKRO_TEXT.openSource })
      const tr = document.querySelector(`tr[data-journal="${QUEUED}"]`) as HTMLElement
      expect(tr.textContent).not.toContain('Yetkili bir düzeltme yolu yok')
      expect(within(tr).queryByText(MIKRO_RESOLUTION_TEXT.none.owner)).toBeNull()
      expect(within(tr).queryByText(MIKRO_RESOLUTION_TEXT.none.noPath!)).toBeNull()
      expect(within(tr).getByText(MIKRO_TEXT.sourceOwner)).toBeTruthy()
    })

    it('keeps the "no authorized path" texts where no source link is drawn', async () => {
      installFetch({ capabilities: MANAGE, respond: serve(unresolved(RECEIPT_SOURCE_KIND)) })
      renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
      await screen.findByText(MIKRO_TEXT.sourceNoPermission)
      expect(screen.getByText(MIKRO_RESOLUTION_TEXT.none.owner)).toBeTruthy()
      expect(screen.getByText(MIKRO_RESOLUTION_TEXT.none.noPath!)).toBeTruthy()
      expect(screen.queryByText(MIKRO_TEXT.sourceOwner)).toBeNull()
    })

    it('says why without the receipt detail capability', async () => {
      installFetch({ capabilities: MANAGE, respond: serve(unresolved(RECEIPT_SOURCE_KIND)) })
      renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
      expect(await screen.findByText(MIKRO_TEXT.sourceNoPermission)).toBeTruthy()
      expect(screen.queryByRole('button', { name: MIKRO_TEXT.openSource })).toBeNull()
    })

    it.each([
      ['a Cari-less kind', 'finance.expense-payment.recorded.v1', 'counterparty_unresolved'],
      ['a kind the package names none', null, 'counterparty_unresolved'],
      ['a role-undetermined row', RECEIPT_SOURCE_KIND, 'counterparty_role_undetermined'],
    ] as const)('draws no source link for %s', async (_label, kind, reason) => {
      installFetch({ capabilities: [...MANAGE, CAPABILITY.financeReceiptsDetail], respond: serve(unresolved(kind, reason)) })
      renderAt(`${ACCOUNTING_ROUTE.mikroExport}?sekme=kuyruk`)
      await screen.findByText(MIKRO_REASON_LABEL[reason])
      expect(screen.queryByRole('button', { name: MIKRO_TEXT.openSource })).toBeNull()
      expect(screen.queryByText(MIKRO_TEXT.sourceNoPermission)).toBeNull()
    })

    it('refuses a detail without the sourceKind field', () => {
      const item = unresolved(null)
      const { sourceKind: _kind, ...withoutKind } = item.source
      expect(decodeMikroRowDetail({ ...item, source: withoutKind })).toBeNull()
    })
  })
})
