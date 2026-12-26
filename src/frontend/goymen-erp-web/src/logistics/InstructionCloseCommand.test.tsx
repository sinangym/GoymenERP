/**
 * SAT-D539: closing the unshipped remainder of a partly shipped instruction.
 */
import { afterEach, describe, expect, it, vi } from 'vitest'
import { cleanup, screen, } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import {
  INSTRUCTION_CLOSE_TEXT as T,
  
  
  
} from './logisticsText'
import { resetPendingInstructionAttempts } from './pendingInstructionAttempts'
import {
  
  INSTRUCTION,
  LINE,
  installFetch,
  instructionDetail,
  instructionLine,
  json,
  mutation,
  renderLogisticsApp,
  weighingRecord,
} from './testHarness'

afterEach(() => {
  cleanup()
  resetPendingInstructionAttempts()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

const path = `/lojistik/yukleme-talimatlari/${INSTRUCTION}`
const REASON = 'Müşteri kalanı istemedi'
const share = (shareId: string, kind: string, quantity: string) => ({ shareId, lineId: LINE, kind, quantity,
  measurement: kind === 'Loaded' ? 'Measured' : null, sourceShipmentId: null, recordedAtUtc: '2026-09-19T09:10:00Z', recordedBy: 'SENTETIK-operator' })
const shares = [share('00000000-0000-4000-8000-000000000071', 'Loaded', '4.5'), share('00000000-0000-4000-8000-000000000072', 'Shipped', '2')]
const line = instructionLine({ loaded: '4.5', remainingToLoad: '0', shipped: '2', loadedNotShipped: '2.5', shippedNotDelivered: '2' })
const open = () => instructionDetail({ status: 'Issued', version: '5' }, [line], shares, weighingRecord())
const closed = () => instructionDetail({ status: 'Issued', version: '6', closedBy: 'SENTETIK-operator',
  closedAtUtc: '2026-09-19T10:00:00Z', closeReason: REASON }, [line], shares, weighingRecord())

describe('SAT-D539 closing the unshipped remainder', () => {
  it('requires a reason, sends it with the version, and the re-read shows who closed it and offers no further close', async () => {
    let reads = 0
    const harness = installFetch({
      onDetail: () => json(++reads === 1 ? open() : closed()),
      onCloseRemainder: () => json(mutation(closed())),
    })
    renderLogisticsApp(path)
    await userEvent.click(await screen.findByTestId('logistics-instruction-close-open'))
    await userEvent.click(screen.getByTestId('logistics-instruction-close-confirm'))
    await screen.findByText(T.reasonRequired)
    expect(harness.logisticsCalls().filter((call) => call.method === 'POST')).toHaveLength(0)

    await userEvent.type(screen.getByLabelText(T.reasonLabel), REASON)
    await userEvent.click(screen.getByTestId('logistics-instruction-close-confirm'))
    await screen.findByTestId('logistics-instruction-closed')

    const posts = harness.logisticsCalls().filter((call) => call.method === 'POST')
    expect(posts).toHaveLength(1)
    expect(posts[0].url).toBe(`/api/v1/logistics/loading-instructions/${INSTRUCTION}/close-remainder`)
    expect(JSON.parse(posts[0].body ?? '{}')).toEqual({ expectedVersion: '5', reason: REASON })
    expect(screen.getByTestId('logistics-instruction-close-reason').textContent).toBe(REASON)
    expect(screen.queryByTestId('logistics-instruction-close-open')).toBeNull()
  })
})
