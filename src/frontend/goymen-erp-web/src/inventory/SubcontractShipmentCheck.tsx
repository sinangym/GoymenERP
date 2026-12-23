import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome } from '../shell/uiState'
import { Field } from '../ui/Field'
import type { SubcontractShipment } from './subcontractShipmentApi'
import type { ExcessStatement, useSubcontractShipment } from './subcontractShipmentQuery'
import { TRANSFER_DISPATCH_TEXT as T } from './transferDispatchText'

const refusal = (body: unknown) => {
  const code = body !== null && typeof body === 'object' && 'code' in body && typeof body.code === 'string' ? body.code : null
  return code !== null && Object.hasOwn(T.refusedByCode, code) ? T.refusedByCode[code]! : null
}

export function SubcontractShipmentCheck({ query, statement, onChange }: {
  readonly query: ReturnType<typeof useSubcontractShipment>; readonly statement: ExcessStatement; readonly onChange: (value: ExcessStatement) => void
}) {
  if (query.isFetching) return <StateBlock subject={T.shipmentSubject} state={{ kind: 'initial-loading' }} />
  if (query.data?.type === 'ok-single') return <Figures shipment={query.data.data} statement={statement} onChange={onChange} />
  const reason = query.data?.type === 'http' ? refusal(query.data.body) : null
  return reason !== null ? <p role="alert">{reason}</p>
    : <StateBlock subject={T.shipmentSubject} state={classifyOutcome(query.data ?? { type: 'malformed' })} onRetry={() => void query.refetch()} />
}

function Figures({ shipment, statement, onChange }: {
  readonly shipment: SubcontractShipment; readonly statement: ExcessStatement; readonly onChange: (value: ExcessStatement) => void
}) {
  const coils = shipment.labels.filter((label) => label.isWholeCoil)
  return <>
    <table><caption>{T.shipmentCaption}</caption>
      <thead><tr><th>{T.shipmentProduct}</th><th>{T.shipmentOrdered}</th><th>{T.shipmentPrevious}</th><th>{T.shipmentRemaining}</th><th>{T.shipmentSending}</th><th>{T.shipmentExcess}</th></tr></thead>
      <tbody>{shipment.products.map((row) => <tr key={row.productId}><td>{row.productId}</td><td>{row.orderedKg}</td><td>{row.previouslySentKg}</td>
        <td>{row.remainingKg}</td><td>{row.sendingKg}</td><td>{row.excessKg}</td></tr>)}</tbody></table>
    {shipment.outcome === 'WithinOrder' ? <p role="status">{T.shipmentWithin}</p>
      : shipment.outcome === 'OrderRevisionRequired' ? <p role="alert">{T.shipmentRevision(shipment.excessKg)}</p> : <>
        <p role="alert">{T.shipmentCoils(shipment.excessKg)}</p>
        <ul>{coils.map((coil) => <li key={coil.labelId}>{T.shipmentCoil(coil.coilNumber ?? '', coil.kilograms)}</li>)}</ul>
        <label><input type="checkbox" checked={statement.unavoidable} onChange={(event) => onChange({ ...statement, unavoidable: event.currentTarget.checked })} /> {T.excessUnavoidable}</label>
        <label><input type="checkbox" checked={statement.separable} onChange={(event) => onChange({ ...statement, separable: event.currentTarget.checked })} /> {T.excessSeparable}</label>
        <Field label={T.excessReason}>{(control) => <textarea {...control} maxLength={500} value={statement.reason}
          onChange={(event) => onChange({ ...statement, reason: event.currentTarget.value })} />}</Field>
      </>}
  </>
}
