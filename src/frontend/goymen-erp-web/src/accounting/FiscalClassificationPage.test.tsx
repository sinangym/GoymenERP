import { cleanup, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ACCOUNTING_CAPABILITY, ACCOUNTING_ROUTE } from './capabilities'
import { COMPANY_A, installFetch, json, renderAt, requestsFor } from './testHarness'

afterEach(() => { cleanup(); vi.unstubAllGlobals() })
describe('narrow accounting classification route', () => {
  it('opens for Manage alone without reading the general queue, mapping workspace or journals', async () => {
    const recorded = installFetch({ capabilities: [ACCOUNTING_CAPABILITY.fiscalClassificationsManage], respond: url =>
      url.includes('/accounting/fiscal-classifications/workspace') ? json({ companyId: COMPANY_A, lines: [], nextOffset: null }) : undefined })
    const view = renderAt(ACCOUNTING_ROUTE.fiscalClassifications)
    expect(await screen.findByRole('heading', { name: 'Mali sınıflandırma', level: 1 })).not.toBeNull()
    expect(await screen.findByText('Sınıflandırılabilir bekleyen alış satırı yok.')).not.toBeNull()
    expect(screen.getByText(/Fişi Mikro'da oluşan ya da sahibi belirlenmemiş faturalar/)).not.toBeNull()
    expect(requestsFor(recorded, '/accounting/fiscal-classifications/workspace', 'GET')).toHaveLength(1)
    expect(requestsFor(recorded, '/accounting/posting-queues')).toHaveLength(0)
    expect(requestsFor(recorded, '/accounting/posting-account-mappings')).toHaveLength(0)
    expect(requestsFor(recorded, '/accounting/journals')).toHaveLength(0)
    view.view.unmount(); view.queryClient.clear()
  })
  it('does not mount the writer for general queue-read capability alone', async () => {
    const recorded = installFetch({ capabilities: [ACCOUNTING_CAPABILITY.postingQueues] })
    const view = renderAt(ACCOUNTING_ROUTE.fiscalClassifications)
    expect((await screen.findByRole('alert')).getAttribute('data-state')).toBe('not-found')
    expect(requestsFor(recorded, '/accounting/fiscal-classifications')).toHaveLength(0)
    view.view.unmount(); view.queryClient.clear()
  })
})
