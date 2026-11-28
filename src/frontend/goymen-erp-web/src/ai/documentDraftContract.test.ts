import { describe, expect, it } from 'vitest'
import { decodeDocumentDraft, draftInvalidFields, draftUnreadableReasons, mediaTypeOf } from './documentDraftContract'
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
