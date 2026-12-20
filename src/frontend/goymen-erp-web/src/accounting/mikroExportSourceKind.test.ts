/**
 * İP-17 K1d review P3: the screen's receipt source kind is the backend's `NormalJournalSourceKindsV1.RecordedManualReceipt`
 * (src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Application/ApprovedNormalJournalSourceBindingV1.cs:9), pinned
 * by its TEXT so a backend rename turns this red, and the "Kaynak belgeyi aç" path is the finance receipt detail helper's.
 * NOT_ENV.
 */

import { describe, expect, it } from 'vitest'
import { RECEIPT_SOURCE_KIND, sourceTarget, type MikroRowDetail } from './mikroExportContract'
import { receiptDetailPath } from '../finance/capabilities'

const nodeProcess = (globalThis as unknown as {
  readonly process: { readonly cwd: () => string; readonly getBuiltinModule: (name: string) => unknown }
}).process
const fs = nodeProcess.getBuiltinModule('node:fs') as { readFileSync(path: string, encoding: 'utf8'): string }
const path = nodeProcess.getBuiltinModule('node:path') as { resolve(...segments: string[]): string }
const kindsText = fs.readFileSync(
  path.resolve(
    nodeProcess.cwd(),
    '../../backend/Modules/Accounting/GoymenERP.Modules.Accounting.Application/ApprovedNormalJournalSourceBindingV1.cs',
  ),
  'utf8',
)

describe('Mikro aktarım receipt source kind (K1d review P3)', () => {
  it('is the backend RecordedManualReceipt constant', () => {
    const kinds = kindsText.slice(kindsText.indexOf('public static class NormalJournalSourceKindsV1'))
    const match = /public const string RecordedManualReceipt = "([^"]+)";/.exec(kinds)
    expect(match?.[1]).toBe(RECEIPT_SOURCE_KIND)
    expect(RECEIPT_SOURCE_KIND).toBe('finance.manual-receipt.recorded.v1')
  })

  it('opens the source through the finance receipt detail path', () => {
    const sourceId = 'b3000000-0000-4000-8000-000000000001'
    const item = {
      row: { status: 'Queued', queueReason: 'counterparty_unresolved' },
      source: { postingPurpose: 'finance-receipt', sourceId, documentKind: null, documentNo: null, sourceKind: RECEIPT_SOURCE_KIND },
    } as unknown as MikroRowDetail
    expect(sourceTarget(item, true)).toEqual({ kind: 'link', path: receiptDetailPath(sourceId) })
  })
})
