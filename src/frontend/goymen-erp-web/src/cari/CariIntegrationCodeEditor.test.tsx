import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { cleanup, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { CariIntegrationCodeEditor } from './CariIntegrationCodeEditor'
import {
  INTEGRATION_CODE_TEXT as T,
  PURCHASE_INTEGRATION_CODE_TEXT as P,
  checkIntegrationCode,
  type IntegrationCodeField,
} from './integrationCode'
import { ShellDispatchContext } from '../shell/shellContext'
import {
  COUNTERPARTY_CONTRACT_HEADER,
  COUNTERPARTY_CONTRACT_VERSION,
  beginContractRead,
  recordContractRead,
  resetContractReadiness,
} from './clientContract'

const authBoundary = vi.hoisted(() => {
  const snapshot = { actorId: 'actor-a', namespace: 'ns-test' }
  return { snapshot, capture: vi.fn(() => snapshot), report: vi.fn() }
})

vi.mock('../shell/useAuthBoundary', () => ({
  useAuthBoundary: () => ({ capture: authBoundary.capture, report: authBoundary.report }),
}))

const PARTY = '11111111-1111-1111-1111-111111111111'
const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const CONTRACT = { origin: '/api/v1', namespace: 'ns-test' }

interface Call {
  readonly method: string
  readonly url: string
  readonly headers: Record<string, string>
  readonly body: unknown
}

const ack = { [COUNTERPARTY_CONTRACT_HEADER]: COUNTERPARTY_CONTRACT_VERSION }
const problem = (status: number, code: string, replayed = false) =>
  new Response(JSON.stringify({ code }), {
    status,
    headers: { 'Content-Type': 'application/problem+json', ...ack, ...(replayed ? { 'Idempotency-Replayed': 'true' } : {}) },
  })
const noContent = () => new Response(null, { status: 204, headers: ack })

function install(handler: (call: Call) => Response | Promise<Response>) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const call: Call = {
        method: init?.method ?? 'GET',
        url: typeof input === 'string' ? input : input.toString(),
        headers: (init?.headers as Record<string, string> | undefined) ?? {},
        body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
      }
      calls.push(call)
      return handler(call)
    }),
  )
  return calls
}

/** Plays the card: `onChanged` re-reads it, which here moves the version and adopts what the server stored. */
function Card({
  initial,
  onRead,
  field,
}: {
  readonly initial: string | null
  readonly onRead: () => { version: string; code: string | null }
  readonly field?: IntegrationCodeField
}) {
  const [state, setState] = useState({ version: '3', code: initial })
  return (
    <ShellDispatchContext.Provider value={() => undefined}>
      <span data-testid="stored">{state.code ?? 'none'}</span>
      <CariIntegrationCodeEditor
        partyId={PARTY}
        companyId={COMPANY}
        accountVersion={state.version}
        stored={state.code}
        contractContext={CONTRACT}
        onChanged={() => setState(onRead())}
        field={field}
      />
    </ShellDispatchContext.Provider>
  )
}

const puts = (calls: readonly Call[]) => calls.filter((call) => call.method === 'PUT')
const input = () => screen.getByLabelText(T.inputLabel) as HTMLInputElement
const saveButton = () => screen.getByRole('button', { name: T.save }) as HTMLButtonElement

beforeEach(() => {
  authBoundary.report.mockClear()
  vi.stubGlobal('navigator', { onLine: true })
  resetContractReadiness()
  beginContractRead(CONTRACT)
  recordContractRead(CONTRACT, { status: 200, bodyValidated: true, ack: COUNTERPARTY_CONTRACT_VERSION })
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
  resetContractReadiness()
})

describe('KIM-D72 integration code value rule', () => {
  it('trims, clears a blank value and refuses too long or invisible characters as the server does', () => {
    expect(checkIntegrationCode('  120.01.001  ')).toEqual({ ok: true, value: '120.01.001' })
    expect(checkIntegrationCode('   ')).toEqual({ ok: true, value: null })
    expect(checkIntegrationCode('A'.repeat(128))).toEqual({ ok: true, value: 'A'.repeat(128) })
    expect(checkIntegrationCode('A'.repeat(129))).toEqual({ ok: false, reason: 'too-long' })
    expect(checkIntegrationCode('120\t01')).toEqual({ ok: false, reason: 'control-character' })
    expect(checkIntegrationCode('120\u008501')).toEqual({ ok: false, reason: 'control-character' })
  })
})

describe('KIM-D72 Mikro code editor on the Cari card', () => {
  it('sends the trimmed code with the account version and one key, then re-reads the card', async () => {
    let stored: string | null = null
    const calls = install((call) => {
      stored = (call.body as { integrationCode: string | null }).integrationCode
      return noContent()
    })
    render(<Card initial={null} onRead={() => ({ version: '4', code: stored })} />)
    expect(input().value).toBe('')
    expect(saveButton().disabled).toBe(true)

    const user = userEvent.setup()
    await user.type(input(), '  120.01.001 ')
    await user.click(saveButton())

    expect(await screen.findByText(T.saved)).toBeTruthy()
    const [put] = puts(calls)
    expect(put.url).toBe(`/api/v1/counterparties/${PARTY}/integration-code`)
    expect(put.body).toEqual({ integrationCode: '120.01.001', expectedVersion: '3' })
    expect(put.headers['Idempotency-Key']).toMatch(/^[0-9a-f]{32}$/)
    expect(put.headers['X-Company-Id']).toBe(COMPANY)
    expect(put.headers[COUNTERPARTY_CONTRACT_HEADER]).toBe(COUNTERPARTY_CONTRACT_VERSION)
    await waitFor(() => expect(screen.getByTestId('stored').textContent).toBe('120.01.001'))
    expect(input().value).toBe('120.01.001')
    expect(saveButton().disabled).toBe(true)
  })

  it('clears the stored code with an explicit null', async () => {
    const calls = install(() => noContent())
    render(<Card initial="120.01.001" onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.clear(input())
    await user.click(saveButton())
    expect(await screen.findByText(T.cleared)).toBeTruthy()
    expect(puts(calls)[0].body).toEqual({ integrationCode: null, expectedVersion: '3' })
  })

  it('refuses a too long code or a tab locally and sends nothing', async () => {
    const calls = install(() => noContent())
    render(<Card initial={null} onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.click(input())
    await user.paste('A'.repeat(129))
    await user.click(saveButton())
    expect(await screen.findByText(T.tooLong)).toBeTruthy()
    expect(input().getAttribute('aria-invalid')).toBe('true')

    await user.clear(input())
    await user.paste('120\t01')
    await user.click(saveButton())
    expect(await screen.findByText(T.controlCharacter)).toBeTruthy()
    expect(puts(calls)).toHaveLength(0)
  })

  it('names a code held by another Cari of the company and keeps what the user typed', async () => {
    let reads = 0
    install(() => problem(409, 'integration_code_taken'))
    render(<Card initial={null} onRead={() => ({ version: String(4 + reads++), code: null })} />)
    const user = userEvent.setup()
    await user.type(input(), '120.01.001')
    await user.click(saveButton())
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.taken)
    expect(input().value).toBe('120.01.001')
    expect(reads).toBe(0)
  })

  it('names a version conflict and re-reads the card', async () => {
    let reads = 0
    install(() => problem(409, 'version_conflict'))
    render(
      <Card
        initial={null}
        onRead={() => {
          reads += 1
          return { version: '5', code: 'BASKA' }
        }}
      />,
    )
    const user = userEvent.setup()
    await user.type(input(), '120.01.001')
    await user.click(saveButton())
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.versionConflict)
    expect(reads).toBe(1)
    await waitFor(() => expect(screen.getByTestId('stored').textContent).toBe('BASKA'))
  })

  it('keeps the same key and body for an explicit retry when the answer was lost, and blocks a different value', async () => {
    let attempts = 0
    const calls = install(() => {
      attempts += 1
      if (attempts === 1) throw new TypeError('connection reset')
      return noContent()
    })
    render(<Card initial={null} onRead={() => ({ version: '4', code: '120.01.001' })} />)
    const user = userEvent.setup()
    await user.type(input(), '120.01.001')
    await user.click(saveButton())
    expect(await screen.findByText(T.unknownOutcome)).toBeTruthy()
    expect(input().disabled).toBe(true)
    expect(saveButton().disabled).toBe(true)

    await user.click(screen.getByRole('button', { name: T.retrySame }))
    expect(await screen.findByText(T.saved)).toBeTruthy()
    const [first, second] = puts(calls)
    expect(second.headers['Idempotency-Key']).toBe(first.headers['Idempotency-Key'])
    expect(second.body).toEqual(first.body)
  })

  it('accepts the replayed stored taken refusal of a lost first send as its verdict', async () => {
    let attempts = 0
    install(() => {
      attempts += 1
      if (attempts === 1) throw new TypeError('connection reset')
      return problem(409, 'integration_code_taken', true)
    })
    render(<Card initial={null} onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.type(input(), '120.01.001')
    await user.click(saveButton())
    await user.click(await screen.findByRole('button', { name: T.retrySame }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.taken)
    expect(screen.queryByRole('button', { name: T.retrySame })).toBeNull()
    expect(input().disabled).toBe(false)
  })

  it('reports a 403 to the auth boundary and says the change is not permitted', async () => {
    install(() => new Response(null, { status: 403, headers: ack }))
    render(<Card initial={null} onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.type(input(), '120.01.001')
    await user.click(saveButton())
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', T.forbidden)
    expect(authBoundary.report).toHaveBeenCalledWith(403, authBoundary.snapshot)
  })
})

describe('KIM-D92 Mikro purchase (supplier) code editor', () => {
  const purchaseInput = () => screen.getByLabelText(P.inputLabel) as HTMLInputElement
  const purchaseSave = () => screen.getByRole('button', { name: P.save }) as HTMLButtonElement

  it('names its own field and sends the purchase code on its own route with the account version and one key', async () => {
    let stored: string | null = null
    const calls = install((call) => {
      stored = (call.body as { purchaseIntegrationCode: string | null }).purchaseIntegrationCode
      return noContent()
    })
    render(<Card field="purchase" initial={null} onRead={() => ({ version: '4', code: stored })} />)
    expect(screen.queryByLabelText(T.inputLabel)).toBeNull()
    expect(document.querySelector('[data-testid="cari-purchase-integration-code-editor"]')).toBeTruthy()
    expect(document.querySelector('[data-testid="cari-integration-code-editor"]')).toBeNull()

    const user = userEvent.setup()
    await user.type(purchaseInput(), ' 320.01.001 ')
    await user.click(purchaseSave())

    expect(await screen.findByText(P.saved)).toBeTruthy()
    const [put] = puts(calls)
    expect(put.url).toBe(`/api/v1/counterparties/${PARTY}/purchase-integration-code`)
    expect(put.body).toEqual({ purchaseIntegrationCode: '320.01.001', expectedVersion: '3' })
    expect(put.headers['Idempotency-Key']).toMatch(/^[0-9a-f]{32}$/)
    expect(put.headers['X-Company-Id']).toBe(COMPANY)
    await waitFor(() => expect(screen.getByTestId('stored').textContent).toBe('320.01.001'))
  })

  it('clears only the purchase code with an explicit null', async () => {
    const calls = install(() => noContent())
    render(<Card field="purchase" initial="320.01.001" onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.clear(purchaseInput())
    await user.click(purchaseSave())
    expect(await screen.findByText(P.cleared)).toBeTruthy()
    expect(puts(calls)[0].body).toEqual({ purchaseIntegrationCode: null, expectedVersion: '3' })
  })

  it('names a code held by another Cari in either field and keeps what the user typed', async () => {
    install(() => problem(409, 'integration_code_taken'))
    render(<Card field="purchase" initial={null} onRead={() => ({ version: '4', code: null })} />)
    const user = userEvent.setup()
    await user.type(purchaseInput(), '120.01.001')
    await user.click(purchaseSave())
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', P.taken)
    expect(purchaseInput().value).toBe('120.01.001')
  })
})
