import { describe, expect, it } from 'vitest'
import { decodeCounterpartyDetail } from './detailContract'
import { PARTY_KIND, PARTY_ROLE_FLAG, rolesFromFlags } from './contract'

const COMPANY_A = 'aaaaaaaa-0000-0000-0000-000000000001'
const COMPANY_B = 'bbbbbbbb-0000-0000-0000-000000000002'
const PARTY_1 = '11111111-1111-1111-1111-111111111111'
const ACCOUNT_1 = 'cccccccc-1111-1111-1111-111111111111'
const ACCOUNT_2 = 'dddddddd-2222-2222-2222-222222222222'

/** The shape the API returns, the KIM-D60 integration code included. */
function account(over: Record<string, unknown> = {}) {
  return {
    id: ACCOUNT_1,
    companyId: COMPANY_A,
    roles: PARTY_ROLE_FLAG.Customer,
    externalIntegrationCode: 'SAP-4711',
    externalPurchaseIntegrationCode: 'SAP-320',
    isActive: true,
    version: '1',
    ...over,
  }
}

function detail(over: Record<string, unknown> = {}) {
  return {
    id: PARTY_1,
    code: 'CAR-000001',
    kind: PARTY_KIND.LegalEntity,
    legalName: 'Örnek Metal Ltd. Şti.',
    tradeName: 'Örnek',
    isActive: true,
    version: '3',
    companyAccounts: [account()],
    ...over,
  }
}

describe('decodeCounterpartyDetail — happy path', () => {
  it('accepts a well-formed detail bound to the active company', () => {
    const decoded = decodeCounterpartyDetail(detail(), COMPANY_A)
    expect(decoded).not.toBeNull()
    expect(decoded!.code).toBe('CAR-000001')
    expect(decoded!.account.companyId).toBe(COMPANY_A)
  })

  it('keeps the global Party state and the account state as separate facts', () => {
    const decoded = decodeCounterpartyDetail(
      detail({ isActive: true, companyAccounts: [account({ isActive: false })] }),
      COMPANY_A,
    )
    expect(decoded!.isActive).toBe(true)
    expect(decoded!.account.isActive).toBe(false)
  })

  it('carries combined role flags on the one account, not a row per role', () => {
    const decoded = decodeCounterpartyDetail(
      detail({
        companyAccounts: [account({ roles: PARTY_ROLE_FLAG.Customer | PARTY_ROLE_FLAG.Supplier })],
      }),
      COMPANY_A,
    )
    expect(rolesFromFlags(decoded!.account.roles)).toEqual(['Customer', 'Supplier'])
  })
})

describe('decodeCounterpartyDetail — the KIM-D60 integration code and unknown server fields', () => {
  /**
   * KIM-D60 (Sinan 2026-12-02): the accounting program's code of the account is shown on the Cari card with the Cari
   * read permission, so the decoder now takes it — strictly: a string the server could have stored or null, nothing
   * else. Anything else the server adds later still stays out of the model.
   */
  it('carries the integration code of the selected account', () => {
    const decoded = decodeCounterpartyDetail(detail(), COMPANY_A)
    expect(decoded!.account.externalIntegrationCode).toBe('SAP-4711')
    // KIM-D92: the purchase (supplier) code beside it.
    expect(decoded!.account.externalPurchaseIntegrationCode).toBe('SAP-320')
    expect(Object.keys(decoded!.account).sort()).toEqual([
      'companyId',
      'externalIntegrationCode',
      'externalPurchaseIntegrationCode',
      'id',
      'isActive',
      'roles',
      'version',
    ])
  })

  it('takes an account with no integration code as null', () => {
    const decoded = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ externalIntegrationCode: null })] }),
      COMPANY_A,
    )
    expect(decoded!.account.externalIntegrationCode).toBeNull()
  })

  it('fails closed on a missing, blank, padded, over-long or non-string integration code', () => {
    const { externalIntegrationCode: _omitted, ...withoutCode } = account()
    for (const companyAccounts of [
      [withoutCode],
      [account({ externalIntegrationCode: '' })],
      [account({ externalIntegrationCode: '   ' })],
      [account({ externalIntegrationCode: ' SAP-4711' })],
      [account({ externalIntegrationCode: 'S'.repeat(129) })],
      [account({ externalIntegrationCode: { erp: 'X', ref: 'Y' } })],
      [account({ externalIntegrationCode: 4711 })],
    ]) {
      expect(decodeCounterpartyDetail(detail({ companyAccounts }), COMPANY_A)).toBeNull()
    }
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [account({ externalIntegrationCode: 'S'.repeat(128) })] }), COMPANY_A),
    ).not.toBeNull()
  })

  it('KIM-D92: takes the purchase code under the same rule — null, or a stored text; one code may stand in both fields', () => {
    const none = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ externalPurchaseIntegrationCode: null })] }),
      COMPANY_A,
    )
    expect(none!.account.externalPurchaseIntegrationCode).toBeNull()
    const same = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ externalPurchaseIntegrationCode: 'SAP-4711' })] }),
      COMPANY_A,
    )
    expect(same!.account.externalPurchaseIntegrationCode).toBe('SAP-4711')
    const { externalPurchaseIntegrationCode: _omitted, ...withoutPurchase } = account()
    for (const companyAccounts of [
      [withoutPurchase],
      [account({ externalPurchaseIntegrationCode: '' })],
      [account({ externalPurchaseIntegrationCode: ' SAP-320' })],
      [account({ externalPurchaseIntegrationCode: 'S'.repeat(129) })],
      [account({ externalPurchaseIntegrationCode: 320 })],
    ]) {
      expect(decodeCounterpartyDetail(detail({ companyAccounts }), COMPANY_A)).toBeNull()
    }
  })

  it('an unknown extra field the server adds later is still left behind', () => {
    const decoded = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ creditLimit: 500000, riskScore: 'A' })] }),
      COMPANY_A,
    )
    expect(JSON.stringify(decoded)).not.toContain('creditLimit')
    expect(JSON.stringify(decoded)).not.toContain('riskScore')
  })
})

describe('decodeCounterpartyDetail — company binding (§5.3)', () => {
  it('rejects an account belonging to another company', () => {
    expect(
      decodeCounterpartyDetail(
        detail({ companyAccounts: [account({ companyId: COMPANY_B })] }),
        COMPANY_A,
      ),
    ).toBeNull()
  })

  it('rejects zero accounts and more than one account', () => {
    expect(decodeCounterpartyDetail(detail({ companyAccounts: [] }), COMPANY_A)).toBeNull()
    expect(
      decodeCounterpartyDetail(
        detail({ companyAccounts: [account(), account({ id: ACCOUNT_2, companyId: COMPANY_B })] }),
        COMPANY_A,
      ),
    ).toBeNull()
  })

  it('rejects a caller with no bound company', () => {
    expect(decodeCounterpartyDetail(detail(), '')).toBeNull()
    expect(decodeCounterpartyDetail(detail(), '00000000-0000-0000-0000-000000000000')).toBeNull()
  })

  it('never returns a partial record — a bad account rejects the NAME too', () => {
    // Rendering the legal name while rejecting the account would confirm that a
    // record exists to a caller who may not be entitled to know it.
    const decoded = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ companyId: COMPANY_B })] }),
      COMPANY_A,
    )
    expect(decoded).toBeNull()
    expect(JSON.stringify(decoded)).not.toContain('Örnek Metal')
  })
})

describe('decodeCounterpartyDetail — fails closed', () => {
  it('rejects an out-of-range PartyKind', () => {
    expect(decodeCounterpartyDetail(detail({ kind: 0 }), COMPANY_A)).toBeNull()
    expect(decodeCounterpartyDetail(detail({ kind: 3 }), COMPANY_A)).toBeNull()
  })

  it('resolves roles=0 — a role-less counterparty has a readable record', () => {
    const decoded = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ roles: 0 })] }),
      COMPANY_A,
    )
    expect(decoded).not.toBeNull()
    expect(decoded!.account.roles).toBe(0)
    expect(rolesFromFlags(decoded!.account.roles)).toEqual([])
  })

  it('resolves roles=7 — the whole legacy range is valid, both bounds included', () => {
    // Same reasoning as the list decoder: 7 is the valid value adjacent to the first
    // rejected one, so it is the bound worth stating.
    const decoded = decodeCounterpartyDetail(
      detail({ companyAccounts: [account({ roles: 7 })] }),
      COMPANY_A,
    )
    expect(decoded).not.toBeNull()
    expect(decoded!.account.roles).toBe(7)
    expect(rolesFromFlags(decoded!.account.roles)).toEqual([
      'Customer',
      'Supplier',
      'Tolling',
    ])
  })

  it('still rejects unknown bits, negatives and non-integers', () => {
    // KIM-D114: 8 (the former Hizmet bit) is an unknown bit, alone or beside known ones.
    for (const roles of [8, 10, 15, 16, 32, -1, 1.5]) {
      expect(
        decodeCounterpartyDetail(detail({ companyAccounts: [account({ roles })] }), COMPANY_A),
      ).toBeNull()
    }
  })

  it('rejects a NULL or absent roles — the response contract requires the number', () => {
    // Same rule as the list decoder: PR #230 keeps `roles` required in every account
    // view as integer 0..7. Zero is the wire form of "no commercial classification";
    // null and a missing property are neither, and are not normalised into one.
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [account({ roles: null })] }), COMPANY_A),
    ).toBeNull()

    const { roles: _dropped, ...withoutRoles } = account()
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [withoutRoles] }), COMPANY_A),
    ).toBeNull()
  })

  it('rejects nil or malformed UUIDs', () => {
    expect(
      decodeCounterpartyDetail(detail({ id: '00000000-0000-0000-0000-000000000000' }), COMPANY_A),
    ).toBeNull()
    expect(decodeCounterpartyDetail(detail({ id: 'not-a-uuid' }), COMPANY_A)).toBeNull()
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [account({ id: 'nope' })] }), COMPANY_A),
    ).toBeNull()
  })

  it('rejects an empty code or legalName', () => {
    expect(decodeCounterpartyDetail(detail({ code: '   ' }), COMPANY_A)).toBeNull()
    expect(decodeCounterpartyDetail(detail({ legalName: '' }), COMPANY_A)).toBeNull()
  })

  it('rejects non-objects and a missing companyAccounts array', () => {
    expect(decodeCounterpartyDetail(null, COMPANY_A)).toBeNull()
    expect(decodeCounterpartyDetail('nope', COMPANY_A)).toBeNull()
    expect(decodeCounterpartyDetail({ id: PARTY_1 }, COMPANY_A)).toBeNull()
  })
})


describe('version is an int64 carried losslessly (contract #170)', () => {
  it('keeps a value past 2^53 exactly, digit for digit', () => {
    // 9007199254740993 is Number.MAX_SAFE_INTEGER + 2. As a JSON number it would
    // arrive as ...992 — a concurrency token that silently equals its neighbour.
    const huge = '9007199254740993'
    const decoded = decodeCounterpartyDetail(
      detail({ version: huge, companyAccounts: [account({ version: huge })] }),
      COMPANY_A,
    )
    expect(decoded!.version).toBe(huge)
    expect(decoded!.account.version).toBe(huge)
    // and it is never turned into a number anywhere along the way
    expect(typeof decoded!.version).toBe('string')
    expect(Number(decoded!.version)).not.toBe(Number(huge) - 1)
  })

  it('rejects a JSON number, which is what the old contract sent', () => {
    // Accepting one would reintroduce exactly the precision loss the string form
    // exists to prevent.
    expect(decodeCounterpartyDetail(detail({ version: 3 }), COMPANY_A)).toBeNull()
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [account({ version: 1 })] }), COMPANY_A),
    ).toBeNull()
  })

  it('rejects a version longer than the contract allows', () => {
    // The contract pins `maxLength: 19` because Int64.MaxValue is 19 digits.
    // The pattern alone would accept any length, so a 20-digit value would enter
    // the model as a version the server cannot have issued. Harmless today —
    // version is opaque and read-only — but the decoder should accept exactly
    // what the contract can emit, not a superset of it.
    const maxInt64 = '9223372036854775807' // 19 digits, must still be accepted
    expect(decodeCounterpartyDetail(detail({ version: maxInt64 }), COMPANY_A)).not.toBeNull()

    const tooLong = '1'.repeat(20)
    expect(decodeCounterpartyDetail(detail({ version: tooLong }), COMPANY_A)).toBeNull()
    expect(
      decodeCounterpartyDetail(detail({ companyAccounts: [account({ version: tooLong })] }), COMPANY_A),
    ).toBeNull()
  })

  it('rejects shapes the contract pattern forbids', () => {
    for (const bad of ['0', '01', '-1', '1.5', '', ' 1', '1e3', 'abc', null]) {
      expect(decodeCounterpartyDetail(detail({ version: bad }), COMPANY_A)).toBeNull()
    }
  })
})
