import { useId, useState, type FormEvent, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { fetchServiceOrders } from '../purchasing/serviceOrderApi'
import { SERVICE_ORDER_CAPABILITY } from '../purchasing/serviceOrderContract'
import { poolNotice, usePoolAttempt } from '../sales/poolAttempt'
import { isDateOnly, parseDecimalInput, parseQuantityInput } from '../sales/wirePrimitives'
import type { ManufacturingProcess } from '../settings/manufacturingProfileContract'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { hasCapability } from '../shell/shellState'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { SearchPicker } from '../ui/SearchPicker'
import type { ProductStockCandidate } from './contract'
import { ProductNameText } from './ProductNameText'
import styles from './inventory.module.css'
import { fetchProcessingProducts, fetchProcessings, fetchWaitingProcessings, PROCESSES, PROCESSING_ACCOUNT_CLASSES, PROCESSING_APPROVE_CAPABILITY,
  PROCESSING_OUTPUT_CLASSES, PROCESSING_WRITE_CAPABILITY, processingCommandPath, sendProcessingCommand, type Processing, type ProcessingAccountClass,
  type ProcessingCommand, type ProcessingDone, type ProcessingMaterial, type ProcessingOutputClass, type RecordProcessing, type ServiceInvoiceLine } from './subcontractProcessingApi'
import { SUBCONTRACT_PROCESSING_TEXT as T } from './subcontractProcessingText'
import { fetchTransferPlanDestinations, type TransferPlanDestination } from './transferPlanApi'

/** One read of the section; an answer that says who may no longer read goes to the shell. */
function useRead<T>(key: readonly unknown[], enabled: boolean, ask: (signal: AbortSignal) => Promise<ViewOutcome<T>>) {
  const boundary = useAuthBoundary()
  return useQuery({ queryKey: ['subcontract-processing', ...key], enabled, retry: false, queryFn: async ({ signal }) => {
    const security = boundary.capture()
    const outcome = await ask(signal)
    if (outcome.type === 'http') boundary.report(outcome.status, security)
    return outcome
  } })
}

type Send = (command: ProcessingCommand) => void

/** URT-D127: our material came back from a subcontractor as other goods: record it, decide its loss, take it back, link its invoice. */
export function SubcontractProcessingSection({ companyId, namespace }: { readonly companyId: string; readonly namespace: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const id = useId()
  const canWrite = hasCapability(shell, PROCESSING_WRITE_CAPABILITY)
  const canApprove = hasCapability(shell, PROCESSING_APPROVE_CAPABILITY)
  const canList = hasCapability(shell, SERVICE_ORDER_CAPABILITY.list)
  const [orderId, setOrderId] = useState('')
  const [recorded, setRecorded] = useState(0)
  const scope = [namespace, companyId, shell.routeEntryGeneration] as const
  const waiting = useRead([...scope, 'waiting'], canApprove, (signal) => fetchWaitingProcessings(companyId, signal))
  const orders = useRead([...scope, 'orders'], (canWrite || canApprove) && canList, (signal) => fetchServiceOrders(companyId, signal))
  const detail = useRead([...scope, 'order', orderId], orderId !== '', (signal) => fetchProcessings(companyId, orderId, signal))
  // One command at a time: while an answer is missing nothing else of this section can be sent.
  const attempt = usePoolAttempt<ProcessingCommand, ProcessingDone>('inventory.subcontract-processing', async (snapshot) => {
    const security = boundary.capture()
    const outcome = await sendProcessingCommand(snapshot.payload, { companyId: snapshot.companyId, idempotencyKey: snapshot.key })
    if (outcome.type === 'http') boundary.report(outcome.status, security)
    return outcome
  }, (next) => {
    if (next.phase !== 'completed') return
    if (next.result.kind === 'record') setRecorded((value) => value + 1)
    if (canApprove) void waiting.refetch()
    if (orderId !== '') void detail.refetch()
  }, { values: null })
  if (!canWrite && !canApprove) return null

  const send: Send = (command) => {
    if (attempt.frozen) return
    if (attempt.state.phase === 'completed' || attempt.state.phase === 'failed') attempt.reset()
    attempt.submit(processingCommandPath(command), command)
  }
  const notice = poolNotice(attempt.state, { noun: T.subject, onRecord: true, blockedChange: attempt.blockedChange, completed: T.done })
  const refusal = attempt.state.phase === 'failed' && attempt.state.unresolvedSince === undefined ? T.refusal(attempt.state.problem?.code) : null
  const choices = orders.data?.type === 'ok-single' ? orders.data.data.filter((order) => order.kind === 'OwnMaterialSubcontract' && order.status === 'Approved') : null
  const view = detail.data?.type === 'ok-single' ? detail.data.data : null
  const actions = { canWrite, canApprove, frozen: attempt.frozen, send }

  return <section aria-labelledby={id} className={styles.supplySection}>
    <h2 id={id}>{T.heading}</h2><p>{T.help}</p>
    {refusal !== null ? <p role="alert">{refusal}</p> : notice === null ? null : <p role={notice.role}>{notice.message}</p>}
    {notice?.offerRetry && attempt.state.phase !== 'idle' ? <><p>{T.about(attempt.state.snapshot.payload.name)}</p>
      <div className={styles.actions}><Button type="button" onClick={attempt.retry}>{T.retry}</Button><Button type="button" onClick={attempt.leave}>{T.leave}</Button></div></> : null}
    {!canApprove ? null : <><h3>{T.waitingHeading}</h3>
      {waiting.data?.type !== 'ok-single' ? <StateBlock subject={T.waitingSubject} onRetry={() => void waiting.refetch()}
        state={waiting.isPending ? { kind: 'initial-loading' } : classifyOutcome(waiting.data ?? { type: 'malformed' })} />
        : waiting.data.data.length === 0 ? <p>{T.waitingNone}</p> : <ProcessingTable caption={T.waitingHeading} items={waiting.data.data} {...actions} />}</>}
    {!canList ? <p>{T.noOrderRead}</p>
      : choices === null ? <StateBlock subject={T.orderSubject} onRetry={() => void orders.refetch()}
        state={orders.isPending ? { kind: 'initial-loading' } : classifyOutcome(orders.data ?? { type: 'malformed' })} />
        : choices.length === 0 ? <p>{T.noOrders}</p>
          : <Field label={T.order}>{(control) => <select {...control} value={orderId} disabled={attempt.frozen} onChange={(event) => setOrderId(event.target.value)}>
            <option value="">{T.choose}</option>
            {choices.map((order) => <option key={order.orderId} value={order.orderId}>{order.documentNumber} · {order.businessDate}</option>)}
          </select>}</Field>}
    {orderId === '' ? null : view === null ? <StateBlock subject={T.subject} onRetry={() => void detail.refetch()}
      state={detail.isPending ? { kind: 'initial-loading' } : classifyOutcome(detail.data ?? { type: 'malformed' })} /> : <>
      {view.hasOtherGoods ? <p role="status">{T.otherGoods}</p> : null}
      {view.processings.length === 0 ? <p>{T.listNone}</p> : <ProcessingTable caption={T.listCaption} items={view.processings} {...actions} />}
      {!canWrite ? null : <>
        {view.serviceInvoices === null ? null
          : <ServiceInvoiceForm key={`${orderId}:${view.serviceInvoices.filter((line) => line.isLinked).length}`} orderId={orderId} lines={view.serviceInvoices} items={view.processings} frozen={attempt.frozen} send={send} />}
        <h3>{T.materialHeading}</h3>
        {view.materials.length === 0 ? <p>{T.materialNone}</p>
          : <RecordForm key={`${orderId}:${recorded}`} companyId={companyId} scope={scope} orderId={orderId} materials={view.materials} frozen={attempt.frozen} send={send} />}
      </>}
    </>}
  </section>
}

function ProcessingTable({ caption, items, canWrite, canApprove, frozen, send }: {
  readonly caption: string; readonly items: readonly Processing[]; readonly canWrite: boolean; readonly canApprove: boolean; readonly frozen: boolean; readonly send: Send
}) {
  return <div className={styles.tableWrap}><table><caption>{caption}</caption>
    <thead><tr>{[T.document, T.process, T.receivedOn, T.input, T.good, T.scrap, T.lossColumn, T.status, T.cost, T.action].map((name) => <th key={name} scope="col">{name}</th>)}</tr></thead>
    <tbody>{items.map((item) => <tr key={item.processingId}>
      <th scope="row">{item.documentNumber}</th><td>{T.processName(item.process)}</td><td>{item.receivedOn}</td>
      <td>{T.kg(item.inputKg)}</td><td>{T.kg(item.outputKg)}</td><td>{T.kg(item.scrapKg)}</td>
      <td>{T.lossOf(item.lossKg, item.lossPercent)}{item.lossReason === null ? null : <><br />{item.lossReason}</>}
        {item.status === 'Pending' ? <><br />{T.tolerance(item.tolerancePercent)}</> : null}</td>
      <td>{T.statusName(item.status)}{item.closingReason === null ? null : <><br />{item.closingReason}</>}</td>
      <td>{item.status !== 'Recorded' ? '—' : item.cost === null ? T.costHidden : T.costLines(item.cost).map((line) => <div key={line}>{line}</div>)}</td>
      <td>{item.status === 'Pending' && canApprove
        ? item.isOwnRecord ? T.ownRecord : <ReasonActions name={item.documentNumber} frozen={frozen} actions={[
          [T.approve, (reason) => send({ kind: 'decide', name: item.documentNumber, processingId: item.processingId, body: { approve: true, reason } })],
          [T.reject, (reason) => send({ kind: 'decide', name: item.documentNumber, processingId: item.processingId, body: { approve: false, reason } })]]} />
        : item.status === 'Recorded' && canWrite && item.cost?.status !== 'Recorded' ? <ReasonActions name={item.documentNumber} frozen={frozen} actions={[
          [T.reverse, (reason) => send({ kind: 'reverse', name: item.documentNumber, processingId: item.processingId, body: { reason } })]]} /> : null}</td>
    </tr>)}</tbody></table></div>
}

function ReasonActions({ name, frozen, actions }: {
  readonly name: string; readonly frozen: boolean; readonly actions: readonly (readonly [string, (reason: string) => void])[]
}) {
  const [reason, setReason] = useState('')
  return <><input aria-label={`${name} · ${T.reason}`} placeholder={T.reason} maxLength={1000} value={reason} disabled={frozen} onChange={(event) => setReason(event.target.value)} />
    {actions.map(([label, act]) => <Button key={label} type="button" aria-label={`${name} · ${label}`} disabled={frozen || reason.trim() === ''}
      onClick={() => act(reason.trim())}>{label}</Button>)}</>
}

function Choice({ checked, onChange, disabled, children }: {
  readonly checked: boolean; readonly onChange: (checked: boolean) => void; readonly disabled?: boolean; readonly children: ReactNode
}) {
  return <label><input type="checkbox" checked={checked} disabled={disabled} onChange={(event) => onChange(event.target.checked)} /> {children}</label>
}

const toggled = (ids: readonly string[], id: string, on: boolean) => on ? [...ids, id] : ids.filter((item) => item !== id)

function ServiceInvoiceForm({ orderId, lines, items, frozen, send }: {
  readonly orderId: string; readonly lines: readonly ServiceInvoiceLine[]; readonly items: readonly Processing[]; readonly frozen: boolean; readonly send: Send
}) {
  const [invoiceIds, setInvoiceIds] = useState<readonly string[]>([])
  const [returnIds, setReturnIds] = useState<readonly string[]>([])
  const open = lines.filter((line) => !line.isLinked)
  const returns = items.filter((item) => item.status === 'Recorded' && item.cost !== null && item.cost.service === null)
  return <fieldset disabled={frozen}><legend>{T.linkHeading}</legend>
    {open.length === 0 ? <p>{T.linkNoInvoice}</p> : returns.length === 0 ? <p>{T.linkNoReturn}</p> : <><p>{T.linkHelp}</p>
      {open.map((line) => <div key={line.invoiceLineId}><Choice checked={invoiceIds.includes(line.invoiceLineId)} disabled={line.isShared}
        onChange={(on) => setInvoiceIds(toggled(invoiceIds, line.invoiceLineId, on))}>
        {T.invoiceLine(line.invoiceDate, line.lineNo, line.netTl)}{line.isShared ? ` — ${T.invoiceShared}` : ''}</Choice></div>)}
      {returns.map((item) => <div key={item.processingId}><Choice checked={returnIds.includes(item.processingId)}
        onChange={(on) => setReturnIds(toggled(returnIds, item.processingId, on))}>{T.returnChoice(item.documentNumber, item.outputKg)}</Choice></div>)}
      <Button type="button" disabled={invoiceIds.length === 0 || returnIds.length === 0} onClick={() => send({ kind: 'link',
        name: returns.filter((item) => returnIds.includes(item.processingId)).map((item) => item.documentNumber).join(', '),
        body: { subcontractOrderId: orderId, invoiceLineIds: invoiceIds, processingIds: returnIds } })}>{T.link}</Button></>}
  </fieldset>
}

interface InputDraft { readonly used: boolean; readonly kg: string; readonly pieces: string }
interface OutputDraft {
  readonly key: string; readonly outputClass: ProcessingOutputClass; readonly product: ProductStockCandidate | null; readonly labelCode: string; readonly kg: string
  readonly pieces: string; readonly heat: string; readonly coil: string; readonly accountClass: ProcessingAccountClass | ''
}
const newOutput = (product: ProductStockCandidate | null = null): OutputDraft => ({ key: crypto.randomUUID(), outputClass: 'GoodProduct', product, labelCode: '', kg: '',
  pieces: '', heat: '', coil: '', accountClass: '' })
const orNull = (value: string) => value.trim() === '' ? null : value.trim()
const countOf = (value: string): number | null | undefined => value.trim() === '' ? null : /^[1-9]\d{0,8}$/.test(value.trim()) ? Number(value.trim()) : undefined

function RecordForm({ companyId, scope, orderId, materials, frozen, send }: {
  readonly companyId: string; readonly scope: readonly unknown[]; readonly orderId: string; readonly materials: readonly ProcessingMaterial[]
  readonly frozen: boolean; readonly send: Send
}) {
  const [inputs, setInputs] = useState<Readonly<Record<string, InputDraft>>>({})
  const [outputs, setOutputs] = useState<readonly OutputDraft[]>(() => [newOutput()])
  const [documentNumber, setDocumentNumber] = useState('')
  const [process, setProcess] = useState<ManufacturingProcess | ''>('')
  const [receivedOn, setReceivedOn] = useState('')
  const [location, setLocation] = useState<TransferPlanDestination | null>(null)
  const [locationTerm, setLocationTerm] = useState('')
  const [productTerm, setProductTerm] = useState('')
  const [loss, setLoss] = useState('0')
  const [lossReason, setLossReason] = useState('')
  const [error, setError] = useState<string | null>(null)
  const dated = isDateOnly(receivedOn)
  const locations = useRead([...scope, 'locations', locationTerm], true, (signal) => fetchTransferPlanDestinations(companyId, orNull(locationTerm), signal))
  const products = useRead([...scope, 'products', receivedOn, productTerm], dated, (signal) => fetchProcessingProducts(companyId, receivedOn, productTerm, signal))
  // The goods enter one of our own places, never a subcontractor's.
  const places = locations.data?.type === 'ok-single' ? locations.data.data.items.filter((item) => item.custodianKind === 'Company') : null
  const offered = products.data?.type === 'ok-single' ? products.data.data.items : null
  const failed = (data: ViewOutcome<unknown> | undefined) => data !== undefined && data.type !== 'ok-single'
  const draftOf = (label: ProcessingMaterial): InputDraft => inputs[label.labelId] ?? { used: false, kg: label.quantityKg.replace('.', ','), pieces: label.pieceCount?.toString() ?? '' }
  const changeInput = (label: ProcessingMaterial, patch: Partial<InputDraft>) => setInputs((current) => ({ ...current, [label.labelId]: { ...draftOf(label), ...patch } }))
  const changeOutput = (key: string, patch: Partial<OutputDraft>) => setOutputs((current) => current.map((item) => item.key === key ? { ...item, ...patch } : item))

  function payload(): RecordProcessing | string {
    if (orNull(documentNumber) === null || process === '' || !dated || location === null) return T.headerRequired
    const wireInputs: RecordProcessing['inputs'][number][] = []
    for (const label of materials) {
      const draft = draftOf(label)
      if (!draft.used) continue
      const kg = parseQuantityInput(draft.kg)
      const pieceCount = label.pieceCount === null ? null : countOf(draft.pieces)
      if (!kg.ok) return T.materialRequired
      if (pieceCount === undefined || (label.pieceCount !== null && pieceCount === null)) return T.piecesInvalid
      wireInputs.push({ labelId: label.labelId, expectedLabelVersion: label.labelVersion, quantityKg: kg.value, pieceCount })
    }
    if (wireInputs.length === 0) return T.materialRequired
    const wireOutputs: RecordProcessing['outputs'][number][] = []
    const codes = new Set<string>()
    for (const [index, item] of outputs.entries()) {
      const kg = parseQuantityInput(item.kg)
      const code = orNull(item.labelCode)
      const pieceCount = countOf(item.pieces)
      if (item.product === null || code === null || codes.has(code.toUpperCase()) || !kg.ok) return T.outputRequired(index)
      if (pieceCount === undefined) return T.piecesInvalid
      codes.add(code.toUpperCase())
      wireOutputs.push({ outputClass: item.outputClass, productId: item.product.productId, productVersion: item.product.productVersion, labelCode: code, quantityKg: kg.value,
        pieceCount, heatNumber: orNull(item.heat), coilNumber: orNull(item.coil), accountClass: item.outputClass === 'Scrap' || item.accountClass === '' ? null : item.accountClass })
    }
    const lossKg = parseDecimalInput(loss)
    if (!lossKg.ok || (lossKg.value !== '0' && orNull(lossReason) === null)) return T.lossRequired
    return { processingId: crypto.randomUUID(), subcontractOrderId: orderId, documentNumber: documentNumber.trim(), process, receivedOn, locationId: location.locationId,
      inputs: wireInputs, outputs: wireOutputs, lossKg: lossKg.value, lossReason: lossKg.value === '0' ? null : orNull(lossReason) }
  }
  function submit(event: FormEvent) {
    event.preventDefault()
    if (frozen) return
    const body = payload()
    setError(typeof body === 'string' ? body : null)
    if (typeof body !== 'string') send({ kind: 'record', name: body.documentNumber, body })
  }

  const placeName = (item: TransferPlanDestination) => `${item.siteCode} / ${item.locationCode} - ${item.locationName}`
  return <form className={styles.form} onSubmit={submit} noValidate><fieldset disabled={frozen}><legend>{T.subject}</legend>
    <div className={styles.tableWrap}><table><caption>{T.materialCaption}</caption>
      <thead><tr>{[T.label, T.product, T.there, T.used, T.pieces].map((name) => <th key={name} scope="col">{name}</th>)}</tr></thead>
      <tbody>{materials.map((label) => { const draft = draftOf(label); return <tr key={label.labelId}>
        <th scope="row"><Choice checked={draft.used} onChange={(used) => changeInput(label, { used })}>{T.wasUsed(label.labelCode)}</Choice></th>
        <td><ProductNameText companyId={companyId} productId={label.productId} /></td><td>{T.kg(label.quantityKg)}</td>
        <td><input aria-label={T.usedOf(label.labelCode)} inputMode="decimal" value={draft.kg} disabled={!draft.used} onChange={(event) => changeInput(label, { kg: event.target.value })} /></td>
        <td>{label.pieceCount === null ? '—' : <input aria-label={T.piecesOf(label.labelCode)} inputMode="numeric" value={draft.pieces} disabled={!draft.used}
          onChange={(event) => changeInput(label, { pieces: event.target.value })} />}</td></tr> })}</tbody></table></div>
    <Field label={T.document}>{(control) => <input {...control} maxLength={64} value={documentNumber} onChange={(event) => setDocumentNumber(event.target.value)} />}</Field>
    <Field label={T.process}>{(control) => <select {...control} value={process} onChange={(event) => setProcess(event.target.value as ManufacturingProcess | '')}>
      <option value="">{T.choose}</option>{PROCESSES.map((value) => <option key={value} value={value}>{T.processName(value)}</option>)}</select>}</Field>
    <Field label={T.receivedOn}>{(control) => <input {...control} type="date" value={receivedOn} onChange={(event) => {
      // A product is offered for the day of the return; another day asks again.
      setReceivedOn(event.target.value); setOutputs((current) => current.map((item) => ({ ...item, product: null })))
    }} />}</Field>
    <Field label={T.location}>{(control) => <SearchPicker control={control} options={places?.map((item) => ({ key: item.locationId, label: placeName(item) })) ?? null}
      loading={locations.isFetching} selectedKey={location?.locationId ?? ''} selectedLabel={location === null ? null : placeName(location)} disabled={frozen} maxLength={100}
      onSelect={(key) => setLocation(places?.find((item) => item.locationId === key) ?? null)} onSearch={setLocationTerm}
      text={{ listLabel: T.locationList, empty: T.locationEmpty, loading: T.listLoading, count: T.locationCount }} />}</Field>
    {failed(locations.data) || failed(products.data) ? <p role="alert">{T.listFailed}</p> : null}
    <h4>{T.outputs}</h4>{dated ? null : <p>{T.productNeedsDate}</p>}
    {outputs.map((item, index) => <section className={styles.lineCard} key={item.key} aria-label={T.output(index)}><h5>{T.output(index)}</h5>
      <Field label={T.outputClass}>{(control) => <select {...control} value={item.outputClass} onChange={(event) => changeOutput(item.key, { outputClass: event.target.value as ProcessingOutputClass })}>
        {PROCESSING_OUTPUT_CLASSES.map((value) => <option key={value} value={value}>{T.outputClassName(value)}</option>)}</select>}</Field>
      <Field label={T.outputProduct}>{(control) => <SearchPicker control={control} options={offered?.map((product) => ({ key: product.productId, label: `${product.code} - ${product.name}` })) ?? null}
        loading={products.isFetching} selectedKey={item.product?.productId ?? ''} selectedLabel={item.product === null ? null : `${item.product.code} - ${item.product.name}`}
        disabled={frozen || !dated} maxLength={200} onSelect={(key) => changeOutput(item.key, { product: offered?.find((product) => product.productId === key) ?? null })}
        onSearch={setProductTerm} text={{ listLabel: T.productList, empty: T.productEmpty, loading: T.listLoading, count: T.productCount }} />}</Field>
      <Field label={T.labelCode}>{(control) => <input {...control} maxLength={64} value={item.labelCode} onChange={(event) => changeOutput(item.key, { labelCode: event.target.value })} />}</Field>
      <Field label={T.weighedKg}>{(control) => <input {...control} inputMode="decimal" value={item.kg} onChange={(event) => changeOutput(item.key, { kg: event.target.value })} />}</Field>
      <Field label={T.pieces}>{(control) => <input {...control} inputMode="numeric" value={item.pieces} onChange={(event) => changeOutput(item.key, { pieces: event.target.value })} />}</Field>
      <Field label={T.heat}>{(control) => <input {...control} maxLength={64} value={item.heat} onChange={(event) => changeOutput(item.key, { heat: event.target.value })} />}</Field>
      <Field label={T.coil}>{(control) => <input {...control} maxLength={64} value={item.coil} onChange={(event) => changeOutput(item.key, { coil: event.target.value })} />}</Field>
      {item.outputClass === 'Scrap' ? null : <Field label={T.accountClass}>{(control) => <select {...control} value={item.accountClass}
        onChange={(event) => changeOutput(item.key, { accountClass: event.target.value as ProcessingAccountClass | '' })}>
        <option value="">{T.accountClassNone}</option>{PROCESSING_ACCOUNT_CLASSES.map((value) => <option key={value} value={value}>{T.accountClassName(value)}</option>)}</select>}</Field>}
      {outputs.length === 1 ? null : <Button type="button" onClick={() => setOutputs((current) => current.filter((other) => other.key !== item.key))}>{T.removeOutput}</Button>}
    </section>)}
    <Button type="button" disabled={outputs.length >= 100} onClick={() => setOutputs((current) => [...current, newOutput(current.at(-1)?.product ?? null)])}>{T.addOutput}</Button>
    <Field label={T.loss} help={T.lossHelp}>{(control) => <input {...control} inputMode="decimal" value={loss} onChange={(event) => setLoss(event.target.value)} />}</Field>
    <Field label={T.lossReason}>{(control) => <input {...control} maxLength={1000} value={lossReason} onChange={(event) => setLossReason(event.target.value)} />}</Field>
    {error === null ? null : <p role="alert">{error}</p>}
    <div className={styles.actions}><Button type="submit" variant="primary">{T.save}</Button></div>
  </fieldset></form>
}
