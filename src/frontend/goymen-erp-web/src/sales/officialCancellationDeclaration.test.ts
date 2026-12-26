import { describe, expect, it } from 'vitest'
import { declarationPath, decodeCancellationDeclaration } from './officialCancellationDeclarationApi'

const id = '6f9619ff-8b86-4d01-b42d-00cf4fc964ff'
const invoice = '0c2d5b0e-6f2a-4a53-9d40-1d5a0f3a9b11'
const wire = { declarationId: id, invoiceId: invoice, kind: 'Normal', officialInvoiceNo: 'SENTETIK', ettn: id,
  cancelledOn: '2026-12-23', documentReference: 'SENTETIK-DOC', status: 'Entered', version: '1', enteredBy: 'SENTETIK',
  enteredAtUtc: '2026-12-24T09:00:00+00:00', viewerEntered: true }

describe('official cancellation declaration wire', () => {
  it('reads the declaration of the asked invoice only', () => {
    expect(decodeCancellationDeclaration(wire, invoice)).toMatchObject({ status: 'Entered', viewerEntered: true, cancelledOn: '2026-12-23' })
    expect(decodeCancellationDeclaration(wire, id)).toBeNull()
  })
  it('refuses an unknown status or a missing document', () => {
    expect(decodeCancellationDeclaration({ ...wire, status: 'Approved' })).toBeNull()
    expect(decodeCancellationDeclaration({ ...wire, documentReference: '' })).toBeNull()
  })
  it('uses the subcontract invoice route for a subcontract invoice', () => {
    expect(declarationPath('Subcontract', invoice)).toBe(`/sales/subcontract-service-invoices/${invoice}/official-cancellation-declaration`)
  })
})
