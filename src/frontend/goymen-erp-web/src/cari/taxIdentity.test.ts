import { afterEach, describe, expect, it, vi } from 'vitest'
import {
  checkCreateTaxIdentityDuplicates,
  checkForeignTaxIdentityDuplicates,
  decideForeignTaxIdentityChange,
  requestForeignTaxIdentityChange,
} from './taxIdentityApi'
import {
  checkForeignTaxIdentity,
  checkTaxIdentity,
  decodeForeignTaxDuplicateCheck,
  decodeTaxDuplicateCheck,
  decodeTaxIdentityView,
  isValidTckn,
  isValidVkn,
  TAX_IDENTITY_PLACEHOLDERS,
  TAX_IDENTITY_TEXT,
  taxProblemCodeOf,
} from './taxIdentity'
import {
  COUNTERPARTY_CONTRACT_HEADER,
  COUNTERPARTY_CONTRACT_VERSION,
  beginContractRead,
  recordContractRead,
  resetContractReadiness,
} from './clientContract'

const PARTY = '11111111-1111-1111-1111-111111111111'
const COMPANY = 'aaaaaaaa-0000-0000-0000-000000000001'
const OTHER = '22222222-2222-2222-2222-222222222222'

function view(over: Record<string, unknown> = {}) {
  return {
    partyId: PARTY,
    companyId: COMPANY,
    version: '2',
    taxIdentityNumber: '1234567890',
    kind: 'vkn',
    duplicates: [{ partyId: OTHER, code: 'CAR-000002', legalName: 'Şube', accountIsActive: true }],
    pendingChange: null,
    lastDecidedChange: null,
    viewer: { canUpdate: true, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: false },
    taxOffice: null, foreignTaxCountryCode: null, foreignTaxNumber: null, foreignDuplicates: [],
    pendingForeignChange: null, lastDecidedForeignChange: null,
    ...over,
  }
}

function change(over: Record<string, unknown> = {}) {
  return {
    id: '33333333-3333-3333-3333-333333333333',
    status: 'pending',
    currentTaxIdentityNumber: '1234567890',
    proposedTaxIdentityNumber: '10000000146',
    proposedKind: 'tckn',
    reason: 'Levha',
    requestedBy: 'maker',
    requestedAtUtc: '2026-09-30T10:00:00+00:00',
    decidedBy: null,
    decidedAtUtc: null,
    decisionNote: null,
    proposedDuplicates: [],
    ...over,
  }
}

describe('AT-009 VKN/TCKN check digits (the server rule, mirrored)', () => {
  it('accepts valid VKN and TCKN, trimming only surrounding whitespace', () => {
    for (const vkn of ['1234567890', '9876543217', '4567890128', '1111111114']) expect(isValidVkn(vkn)).toBe(true)
    for (const tckn of ['10000000146', '12345678950', '98765432150']) expect(isValidTckn(tckn)).toBe(true)
    expect(checkTaxIdentity(' 1234567890 ')).toEqual({ ok: true, value: '1234567890', kind: 'vkn' })
    expect(checkTaxIdentity('10000000146')).toEqual({ ok: true, value: '10000000146', kind: 'tckn' })
  })

  it('refuses wrong check digits, wrong lengths and anything it would have to clean', () => {
    for (const bad of [
      '1234567891',
      '10000000145',
      '10000000156',
      '01234567890',
      '',
      '   ',
      '123456789',
      '123456789012',
      '123 4567890',
      '123-456-7890',
      '12345678A0',
      '１２３４５６７８９０',
    ]) {
      const result = checkTaxIdentity(bad)
      expect(result.ok, bad).toBe(false)
    }
  })

  it('has exactly one valid check digit per VKN prefix and one valid pair per TCKN prefix', () => {
    for (const prefix of ['000000000', '123456789', '314159265']) {
      expect([...'0123456789'].filter((digit) => isValidVkn(prefix + digit))).toHaveLength(1)
    }
    for (const prefix of ['100000001', '987654321']) {
      const valid = Array.from({ length: 100 }, (_, pair) => prefix + String(pair).padStart(2, '0')).filter(isValidTckn)
      expect(valid).toHaveLength(1)
    }
  })
})

describe('AT-009 decoders are strict and bound to the request', () => {
  it('decodes the view and binds it to the party and company asked for', () => {
    const decoded = decodeTaxIdentityView(view(), { partyId: PARTY, companyId: COMPANY })
    expect(decoded?.taxIdentityNumber).toBe('1234567890')
    expect(decoded?.duplicates).toHaveLength(1)
    expect(decodeTaxIdentityView(view(), { partyId: OTHER, companyId: COMPANY })).toBeNull()
    expect(decodeTaxIdentityView(view(), { partyId: PARTY, companyId: OTHER })).toBeNull()
  })

  it('refuses a stored number that fails its check digits, a kind without a number and a lossy version', () => {
    const bound = { partyId: PARTY, companyId: COMPANY }
    expect(decodeTaxIdentityView(view({ taxIdentityNumber: '1234567891' }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ taxIdentityNumber: null }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ version: 2 }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ viewer: { canUpdate: true } }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ kind: 'tckn' }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ taxIdentityNumber: null, kind: null, duplicates: [] }), bound)).not.toBeNull()
  })

  it('carries the KIM-D62 tax office and the KIM-D65 foreign identity, and fails closed on a malformed one', () => {
    const bound = { partyId: PARTY, companyId: COMPANY }
    const decoded = decodeTaxIdentityView(
      view({ taxOffice: 'SENTETIK Kadıköy VD', foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-1' }), bound)
    expect(decoded?.taxOffice).toBe('SENTETIK Kadıköy VD')
    expect(decoded?.foreignTaxCountryCode).toBe('DE')
    expect(decoded?.foreignTaxNumber).toBe('SENTETIK-DE-1')
    expect(decodeTaxIdentityView(view(), bound)?.taxOffice).toBeNull()
    // KIM-D77: the country alone (number unknown) is a stored state.
    const lone = decodeTaxIdentityView(view({ foreignTaxCountryCode: 'DE', foreignTaxNumber: null }), bound)
    expect(lone?.foreignTaxCountryCode).toBe('DE')
    expect(lone?.foreignTaxNumber).toBeNull()
    for (const malformed of [
      { taxOffice: undefined },
      { taxOffice: '' },
      { taxOffice: 'SENTETIK\tVD' },
      { taxOffice: 'V'.repeat(101) },
      { taxOffice: 7 },
      { foreignTaxCountryCode: 'TR', foreignTaxNumber: 'SENTETIK-1' },
      { foreignTaxCountryCode: 'de', foreignTaxNumber: 'SENTETIK-1' },
      { foreignTaxCountryCode: 'DE', foreignTaxNumber: '' },
      { foreignTaxCountryCode: 'DE', foreignTaxNumber: ' SENTETIK-1' },
      { foreignTaxCountryCode: null, foreignTaxNumber: 'SENTETIK-1' },
      { foreignTaxCountryCode: 'DE', foreignTaxNumber: 'S'.repeat(51) },
    ]) {
      expect(decodeTaxIdentityView(view(malformed), bound)).toBeNull()
    }
  })

  it('accepts a pending change only as pending and a decided one only as decided', () => {
    const bound = { partyId: PARTY, companyId: COMPANY }
    expect(decodeTaxIdentityView(view({ pendingChange: change() }), bound)?.pendingChange?.id).toBe(
      '33333333-3333-3333-3333-333333333333',
    )
    expect(decodeTaxIdentityView(view({ pendingChange: change({ status: 'approved' }) }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ pendingChange: change({ decidedBy: 'checker' }) }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ pendingChange: change({ proposedKind: 'vkn' }) }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ lastDecidedChange: change() }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ lastDecidedChange: change({ status: 'approved' }) }), bound)).toBeNull()
    expect(
      decodeTaxIdentityView(
        view({ lastDecidedChange: change({ status: 'rejected', decidedBy: 'checker', decidedAtUtc: 'x' }) }),
        bound,
      ),
    ).not.toBeNull()
  })

  it('binds the duplicate check to the number asked for and reads any stable code', () => {
    const check = { taxIdentityNumber: '1234567890', kind: 'vkn', duplicates: [] }
    expect(decodeTaxDuplicateCheck(check, '1234567890')).not.toBeNull()
    expect(decodeTaxDuplicateCheck(check, '9876543217')).toBeNull()
    expect(decodeTaxDuplicateCheck({ ...check, kind: 'tckn' }, '1234567890')).toBeNull()
    expect(taxProblemCodeOf({ code: 'tax_identity_self_decision' })).toBe('tax_identity_self_decision')
    expect(taxProblemCodeOf(null)).toBeNull()
  })
})

// The pre-create probe is a read: no card id, mutation key, company override or fallback zero.
afterEach(()=>vi.unstubAllGlobals())
it('uses the native pre-create number-only body and decodes at most 20 bound warning rows',async()=>{
 const fetch=vi.fn<(input:RequestInfo|URL,init?:RequestInit)=>Promise<Response>>(async()=>new Response(JSON.stringify({taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[]}),{status:200}));vi.stubGlobal('fetch',fetch)
 expect(await checkCreateTaxIdentityDuplicates(COMPANY,'1234567890')).toEqual({type:'ok',data:{taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[]}})
 const [url,init]=fetch.mock.calls[0]!;expect(String(url).endsWith('/counterparties/tax-identity/duplicates')).toBe(true);expect(String(url)).not.toContain('?')
 expect(JSON.parse(init!.body as string)).toEqual({taxIdentityNumber:'1234567890'});expect(new Headers(init?.headers).get('X-Company-Id')).toBe(COMPANY);expect(new Headers(init?.headers).has('Idempotency-Key')).toBe(false)
})
it.each([203,403,503])('does not treat probe status %s as zero duplicates or creation authority',async status=>{
 vi.stubGlobal('fetch',vi.fn(async()=>new Response(JSON.stringify({taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[]}),{status})))
 expect(await checkCreateTaxIdentityDuplicates(COMPANY,'1234567890')).toMatchObject({type:'http',status})
})
it.each([{taxIdentityNumber:'9876543217'},{kind:'tckn'},{companyId:OTHER},{duplicates:Array.from({length:21},()=>({partyId:PARTY,code:'SENTETIK',legalName:'SENTETIK',accountIsActive:true}))},
 {duplicates:[{partyId:PARTY,code:'SENTETIK',legalName:'SENTETIK',accountIsActive:true},{partyId:PARTY,code:'SENTETIK',legalName:'SENTETIK',accountIsActive:true}]}])('refuses foreign-number, partial or unbounded pre-create warning %j',async delta=>{
 vi.stubGlobal('fetch',vi.fn(async()=>new Response(JSON.stringify({taxIdentityNumber:'1234567890',kind:'vkn',duplicates:[],...delta}),{status:200})))
 expect(await checkCreateTaxIdentityDuplicates(COMPANY,'1234567890')).toEqual({type:'malformed'})
})

describe('KIM-D73 foreign tax identity rule and decoders', () => {
  const bound = { partyId: PARTY, companyId: COMPANY }
  const row = { partyId: OTHER, code: 'CAR-000002', legalName: 'SENTETIK Diger', accountIsActive: true }

  it('normalizes the pair as the server stores it and refuses what the server refuses', () => {
    expect(checkForeignTaxIdentity(' de ', '  SENTETIK-DE-1 ')).toEqual({ ok: true, countryCode: 'DE', taxNumber: 'SENTETIK-DE-1' })
    expect(checkForeignTaxIdentity('DE', 'S'.repeat(50))).toMatchObject({ ok: true })
    expect(checkForeignTaxIdentity('  ', 'SENTETIK-1')).toMatchObject({ ok: false, field: 'country' })
    expect(checkForeignTaxIdentity('TR', '1234567890')).toMatchObject({ ok: false, field: 'country' })
    expect(checkForeignTaxIdentity('D1', 'SENTETIK-1')).toMatchObject({ ok: false, field: 'country' })
    expect(checkForeignTaxIdentity('DEU', 'SENTETIK-1')).toMatchObject({ ok: false, field: 'country' })
    // KIM-D77: the number is optional (blank = unknown, sent as null) and never a placeholder.
    expect(checkForeignTaxIdentity(' de ', '   ')).toEqual({ ok: true, countryCode: 'DE', taxNumber: null })
    expect(checkForeignTaxIdentity('  ', '   ')).toMatchObject({ ok: false, field: 'country' })
    expect(checkForeignTaxIdentity('DE', 'S'.repeat(51))).toMatchObject({ ok: false, field: 'number' })
    expect(checkForeignTaxIdentity('DE', 'SENTETIK\t1')).toMatchObject({ ok: false, field: 'number' })
    for (const placeholder of TAX_IDENTITY_PLACEHOLDERS) {
      expect(checkForeignTaxIdentity('GB', ` ${placeholder} `)).toEqual({
        ok: false,
        field: 'number',
        message: TAX_IDENTITY_TEXT.foreignNumberPlaceholder,
      })
    }
    expect(TAX_IDENTITY_PLACEHOLDERS).toEqual(['1111111111', '2222222222', '11111111111'])
  })

  it('carries the foreign duplicate warning only beside a stored pair and never names the card itself', () => {
    const stored = { foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-1' }
    expect(decodeTaxIdentityView(view({ ...stored, foreignDuplicates: [row] }), bound)?.foreignDuplicates).toEqual([row])
    expect(decodeTaxIdentityView(view({ foreignDuplicates: undefined }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ foreignDuplicates: null }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ foreignDuplicates: [row] }), bound)).toBeNull()
    // KIM-D77: a lone country warns about nothing; a duplicate beside it is not the server's answer.
    expect(
      decodeTaxIdentityView(view({ foreignTaxCountryCode: 'DE', foreignTaxNumber: null, foreignDuplicates: [row] }), bound),
    ).toBeNull()
    expect(decodeTaxIdentityView(view({ ...stored, foreignDuplicates: [{ ...row, partyId: PARTY }] }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ ...stored, foreignDuplicates: [{ ...row, accountIsActive: 'yes' }] }), bound)).toBeNull()
  })

  it('binds the probe answer to the pair it was asked for, with exact keys and a bounded unique list', () => {
    const expected = { countryCode: 'DE', taxNumber: 'SENTETIK-DE-1' }
    const answer = { countryCode: 'DE', taxNumber: 'SENTETIK-DE-1', duplicates: [row] }
    expect(decodeForeignTaxDuplicateCheck(answer, expected)?.duplicates).toEqual([row])
    for (const malformed of [
      { ...answer, countryCode: 'FR' },
      { ...answer, taxNumber: 'SENTETIK-DE-2' },
      { ...answer, extra: true },
      { countryCode: 'DE', taxNumber: 'SENTETIK-DE-1' },
      { ...answer, duplicates: [row, row] },
      { ...answer, duplicates: Array.from({ length: 21 }, (_, index) => ({ ...row, partyId: `22222222-2222-2222-2222-${String(index).padStart(12, '0')}` })) },
    ]) {
      expect(decodeForeignTaxDuplicateCheck(malformed, expected)).toBeNull()
    }
  })

  it('sends the pair only in the JSON body to the company-scoped probe', async () => {
    const fetchMock = vi.fn(async () => new Response(JSON.stringify({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-1', duplicates: [] }), { status: 200 }))
    vi.stubGlobal('fetch', fetchMock)
    expect(await checkForeignTaxIdentityDuplicates(COMPANY, 'DE', 'SENTETIK-DE-1')).toEqual({
      type: 'ok', data: { countryCode: 'DE', taxNumber: 'SENTETIK-DE-1', duplicates: [] },
    })
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit]
    expect(url).toBe('/api/v1/counterparties/foreign-tax-identity/duplicates')
    expect(init.method).toBe('POST')
    expect(JSON.parse(init.body as string)).toEqual({ countryCode: 'DE', taxNumber: 'SENTETIK-DE-1' })
    expect((init.headers as Record<string, string>)['X-Company-Id']).toBe(COMPANY)
  })
})

describe('KIM-D80 foreign tax identity change requests', () => {
  const OTHER_ROW = { partyId: OTHER, code: 'CAR-000002', legalName: 'SENTETIK Diger Cari', accountIsActive: true }
  const foreign = { taxIdentityNumber: null, kind: null, duplicates: [], foreignTaxCountryCode: 'DE', foreignTaxNumber: 'SENTETIK-DE-1' }
  const bound = { partyId: PARTY, companyId: COMPANY }
  function foreignChange(over: Record<string, unknown> = {}) {
    return {
      id: '44444444-4444-4444-4444-444444444444',
      status: 'pending',
      operation: 'change',
      currentCountryCode: 'DE',
      currentTaxNumber: 'SENTETIK-DE-1',
      proposedCountryCode: 'FR',
      proposedTaxNumber: 'SENTETIK-FR-1',
      reason: 'Yanlış ülke girilmiş',
      requestedBy: 'maker',
      requestedAtUtc: '2026-12-04T10:00:00+00:00',
      decidedBy: null,
      decidedAtUtc: null,
      decisionNote: null,
      proposedDuplicates: [],
      ...over,
    }
  }
  const decided = { status: 'approved', decidedBy: 'checker', decidedAtUtc: '2026-12-04T11:00:00+00:00' }

  it('decodes a pending change, a pending removal and the last decided request with the requester flag', () => {
    const pending = decodeTaxIdentityView(
      view({
        ...foreign,
        pendingForeignChange: foreignChange({ proposedDuplicates: [OTHER_ROW] }),
        viewer: { canUpdate: true, canApprove: true, isRequesterOfPending: false, isRequesterOfPendingForeignChange: true },
      }),
      bound,
    )
    expect(pending?.pendingForeignChange).toMatchObject({ operation: 'change', proposedCountryCode: 'FR', proposedDuplicates: [OTHER_ROW] })
    expect(pending?.viewer.isRequesterOfPendingForeignChange).toBe(true)
    const removal = decodeTaxIdentityView(
      view({ ...foreign, pendingForeignChange: foreignChange({ operation: 'remove', proposedCountryCode: null, proposedTaxNumber: null }) }),
      bound,
    )
    expect(removal?.pendingForeignChange).toMatchObject({ operation: 'remove', proposedCountryCode: null, proposedTaxNumber: null })
    // KIM-D77: a lone proposed country is a change with an unknown number.
    const lone = decodeTaxIdentityView(view({ ...foreign, pendingForeignChange: foreignChange({ proposedTaxNumber: null }) }), bound)
    expect(lone?.pendingForeignChange?.proposedTaxNumber).toBeNull()
    // A placeholder stored before KIM-D77 is the identity the change replaces; it is never proposed.
    const legacy = decodeTaxIdentityView(
      view({
        ...foreign,
        foreignTaxNumber: '1111111111',
        pendingForeignChange: foreignChange({ currentTaxNumber: '1111111111', proposedCountryCode: 'DE', proposedTaxNumber: null }),
      }),
      bound,
    )
    expect(legacy?.pendingForeignChange).toMatchObject({ currentTaxNumber: '1111111111', proposedTaxNumber: null })
    const last = decodeTaxIdentityView(view({ ...foreign, lastDecidedForeignChange: foreignChange({ ...decided, decisionNote: 'Belge görüldü' }) }), bound)
    expect(last?.lastDecidedForeignChange).toMatchObject({ status: 'approved', decidedBy: 'checker', decisionNote: 'Belge görüldü' })
  })

  it('refuses a foreign request shape the server never sends', () => {
    for (const malformed of [
      foreignChange({ extra: true }),
      foreignChange({ operation: 'replace' }),
      foreignChange({ operation: 'remove' }),
      foreignChange({ operation: 'change', proposedCountryCode: null, proposedTaxNumber: null }),
      foreignChange({ operation: 'remove', proposedCountryCode: null, proposedTaxNumber: 'SENTETIK-1' }),
      foreignChange({ proposedCountryCode: 'TR' }),
      foreignChange({ proposedCountryCode: 'fr' }),
      foreignChange({ currentCountryCode: 'TR' }),
      foreignChange({ proposedTaxNumber: '1111111111' }),
      foreignChange({ proposedTaxNumber: ' SENTETIK ' }),
      foreignChange({ proposedTaxNumber: 'S'.repeat(51) }),
      foreignChange({ proposedCountryCode: 'DE', proposedTaxNumber: 'SENTETIK-DE-1' }),
      foreignChange({ proposedTaxNumber: null, proposedDuplicates: [OTHER_ROW] }),
      foreignChange({ proposedDuplicates: [{ ...OTHER_ROW, partyId: PARTY }] }),
      foreignChange({ decidedBy: 'checker' }),
      foreignChange({ status: 'approved' }),
      foreignChange({ id: 'not-a-uuid' }),
    ]) {
      expect(decodeTaxIdentityView(view({ ...foreign, pendingForeignChange: malformed }), bound)).toBeNull()
    }
    // A decided request is never the pending one, and the pending one is never the last decided.
    expect(decodeTaxIdentityView(view({ ...foreign, pendingForeignChange: foreignChange(decided) }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ ...foreign, lastDecidedForeignChange: foreignChange() }), bound)).toBeNull()
    // The new members are required, and no requester flag stands without a pending request.
    expect(decodeTaxIdentityView(view({ pendingForeignChange: undefined }), bound)).toBeNull()
    expect(decodeTaxIdentityView(view({ lastDecidedForeignChange: undefined }), bound)).toBeNull()
    expect(
      decodeTaxIdentityView(view({ viewer: { canUpdate: true, canApprove: false, isRequesterOfPending: false } }), bound),
    ).toBeNull()
    expect(
      decodeTaxIdentityView(
        view({ viewer: { canUpdate: true, canApprove: false, isRequesterOfPending: false, isRequesterOfPendingForeignChange: true } }),
        bound,
      ),
    ).toBeNull()
  })

  it('sends the request and the decision to the foreign identity routes with the party version', async () => {
    const fetchMock = vi.fn(async () =>
      new Response(null, { status: 204, headers: { [COUNTERPARTY_CONTRACT_HEADER]: COUNTERPARTY_CONTRACT_VERSION } }))
    vi.stubGlobal('fetch', fetchMock)
    vi.stubGlobal('navigator', { onLine: true })
    const contract = { origin: '/api/v1', namespace: 'ns-foreign' }
    resetContractReadiness()
    beginContractRead(contract)
    recordContractRead(contract, { status: 200, bodyValidated: true, ack: COUNTERPARTY_CONTRACT_VERSION })
    const context = { companyId: COMPANY, idempotencyKey: 'key-1', contract }
    await requestForeignTaxIdentityChange(context, PARTY, '7', 'remove', null, null, 'Kimlik yanlış cariye girilmiş')
    await decideForeignTaxIdentityChange(context, PARTY, '7', '44444444-4444-4444-4444-444444444444', 'approve', null)
    const calls = fetchMock.mock.calls as unknown as [string, RequestInit][]
    expect(calls.map(([url]) => url)).toEqual([
      `/api/v1/counterparties/${PARTY}/foreign-tax-identity/change-request`,
      `/api/v1/counterparties/${PARTY}/foreign-tax-identity/change-request/decision`,
    ])
    expect(calls.map(([, init]) => init.method)).toEqual(['PUT', 'PUT'])
    expect(JSON.parse(calls[0][1].body as string)).toEqual({
      expectedVersion: '7', operation: 'remove', countryCode: null, taxNumber: null, reason: 'Kimlik yanlış cariye girilmiş',
    })
    expect(JSON.parse(calls[1][1].body as string)).toEqual({
      expectedVersion: '7', changeRequestId: '44444444-4444-4444-4444-444444444444', decision: 'approve', note: null,
    })
    resetContractReadiness()
  })
})
