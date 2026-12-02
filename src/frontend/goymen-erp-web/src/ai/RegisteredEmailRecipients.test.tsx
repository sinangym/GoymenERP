import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { RegisteredEmailRecipients } from './RegisteredEmailRecipients'
import { fetchCounterparties } from '../cari/api'
import { fetchEmailRecipient } from './recordEmailApi'
import { RECORD_EMAIL_TEXT as T } from './recordEmailText'
import type { CounterpartyListItem } from '../cari/contract'

vi.mock('../cari/api', () => ({ fetchCounterparties: vi.fn() }))
vi.mock('./recordEmailApi', () => ({ fetchEmailRecipient: vi.fn() }))
vi.mock('../shell/useAuthBoundary', () => ({ useAuthBoundary: () => ({ capture: () => ({ actorId: 'synthetic' }), report: vi.fn() }) }))
afterEach(() => { cleanup(); vi.resetAllMocks() })
const companyId = 'aaaaaaaa-0000-4000-8000-000000000001'
const primary = { partyId: '11111111-1111-4111-8111-111111111111', accountId: '22222222-2222-4222-8222-222222222222', accountVersion: '1', address: 'first@example.invalid' }
const extra = { partyId: '33333333-3333-4333-8333-333333333333', accountId: '44444444-4444-4444-8444-444444444444', accountVersion: '9007199254740993', address: 'second@example.invalid' }
const row: CounterpartyListItem = { id: extra.partyId, code: 'SYNTHETIC', kind: 1, legalName: 'Synthetic recipient', tradeName: null, isActive: true, version: 1, companyAccounts: [] }

it('uses the existing authorized list and freezes actual registered account identity and version', async () => {
  vi.mocked(fetchCounterparties).mockResolvedValue({ type: 'ok-single', data: { items: [row], nextCursor: null, hasMore: true, totalCount: null, countScope: null } })
  vi.mocked(fetchEmailRecipient).mockResolvedValue({ type: 'ok', value: extra })
  const change = vi.fn(), user = userEvent.setup()
  render(<RegisteredEmailRecipients companyId={companyId} stamp="original" primary={primary} selected={[]} onChange={change} disabled={false} />)
  await user.click(screen.getByRole('button', { name: T.searchRecipients }))
  await user.click(await screen.findByRole('button', { name: T.addRecipient }))
  await waitFor(() => expect(change).toHaveBeenCalledWith([extra]))
  expect(fetchCounterparties).toHaveBeenCalledWith({ mode: 'single', companyId }, { q: '', partyState: 'active', accountState: 'active', pageSize: 25 })
  expect(fetchEmailRecipient).toHaveBeenCalledWith(companyId, extra.partyId)
  expect(screen.getByText(T.narrowRecipientSearch)).toBeTruthy()
})

it('does not attach a late result after record scope changes or preview freezes recipients', async () => {
  let finish!: (value: Awaited<ReturnType<typeof fetchCounterparties>>) => void
  vi.mocked(fetchCounterparties).mockImplementation(() => new Promise(resolve => { finish = resolve }))
  const change = vi.fn(), user = userEvent.setup()
  const props = { companyId, stamp: 'original', primary, selected: [], onChange: change, disabled: false }
  const view = render(<RegisteredEmailRecipients {...props} />)
  await user.click(screen.getByRole('button', { name: T.searchRecipients }))
  view.rerender(<RegisteredEmailRecipients {...props} disabled />)
  finish({ type: 'ok-single', data: { items: [row], nextCursor: null, hasMore: false, totalCount: null, countScope: null } })
  await waitFor(() => expect(screen.queryByRole('button', { name: T.addRecipient })).toBeNull())
  view.rerender(<RegisteredEmailRecipients {...props} stamp="different-record" />)
  expect(screen.queryByText(row.legalName)).toBeNull()
  expect(change).not.toHaveBeenCalled()
  expect(fetchEmailRecipient).not.toHaveBeenCalled()
})
