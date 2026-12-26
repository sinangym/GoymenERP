/** URT-D124: an edge trim's order page names the work and shows the widths, over SENTETIK fixtures. */
import { afterEach, expect, it, vi } from 'vitest'
import { screen, within } from '@testing-library/react'
import { ORDER, READER_CAPABILITIES, ROLL_1, installFetch, json, massBalance, order, renderAt } from './testHarness'

afterEach(() => vi.unstubAllGlobals())

it('names the edge trim and shows a roll nobody measured', async () => {
  const roll = (id: string, measuredWidthMm: string | null, differenceMm: string | null) => ({ outputId: id, parentRollId: ROLL_1,
    outputClass: 'GoodProduct', netKg: '4850', parentWidthMm: '1250', plannedWidthMm: '1230', measuredWidthMm, differenceMm })
  installFetch({ capabilities: READER_CAPABILITIES, respond: (url) => url.endsWith('/mass-balance') ? json(massBalance())
    : url.includes(`/manufacturing/orders/${ORDER}`) ? json(order({ operation: 'EdgeTrim', outputWidths: [
      roll('e0000000-0000-4000-8000-0000000000d1', '1230.5', '0.5'), roll('e0000000-0000-4000-8000-0000000000d2', null, null)] })) : undefined })
  renderAt(`/uretim/emir/${ORDER}`)

  const table = within(await screen.findByTestId('output-widths'))
  expect(screen.getByText('Kenar dilme')).toBeTruthy()
  expect(table.getByText('+0.5')).toBeTruthy()
  expect(table.getByText('Ölçülmedi')).toBeTruthy()
  expect(table.getByText('Fark yalnız gösterilir; en toleransı uygulanmaz.')).toBeTruthy()
})
