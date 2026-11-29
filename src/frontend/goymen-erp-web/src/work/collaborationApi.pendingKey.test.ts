import { afterEach, describe, expect, it, vi } from 'vitest'
import { commandScope, pendingKey, settleKey } from './collaborationApi'

afterEach(() => { vi.unstubAllGlobals() })

describe('Work pending command identity when session storage fails', () => {
  it.each(['read', 'write'])('retains the original key through a %s failure and repeated unknown outcomes', (failure) => {
    const scope = commandScope('note-add', 1, 'synthetic-actor', 'synthetic-company', crypto.randomUUID())
    vi.stubGlobal('sessionStorage', {
      getItem: () => { if (failure === 'read') throw new DOMException('Unavailable', 'SecurityError'); return null },
      setItem: () => { throw new DOMException('Unavailable', 'QuotaExceededError') },
      removeItem: vi.fn(),
    })
    const key = pendingKey(scope)
    expect(pendingKey(scope)).toBe(key)
    expect(pendingKey(scope)).toBe(key)
    expect(pendingKey(`${scope}:different-payload`)).not.toBe(key)
    settleKey(scope)
    expect(pendingKey(scope)).not.toBe(key)
  })

  it('does not revive a settled persisted key when storage removal fails', () => {
    const scope = commandScope('note-add', 2, 'synthetic-actor', 'synthetic-company', crypto.randomUUID())
    const stored = crypto.randomUUID()
    vi.stubGlobal('sessionStorage', {
      getItem: () => stored,
      setItem: () => { throw new DOMException('Unavailable', 'QuotaExceededError') },
      removeItem: () => { throw new DOMException('Unavailable', 'SecurityError') },
    })
    expect(pendingKey(scope)).toBe(stored)
    settleKey(scope)
    const next = pendingKey(scope)
    expect(next).not.toBe(stored)
    expect(pendingKey(scope)).toBe(next)
  })
})
