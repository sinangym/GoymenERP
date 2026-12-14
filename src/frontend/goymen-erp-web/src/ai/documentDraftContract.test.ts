import { describe, expect, it } from 'vitest'
import { decodeDocumentDraft, decodeDocumentDraftHandoff, draftInvalidFields, draftUnreadableReasons, mediaTypeOf } from './documentDraftContract'
import { draftBody, draftField as field } from '../test/aiDocumentDraftFixture'

describe('belgeden taslak sözleşmesi', () => {
  it('sözleşmedeki taslağı aynen çözer', () => {
    const draft = decodeDocumentDraft(draftBody())
    expect(draft).not.toBeNull()
    expect(draft?.lines[0]?.wallThickness.status).toBe('invalid')
    expect(draft?.createsRecord).toBe(false)
  })

  it.each([
    ['kayıt oluşturduğunu söyleyen cevap', { createsRecord: true }],
    ['bilinmeyen üye (alıcı)', { recipient: 'SENTETIK' }],
    ['bilinmeyen taslak türü', { draftKind: 'payment' }],
    ['bilinmeyen sahip ekranı', { openIn: { ownerModule: 'Finance', screenCode: 'finance.payments.release' } }],
    ['nedeni olmayan hatalı alan', { currency: field('currency', 'XX', 'invalid', null) }],
    ['nedeni olan doğrulanmış alan', { currency: field('currency', 'TRY', 'verified', 'missing') }],
    ['yanlış alan kodu', { currency: field('documentDate', 'TRY') }],
    ['bozuk kaynak özeti', { source: { sha256: 'xyz', mediaType: 'application/xml', byteLength: 1 } }],
    ['saklama meta verisi olmayan kaynak', { source: { sha256: 'a'.repeat(64), mediaType: 'application/xml', byteLength: 1 } }],
    ['pasifleme tarihi saklama tarihinden önce', { source: { sha256: 'a'.repeat(64), mediaType: 'application/xml', byteLength: 1, retentionDecision: 'AI-D40', storedAtUtc: '2026-11-22T09:00:00Z', passivateAfterUtc: '2026-11-21T09:00:00Z' } }],
    ['sırasız satır numarası', { lines: [{ ...draftBody().lines[0], lineNumber: 2 }] }],
  ])('%s kabul edilmez (fail-closed)', (_name, overrides) => {
    expect(decodeDocumentDraft(draftBody(overrides))).toBeNull()
  })

  it('problem alanlarından yalnız bilinen adlar ve kodlar okunur', () => {
    expect(draftInvalidFields({ invalidFields: ['content', 'SENTETIK<script>'] })).toEqual(['content'])
    expect(draftUnreadableReasons({ invalidFields: ['ocr_unavailable', 'Bad Value'] })).toEqual(['ocr_unavailable'])
    expect(draftInvalidFields(null)).toEqual([])
  })

  it('dosya türü bildirilen türden veya uzantıdan çıkarılır; bilinmeyen reddedilir', () => {
    expect(mediaTypeOf({ name: 'fatura.XML', type: '' })).toBe('application/xml')
    expect(mediaTypeOf({ name: 'liste.csv', type: 'text/csv' })).toBe('text/csv')
    expect(mediaTypeOf({ name: 'tarama.jpg', type: '' })).toBe('image/jpeg')
    expect(mediaTypeOf({ name: 'program.exe', type: 'application/x-msdownload' })).toBeNull()
  })
})


describe('B3 durable answer identity', () => {
  it.each(['dddddddd-0000-4000-8000-000000000001', 'DDDDDDDD-0000-4000-8000-000000000001'])(
    'retains only the server-issued answer identity without changing original draft fields: %s', answerId => {
      const original = draftBody()
      expect(decodeDocumentDraft({ ...original, answerId })).toEqual({ ...decodeDocumentDraft(original), answerId })
      expect(decodeDocumentDraft(original)).not.toHaveProperty('answerId')
    })
  it.each([null, undefined, '', 'SENTETIK', 1, '00000000-0000-0000-0000-000000000000',
    'dddddddd-0000-4000-8000-000000000001\n', 'dddddddd-0000-4000-8000-000000000001\r'])(
    'rejects a present invalid identity instead of falling back to legacy: %s', answerId => {
      expect(decodeDocumentDraft({ ...draftBody(), answerId })).toBeNull()
    })
  it('does not let an identity admit extra fields or a created ERP record', () => {
    const answerId = 'dddddddd-0000-4000-8000-000000000001'
    expect(decodeDocumentDraft({ ...draftBody(), answerId, receipt: {} })).toBeNull()
    expect(decodeDocumentDraft({ ...draftBody(), answerId, createsRecord: true })).toBeNull()
  })
})


describe('document draft owner handoff remains a session-bound hint', () => {
  const context = { companyId: 'SENTETIK-company', actorId: 'SENTETIK-actor', sessionEpoch: 2, sessionBinding: 'SENTETIK-auth-session' }
  const body = draftBody({ draftKind: 'sales-order', openIn: { ownerModule: 'Sales', screenCode: 'sales.drafts.create' } })
  it('revalidates the actual typed draft under the same company, actor and native authentication session', () => {
    expect(decodeDocumentDraftHandoff({ ...context, draft: body }, context, 'sales.drafts.create')).toEqual(decodeDocumentDraft(body))
  })
  it.each([{ companyId: 'other' }, { actorId: 'other' }, { sessionEpoch: 3 }, { sessionBinding: 'other' }, { unexpected: true }])('rejects stale or widened handoff: %j', delta => {
    expect(decodeDocumentDraftHandoff({ ...context, ...delta, draft: body }, context, 'sales.drafts.create')).toBeNull()
  })
  it('rejects raw legacy navigation, another owner family, a missing native session and a fabricated command', () => {
    expect(decodeDocumentDraftHandoff(body, context, 'sales.drafts.create')).toBeNull()
    expect(decodeDocumentDraftHandoff({ ...context, draft: body }, context, 'purchasing.invoices.import')).toBeNull()
    expect(decodeDocumentDraftHandoff({ ...context, draft: body }, { ...context, sessionBinding: '' }, 'sales.drafts.create')).toBeNull()
    expect(decodeDocumentDraftHandoff({ ...context, draft: { ...body, createsRecord: true } }, context, 'sales.drafts.create')).toBeNull()
  })
})

describe('AI-D78/AI-D83 additions: external tier, questions, suggested party (#1391)', () => {
  const q = (over: Record<string, unknown> = {}) => ({ fieldCode: 'unit', lineNumber: 1, options: ['C62', 'KGM'], optionSource: 'product-units', ...over })
  const external = field('documentNumber', 'SENTETIK-9', 'unverified', 'model_suggested', 'external-model')

  it('reads an external-model draft whose model values are unverified suggestions', () => {
    const decoded = decodeDocumentDraft(draftBody({ readingTier: 'external-model', documentNumber: external }))
    expect(decoded?.readingTier).toBe('external-model')
    expect(decoded?.documentNumber).toEqual({ code: 'documentNumber', value: 'SENTETIK-9', status: 'unverified', reasonCode: 'model_suggested', source: 'external-model' })
  })

  it('rejects an external-model value marked verified', () => {
    expect(decodeDocumentDraft(draftBody({ documentNumber: field('documentNumber', 'SENTETIK-9', 'verified', null, 'external-model') }))).toBeNull()
  })

  it.each([
    ['invalid date', { documentDate: field('documentDate', '31.13.2026', 'invalid', 'date_invalid', 'external-model') }],
    ['invalid currency', { currency: field('currency', 'XYZ', 'invalid', 'currency_invalid', 'external-model') }],
    ['quarantined text', { documentNumber: field('documentNumber', 'SENTETIK-9', 'unverified', 'quarantined_instruction_text', 'external-model') }],
  ])('reads an external-model %s that a deterministic check flagged (#1409 review P1)', (_name, over) => {
    expect(decodeDocumentDraft(draftBody({ readingTier: 'external-model', ...over }))).not.toBeNull()
  })

  it('keeps one question per field and line', () => {
    expect(decodeDocumentDraft(draftBody({ questions: [q(), q({ options: ['KGM'] })] }))?.questions).toEqual([
      { fieldCode: 'unit', lineNumber: 1, options: ['C62', 'KGM'], optionSource: 'product-units' },
    ])
  })

  it('reads questions and the suggested party, and keeps both through the owner handoff', () => {
    const body = draftBody({ questions: [q(), q({ fieldCode: 'currency', lineNumber: null, options: ['TRY', 'EUR'], optionSource: 'model-suggestion' })],
      suggestedCounterpartyPartyId: 'eeeeeeee-0000-4000-8000-000000000001' })
    const decoded = decodeDocumentDraft(body)
    expect(decoded?.questions).toEqual([
      { fieldCode: 'unit', lineNumber: 1, options: ['C62', 'KGM'], optionSource: 'product-units' },
      { fieldCode: 'currency', lineNumber: null, options: ['TRY', 'EUR'], optionSource: 'model-suggestion' },
    ])
    expect(decoded?.suggestedCounterpartyPartyId).toBe('eeeeeeee-0000-4000-8000-000000000001')
    expect(decodeDocumentDraft(decoded)).toEqual(decoded)
  })

  it.each([
    ['an unknown field code', q({ fieldCode: 'section' })],
    ['an unknown option source', q({ optionSource: 'guess' })],
    ['a line that does not exist', q({ lineNumber: 2 })],
    ['a line field without a line', q({ lineNumber: null })],
    ['a header field with a line', q({ fieldCode: 'currency', lineNumber: 1 })],
    ['no options', q({ options: [] })],
    ['a duplicate option', q({ options: ['C62', 'C62'] })],
    ['an extra key', { ...q(), value: 'C62' }],
  ])('leaves out a question with %s, keeps the draft', (_name, question) => {
    expect(decodeDocumentDraft(draftBody({ questions: [question, q()] }))?.questions).toEqual([
      { fieldCode: 'unit', lineNumber: 1, options: ['C62', 'KGM'], optionSource: 'product-units' },
    ])
  })

  it.each([
    ['questions that is not a list', { questions: {} }],
    ['a suggested party that is not a UUID', { suggestedCounterpartyPartyId: 'CARI-17' }],
    ['a null suggested party (absent when null)', { suggestedCounterpartyPartyId: null }],
  ])('rejects %s', (_name, over) => {
    expect(decodeDocumentDraft(draftBody(over))).toBeNull()
  })
})
