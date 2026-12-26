import { describe, expect, it } from 'vitest'
import detailResponse from './examples/detail-response.json?raw'
import { decodeDraftDetail } from './contract'
import { formFieldForServerPath, lineFieldId, ORDER_FIELD } from './orderDraftForm'

/**
 * YOL-D259 (A8): an order carried over from the old system shows its old order number and every line's old line number
 * (decoded strictly: non-blank text within the server's bounds), and the server's refusals land on their own fields.
 */
function detailWith(orderNo: unknown, lineNo: unknown): unknown {
  const body = JSON.parse(detailResponse) as { draft: Record<string, unknown>; lines: Record<string, unknown>[] }
  if (orderNo !== undefined) body.draft.legacyOrderNo = orderNo
  if (lineNo !== undefined) body.lines[0].legacyLineNo = lineNo
  return body
}

const ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'

describe('YOL-D259 old order numbers', () => {
  it('decodes the old order and line numbers, and a normal order without them', () => {
    const decoded = decodeDraftDetail(detailWith('ESKI-SIP-1042', '7'), ID)
    expect(decoded?.draft.legacyOrderNo).toBe('ESKI-SIP-1042')
    expect(decoded?.lines[0].legacyLineNo).toBe('7')
    const normal = decodeDraftDetail(detailWith(undefined, undefined), ID)
    expect(normal).not.toBeNull()
    expect(normal?.draft.legacyOrderNo).toBeUndefined()
    expect(normal?.lines[0].legacyLineNo).toBeUndefined()
  })

  it('refuses a blank, too long or non-text old number (off-contract)', () => {
    expect(decodeDraftDetail(detailWith('', undefined), ID)).toBeNull()
    expect(decodeDraftDetail(detailWith('X'.repeat(65), undefined), ID)).toBeNull()
    expect(decodeDraftDetail(detailWith(undefined, ''), ID)).toBeNull()
    expect(decodeDraftDetail(detailWith(undefined, '9'.repeat(33)), ID)).toBeNull()
    expect(decodeDraftDetail(detailWith(undefined, 7), ID)).toBeNull()
  })

  it('places the server refusal of an old number on its own field', () => {
    const sent = [{ lineId: 'l-1' }, { lineId: 'l-2' }]
    expect(formFieldForServerPath('legacyOrderNo', sent)).toBe(ORDER_FIELD.legacyOrderNo)
    expect(formFieldForServerPath('lines[1].legacyLineNo', sent)).toBe(lineFieldId('l-2', 'legacyLineNo'))
  })
})
