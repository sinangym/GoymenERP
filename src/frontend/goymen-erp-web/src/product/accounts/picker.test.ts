/** Synthetic sources. These do not claim endpoint, SQL, grant or browser acceptance. */
import { describe, expect, it } from 'vitest'
import { accountCandidates, decodeMarks } from './picker'

const account = (accountId: string, code: string) => ({ accountId, code, name: `SENTETIK ${code}` })
const PLAN = [account('a', '150'), account('b', '150.01'), account('c', '150.01.001'), account('d', '150.01.002'), account('e', '1500.01'),
  account('f', '151.01'), account('g', '150.02')]

describe('Hesaplar account picker (C rule)', () => {
  it('offers only posting accounts of the role, never a parent or another role, and drops an approved closed one', () => {
    const marks = [{ accountId: 'd', isClosed: true, status: 'Approved' }, { accountId: 'c', isClosed: false, status: 'Approved' },
      { accountId: 'g', isClosed: true, status: 'Proposed' }]
    expect(accountCandidates(PLAN, marks, '150').map((x) => [x.code, x.verified])).toEqual([['150.01.001', true], ['150.02', false]])
  })

  it('decodes marks fail-closed', () => {
    expect(decodeMarks({ marks: [{ accountId: 'a', isClosed: false, status: 'Approved' }] })).toHaveLength(1)
    expect(decodeMarks({ marks: [{ accountId: 'a', isClosed: 'no', status: 'Approved' }] })).toBeNull()
    expect(decodeMarks({})).toBeNull()
  })
})
