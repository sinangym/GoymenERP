import { act, cleanup, render, screen } from '@testing-library/react'
import { afterEach, expect, it, vi } from 'vitest'
import { CompanySetupStatusPanel } from './CompanySetupStatusPanel'
import { decodeSetupStatus } from './companySetupContract'
import { readSetupStatus } from './companySetupApi'
import { COMPANY_SETUP_TEXT as T } from './companySetupText'
const boundary = vi.hoisted(() => ({ capture: vi.fn(() => ({})), report: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => boundary }))
vi.mock('./companySetupApi', () => ({ readSetupStatus: vi.fn() }))
const id = 'aaaaaaaa-0000-0000-0000-000000000001'
const value = { pageIndex: 0, hasMore: false, host: { productRuntimeEnabled: false, outboxDispatcherEnabled: null, accountingAdmissionEnabled: true },
  items: [{ companyId: id, code: 'SENTETIK', legalName: 'SENTETIK company', lifecycleState: 'Active', version: '9007199254740993', calendarYear: 2026, holidayCalendar: 'ContextUnavailable' }] }
afterEach(() => { cleanup(); vi.clearAllMocks() })
it('decodes lossless owner versions and preserves unknown versus disabled', () => {
  expect(decodeSetupStatus(value)?.items[0]?.version).toBe('9007199254740993')
  expect(decodeSetupStatus({ ...value, secret: 'unexpected' })).toBeNull()
  expect(decodeSetupStatus({ ...value, items: [{ ...value.items[0], holidayCalendar: 'Ready' }] })).toBeNull()
})
it('shows host flags separately and states the actual absent company context', async () => {
  vi.mocked(readSetupStatus).mockResolvedValue({ kind: 'ready', data: decodeSetupStatus(value)! })
  render(<CompanySetupStatusPanel />)
  expect(await screen.findByText(T.calendarContext, { exact: false })).toBeTruthy()
  expect(screen.getByText(T.disabled)).toBeTruthy()
  expect(screen.getByText(T.unknown)).toBeTruthy()
  expect(screen.getByText(T.statusScope)).toBeTruthy()
})
it('does not release an aborted old company observation', async () => {
  let release!: (data: Awaited<ReturnType<typeof readSetupStatus>>) => void
  vi.mocked(readSetupStatus).mockImplementationOnce(() => new Promise(resolve => { release = resolve }))
    .mockResolvedValue({ kind: 'forbidden' })
  const mounted = render(<CompanySetupStatusPanel companyId={id} />)
  mounted.rerender(<CompanySetupStatusPanel companyId="bbbbbbbb-0000-0000-0000-000000000002" />)
  await act(async () => { release({ kind: 'ready', data: decodeSetupStatus(value)! }) })
  expect(screen.queryByText('SENTETIK — SENTETIK company')).toBeNull()
  expect(boundary.report).toHaveBeenCalledWith(403, {})
})

it('clears a previously loaded company observation immediately when the company changes', async () => {
  vi.mocked(readSetupStatus).mockResolvedValueOnce({ kind: 'ready', data: decodeSetupStatus(value)! })
    .mockImplementationOnce(() => new Promise(() => {}))
  const mounted = render(<CompanySetupStatusPanel companyId={id} />)
  expect(await screen.findByText('SENTETIK — SENTETIK company')).toBeTruthy()
  mounted.rerender(<CompanySetupStatusPanel companyId="bbbbbbbb-0000-0000-0000-000000000002" />)
  expect(screen.queryByText('SENTETIK — SENTETIK company')).toBeNull()
})
