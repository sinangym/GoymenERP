/**
 * Several outputs of one order recorded together (`POST …/outputs/batch`): one roll, time and place for the list, one row per
 * new label. The server records every row or none, and names the row it refused. Same rules as the single output form beside
 * it: owner and custodian come from this order's own issue of the roll, kilograms and pieces are typed and never derived from
 * each other, and an attempt with an unknown outcome is frozen and only re-sent unchanged, so a second press records nothing twice.
 */
import { useEffect, useRef, useState } from 'react'
import { useShellDispatch } from '../shell/shellContext'
import { StateBlock } from '../shell/StateBlock'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { Button } from '../ui/Button'
import { recordOutputs, type FactFailure, type FactUnknown } from './commandApi'
import { newCommandId } from './commandId'
import {
  INVENTORY_OUTPUT_CLASSES,
  OUTPUT_ACCOUNT_CLASSES,
  OUTPUT_BATCH_MAXIMUM_ROWS,
  REMNANT_CLASSIFICATIONS,
  countsPieces,
  outputLineKey,
  type InventoryOutputClass,
  type OutputAccountClass,
  type OutputBatchSnapshot,
  type ProductionOrderView,
  type RemnantClassification,
} from './contract'
import { IssuedOwnershipFacts } from './IssuedOwnershipFacts'
import { ownershipRefusal } from './issuedOwnership'
import {
  FACT_FORM_TEXT,
  INPUT_INVENTORY_TEXT,
  OUTPUT_ACCOUNT_CLASS_LABEL,
  OUTPUT_CLASS_LABEL,
  OUTPUT_INVENTORY_TEXT,
  REMNANT_CLASSIFICATION_LABEL,
  ROLL_REQUIRED,
  TIME_REQUIRED,
} from './manufacturingText'
import {
  emptyOutputBatchForm,
  newOutputBatchRow,
  readOutputBatchRows,
  selectableOutputLines,
  type OutputBatchForm,
  type OutputBatchRow,
} from './outputBatchForm'
import { OUTPUT_BATCH_TEXT as T, outputBatchFailureText } from './outputBatchText'
import { useOutputReferences, useParentRollLabel } from './outputFormReads'
import { factTiming } from './outputFormValues'
import { recallPendingOutputBatch, releasePendingOutputBatch, reservePendingOutputBatch } from './pendingOutputBatchStore'
import { RollOwnerNotice } from './RollOwnerNotice'
import { ROLL_OWNER_TEXT } from './rollOwnerText'
import styles from './OrderDetailPage.module.css'

const DIRTY_SCOPE = 'manufacturing.order.output-batch'

type Attempt =
  | { readonly phase: 'idle' }
  | { readonly phase: 'invalid'; readonly errors: readonly string[] }
  | { readonly phase: 'sending'; readonly snapshot: OutputBatchSnapshot }
  | { readonly phase: 'applied'; readonly replayed: boolean; readonly count: number }
  | { readonly phase: 'refused'; readonly failure: FactFailure; readonly field: string | undefined }
  | { readonly phase: 'unknown'; readonly snapshot: OutputBatchSnapshot; readonly unknown: FactUnknown }

interface Props {
  readonly order: ProductionOrderView
  readonly namespace: string
  readonly routeEntryGeneration: number
  readonly companyId: string
  /** The order screen's pending slot: a list with an unknown outcome outlives a remount under it. */
  readonly pendingKey: string | null
  readonly onRefresh: () => Promise<void>
}

export function OutputBatchSection(props: Props) {
  const pending = recallPendingOutputBatch(props.pendingKey) !== null
  const [opened, setOpened] = useState(pending)
  if (props.order.status !== 'Open' && !opened && !pending) return null
  return (
    <section aria-labelledby="mfg-batch-heading" className={styles.section} data-testid="output-batch">
      <h2 id="mfg-batch-heading">{T.heading}</h2>
      <p className={styles.help}>{T.help}</p>
      {opened ? <BatchBody {...props} onClose={() => setOpened(false)} /> : (
        <div className={styles.actions}><Button type="button" onClick={() => setOpened(true)}>{T.open}</Button></div>
      )}
    </section>
  )
}

function BatchBody({ order, namespace, routeEntryGeneration, companyId, pendingKey, onRefresh, onClose }: Props & {
  readonly onClose: () => void
}) {
  const boundary = useAuthBoundary()
  const shellDispatch = useShellDispatch()
  const [form, setForm] = useState<OutputBatchForm>(() => recallPendingOutputBatch(pendingKey)?.form ?? emptyOutputBatchForm())
  const [attempt, setAttempt] = useState<Attempt>(() => {
    const pending = recallPendingOutputBatch(pendingKey)
    return pending === null ? { phase: 'idle' } : { phase: 'unknown', snapshot: pending.snapshot, unknown: pending.unknown }
  })
  const [productSearch, setProductSearch] = useState('')
  const [locationSearch, setLocationSearch] = useState('')
  const [ownerQuestion, setOwnerQuestion] = useState(false)
  const [discardQuestion, setDiscardQuestion] = useState(false)
  const inFlight = useRef(false)
  const noticeRef = useRef<HTMLDivElement>(null)

  const { labelQuery, labelState, issuedOwnership, rollOwners, selectedOwner } = useParentRollLabel({
    companyId, order, parentRollId: form.parentRollId, readLabel: true, readOwners: true,
  })
  const ownership = issuedOwnership?.kind === 'ready' ? issuedOwnership.snapshot : null
  const timing = factTiming(form.occurredAt)
  const { productQuery, locationQuery, products, locations } = useOutputReferences({
    namespace, routeEntryGeneration, companyId, effectiveOn: timing?.effectiveOn ?? null, productSearch, locationSearch, enabled: true,
  })
  const lines = order.outputLines ?? []
  // URT-D124: only a slitting order's roll has a measured width.
  const slitting = order.process === 'Slitting'

  const unresolved = attempt.phase === 'sending' || attempt.phase === 'unknown'
  const frozen = unresolved || order.status !== 'Open'
  const dirty = unresolved || form.rows.length > 1 || form.parentRollId !== '' || form.occurredAt !== '' || form.locationId !== ''
    || form.rows.some((row) => row.product !== null || row.kg !== '' || row.labelCode !== '' || row.pieceCount !== '' || row.widthMm !== '')
  useEffect(() => {
    shellDispatch({ type: dirty ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: DIRTY_SCOPE })
  }, [dirty, shellDispatch])
  useEffect(() => () => shellDispatch({ type: 'DIRTY_CLEAR', scope: DIRTY_SCOPE }), [shellDispatch])
  useEffect(() => {
    if (attempt.phase !== 'idle' && attempt.phase !== 'sending') noticeRef.current?.focus()
  }, [attempt])

  const update = (patch: Partial<OutputBatchForm>) => {
    setOwnerQuestion(false)
    setAttempt({ phase: 'idle' })
    setForm((current) => ({ ...current, ...patch }))
  }
  const updateRow = (key: string, patch: Partial<OutputBatchRow>) =>
    update({ rows: form.rows.map((row) => row.key === key ? { ...row, ...patch } : row) })

  const send = async (snapshot: OutputBatchSnapshot, sent: OutputBatchForm) => {
    if (inFlight.current) return
    inFlight.current = true
    // A send from the unknown phase is the retry of a list that may already be recorded.
    const held = attempt.phase === 'unknown' ? attempt.unknown : null
    setAttempt({ phase: 'sending', snapshot })
    reservePendingOutputBatch(pendingKey, { snapshot, form: sent, unknown: { kind: 'aborted' } })
    const security = boundary.capture()
    const outcome = await recordOutputs(companyId, order.orderId, snapshot)
    inFlight.current = false
    const keep = (unknown: FactUnknown) => {
      reservePendingOutputBatch(pendingKey, { snapshot, form: sent, unknown })
      setAttempt({ phase: 'unknown', snapshot, unknown })
    }
    if (outcome.type === 'unknown') return keep(outcome.unknown)
    if (outcome.type === 'failed') {
      const kind = outcome.failure.kind
      if (kind === 'unauthenticated') boundary.report(401, security)
      if (kind === 'forbidden') boundary.report(403, security)
      // Answered before the recorded answer is looked up, so it says nothing about the first send of this list.
      if (held !== null && (kind === 'unauthenticated' || kind === 'forbidden' || kind === 'not-found' || kind === 'unsupported-media'))
        return keep(held)
      releasePendingOutputBatch(pendingKey, snapshot.idempotencyKey)
      setAttempt({ phase: 'refused', failure: outcome.failure, field: outcome.field })
      if (kind !== 'validation') await Promise.all([onRefresh(), labelQuery.refetch(), productQuery.refetch()])
      return
    }
    releasePendingOutputBatch(pendingKey, snapshot.idempotencyKey)
    setAttempt({ phase: 'applied', replayed: outcome.replayed, count: snapshot.rows.length })
    setForm(emptyOutputBatchForm())
    await onRefresh()
  }

  const record = (ownerConfirmed: boolean) => {
    setOwnerQuestion(false)
    if (frozen || inFlight.current) return
    const errors: string[] = []
    if (form.parentRollId === '') errors.push(ROLL_REQUIRED)
    else if (labelState?.kind !== 'ready') errors.push(INPUT_INVENTORY_TEXT.loadingRequired)
    else if (ownership === null) errors.push(ownershipRefusal(issuedOwnership))
    if (timing === null) errors.push(TIME_REQUIRED)
    if (form.locationId === '') errors.push(OUTPUT_INVENTORY_TEXT.locationRequired)
    if (form.initialBlock === '') errors.push(OUTPUT_INVENTORY_TEXT.blockRequired)
    if (rollOwners === 'loading') errors.push(ROLL_OWNER_TEXT.loading)
    // The product as the server publishes it now, so a corrected card's version is the one sent.
    const current = { ...form, rows: form.rows.map((row) => ({
      ...row, product: products?.items.find((item) => item.productId === row.product?.productId) ?? row.product })) }
    const read = readOutputBatchRows(current, lines, {
      slitting,
      occurredAtUtc: timing?.occurredAtUtc ?? '',
      labelVersion: labelState?.kind === 'ready' ? labelState.data.labelVersion : '',
      ownership: ownership ?? { ownerKind: 'Company', ownerId: '', custodianKind: 'Company', custodianId: '' },
    })
    errors.push(...read.errors)
    if (errors.length > 0) return setAttempt({ phase: 'invalid', errors })
    if (rollOwners === 'mixed' && !ownerConfirmed) return setOwnerQuestion(true)
    void send({ idempotencyKey: newCommandId(), expectedVersion: order.version, rows: read.rows }, form)
  }

  return (
    <>
      <div ref={noticeRef} tabIndex={-1}><AttemptNotice attempt={attempt} /></div>
      <div role="group" aria-label={T.header} className={styles.form}>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-roll">{FACT_FORM_TEXT.parentRoll}</label>
          <select id="mfg-batch-roll" value={form.parentRollId} disabled={frozen} aria-required="true"
            onChange={(event) => update({ parentRollId: event.target.value })}>
            <option value="">{FACT_FORM_TEXT.choose}</option>
            {order.rolls.map((roll) => <option key={roll.parentRollId} value={roll.parentRollId}>{roll.parentRollId}</option>)}
          </select>
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-time">{FACT_FORM_TEXT.time}</label>
          <input id="mfg-batch-time" type="datetime-local" value={form.occurredAt} disabled={frozen} aria-required="true"
            onChange={(event) => update({ occurredAt: event.target.value })} />
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-location-search">{OUTPUT_INVENTORY_TEXT.locationSearch}</label>
          <input id="mfg-batch-location-search" value={locationSearch} disabled={frozen}
            onChange={(event) => { setLocationSearch(event.target.value); update({ locationId: '' }) }} />
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-location">{OUTPUT_INVENTORY_TEXT.location}</label>
          <select id="mfg-batch-location" value={form.locationId} disabled={frozen || locations === null} aria-required="true"
            onChange={(event) => update({ locationId: event.target.value })}>
            <option value="">{FACT_FORM_TEXT.choose}</option>
            {locations?.items.map((location) => <option key={location.locationId} value={location.locationId}>
              {location.siteCode} / {location.locationCode} — {location.locationName}
            </option>)}
          </select>
          {locationQuery.isFetching ? <span role="status">{OUTPUT_INVENTORY_TEXT.locationLoading}</span> : null}
          {locationQuery.data !== undefined && locationQuery.data.type !== 'ok-single'
            ? <span role="alert">{OUTPUT_INVENTORY_TEXT.locationUnavailable}</span> : null}
          {locations?.searchWindowFull ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.moreMatches}</span> : null}
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-block">{OUTPUT_INVENTORY_TEXT.initialBlock}</label>
          <select id="mfg-batch-block" value={form.initialBlock} disabled={frozen} aria-required="true"
            onChange={(event) => update({ initialBlock: event.target.value as OutputBatchForm['initialBlock'] })}>
            <option value="">{FACT_FORM_TEXT.choose}</option>
            <option value="Free">{OUTPUT_INVENTORY_TEXT.blockFree}</option>
            <option value="Blocked">{OUTPUT_INVENTORY_TEXT.blockBlocked}</option>
          </select>
        </div>
        {ownership?.ownerKind === 'Company' && form.rows.some((row) => row.outputClass !== 'Scrap') ? (
          <div className={styles.control}>
            <label htmlFor="mfg-batch-account-class">{OUTPUT_INVENTORY_TEXT.accountClass}</label>
            <select id="mfg-batch-account-class" value={form.accountClass} disabled={frozen} aria-describedby="mfg-batch-account-class-help"
              onChange={(event) => update({ accountClass: event.target.value as '' | OutputAccountClass })}>
              <option value="">{OUTPUT_INVENTORY_TEXT.accountClassFromCard}</option>
              {OUTPUT_ACCOUNT_CLASSES.map((value) => <option key={value} value={value}>{OUTPUT_ACCOUNT_CLASS_LABEL[value]}</option>)}
            </select>
            <p id="mfg-batch-account-class-help" className={styles.help}>{OUTPUT_INVENTORY_TEXT.accountClassHelp}</p>
          </div>
        ) : null}
        {form.rows.some((row) => row.outputClass === 'UsableRemnant') ? (
          <div className={styles.control}>
            <label htmlFor="mfg-batch-remnant">{OUTPUT_INVENTORY_TEXT.remnantClassification}</label>
            <select id="mfg-batch-remnant" value={form.remnantClassification} disabled={frozen}
              onChange={(event) => update({ remnantClassification: event.target.value as RemnantClassification })}>
              {REMNANT_CLASSIFICATIONS.map((value) => <option key={value} value={value}>{REMNANT_CLASSIFICATION_LABEL[value]}</option>)}
            </select>
          </div>
        ) : null}
        <div className={styles.control}>
          <label htmlFor="mfg-batch-heat">{OUTPUT_INVENTORY_TEXT.heatNumber}</label>
          <input id="mfg-batch-heat" value={form.heatNumber} disabled={frozen}
            onChange={(event) => update({ heatNumber: event.target.value })} />
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-documents">{OUTPUT_INVENTORY_TEXT.documents}</label>
          <textarea id="mfg-batch-documents" value={form.requiredDocuments} disabled={frozen}
            onChange={(event) => update({ requiredDocuments: event.target.value })} />
        </div>
        <div className={styles.control}>
          <label htmlFor="mfg-batch-product-search">{OUTPUT_INVENTORY_TEXT.productSearch}</label>
          <input id="mfg-batch-product-search" value={productSearch} disabled={frozen}
            onChange={(event) => setProductSearch(event.target.value)} />
          {timing === null ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.effectiveOnRequired}</span> : null}
          {productQuery.isFetching ? <span role="status">{OUTPUT_INVENTORY_TEXT.productLoading}</span> : null}
          {productQuery.data !== undefined && productQuery.data.type !== 'ok-single'
            ? <span role="alert">{OUTPUT_INVENTORY_TEXT.productUnavailable}</span> : null}
          {products?.searchWindowFull ? <span className={styles.help}>{OUTPUT_INVENTORY_TEXT.moreMatches}</span> : null}
        </div>
      </div>
      {labelState !== null && labelState.kind !== 'ready'
        ? <StateBlock state={labelState} subject={INPUT_INVENTORY_TEXT.subject} onRetry={() => void labelQuery.refetch()} /> : null}
      {ownership !== null ? <IssuedOwnershipFacts snapshot={ownership} companyId={companyId} testId="output-batch-ownership" />
        : labelState?.kind === 'ready' ? <p role="alert" className={styles.noticeWarn}>{ownershipRefusal(issuedOwnership)}</p> : null}
      <p id="mfg-batch-rows-help" className={styles.help}>{T.kgHelp}</p>
      <div className={styles.tableWrap}>
        <table className={`${styles.table} ${styles.entryTable}`} aria-describedby="mfg-batch-rows-help">
          <caption>{T.caption}</caption>
          <thead>
            <tr>
              {[T.row, T.outputClass, ...(lines.length > 0 ? [T.outputLine] : []), T.product, T.labelCode, T.coilNumber, T.kg,
                ...(slitting ? [T.width] : []), T.pieceCount, T.action].map((name) => <th key={name} scope="col">{name}</th>)}
            </tr>
          </thead>
          <tbody>
            {form.rows.map((row, index) => {
              const number = index + 1
              const selectable = selectableOutputLines(lines, row.outputClass)
              const offered = products?.items ?? []
              const options = row.product === null || offered.some((item) => item.productId === row.product?.productId)
                ? offered : [row.product, ...offered]
              return (
                <tr key={row.key}>
                  <th scope="row">{number}</th>
                  <td>
                    <select aria-label={T.cell(number, T.outputClass)} value={row.outputClass} disabled={frozen}
                      onChange={(event) => updateRow(row.key, { outputClass: event.target.value as InventoryOutputClass, outputLine: '' })}>
                      {INVENTORY_OUTPUT_CLASSES.map((value) => <option key={value} value={value}>{OUTPUT_CLASS_LABEL[value]}</option>)}
                    </select>
                  </td>
                  {lines.length > 0 ? <td>
                    <select aria-label={T.cell(number, T.outputLine)} value={row.outputLine} disabled={frozen || selectable.length === 0}
                      onChange={(event) => updateRow(row.key, { outputLine: event.target.value })}>
                      <option value="">{FACT_FORM_TEXT.choose}</option>
                      {selectable.map((line) => <option key={outputLineKey(line)} value={outputLineKey(line)}>
                        {OUTPUT_INVENTORY_TEXT.outputLineLabel(line.kind, line.slitLineSequence, line.cutLineId)}
                      </option>)}
                    </select>
                  </td> : null}
                  <td>
                    <select aria-label={T.cell(number, T.product)} value={row.product?.productId ?? ''}
                      disabled={frozen || options.length === 0}
                      onChange={(event) => updateRow(row.key, {
                        product: options.find((item) => item.productId === event.target.value) ?? null, pieceCount: '',
                      })}>
                      <option value="">{FACT_FORM_TEXT.choose}</option>
                      {options.map((product) => <option key={product.productId} value={product.productId}>
                        {product.code} — {product.name} · {product.stockUnitCode}
                      </option>)}
                    </select>
                  </td>
                  <td><input aria-label={T.cell(number, T.labelCode)} value={row.labelCode} disabled={frozen} autoComplete="off"
                    onChange={(event) => updateRow(row.key, { labelCode: event.target.value })} /></td>
                  <td><input aria-label={T.cell(number, T.coilNumber)} value={row.coilNumber} disabled={frozen} autoComplete="off"
                    onChange={(event) => updateRow(row.key, { coilNumber: event.target.value })} /></td>
                  <td><input aria-label={T.cell(number, T.kg)} value={row.kg} disabled={frozen} inputMode="decimal" autoComplete="off"
                    onChange={(event) => updateRow(row.key, { kg: event.target.value })} /></td>
                  {slitting ? <td>{row.outputClass === 'Scrap' ? T.noWidth
                    : <input aria-label={T.cell(number, T.width)} value={row.widthMm} disabled={frozen} inputMode="decimal"
                      autoComplete="off" onChange={(event) => updateRow(row.key, { widthMm: event.target.value })} />}</td> : null}
                  <td>{countsPieces(row.product?.pieceCounting)
                    ? <input aria-label={T.cell(number, T.pieceCount)} value={row.pieceCount} disabled={frozen} inputMode="numeric"
                      autoComplete="off" onChange={(event) => updateRow(row.key, { pieceCount: event.target.value })} />
                    : row.product?.pieceCounting === 'NotCounted' ? T.notCounted : '—'}</td>
                  <td><Button type="button" disabled={frozen || form.rows.length === 1} aria-label={T.removeRow(number)}
                    onClick={() => update({ rows: form.rows.filter((item) => item.key !== row.key) })}>{T.remove}</Button></td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {form.rows.some((row) => row.product?.pieceCounting === 'Unavailable')
        ? <p role="status" className={styles.help}>{T.pieceCountUnreadable}</p> : null}
      {rollOwners === 'mixed' ? <RollOwnerNotice owner={selectedOwner} companyId={companyId} confirming={ownerQuestion && !frozen}
        onConfirm={() => record(true)} onCancel={() => setOwnerQuestion(false)} /> : null}
      {rollOwners === 'unreadable' ? <p role="status" className={styles.noticeWarn}>{ROLL_OWNER_TEXT.unreadable}</p> : null}
      {form.rows.length >= OUTPUT_BATCH_MAXIMUM_ROWS ? <p role="status" className={styles.help}>{T.rowLimit(OUTPUT_BATCH_MAXIMUM_ROWS)}</p> : null}
      <div className={styles.actions}>
        {attempt.phase === 'unknown' ? (
          <Button type="button" variant="primary" onClick={() => void send(attempt.snapshot, form)}>{T.resend}</Button>
        ) : (
          <>
            <Button type="button" disabled={frozen || form.rows.length >= OUTPUT_BATCH_MAXIMUM_ROWS}
              onClick={() => update({ rows: [...form.rows, newOutputBatchRow(form.rows.at(-1))] })}>{T.addRow}</Button>
            <Button type="button" variant="primary" disabled={frozen} aria-busy={attempt.phase === 'sending'} onClick={() => record(false)}>
              {attempt.phase === 'sending' ? T.sending : T.save(form.rows.length)}
            </Button>
            <Button type="button" disabled={unresolved} onClick={dirty ? () => setDiscardQuestion(true) : onClose}>{T.close}</Button>
          </>
        )}
      </div>
      {discardQuestion && dirty && !unresolved ? (
        <div role="group" aria-label={T.discardQuestion}>
          <p>{T.discardQuestion}</p>
          <div className={styles.actions}>
            <Button type="button" autoFocus onClick={() => setDiscardQuestion(false)}>{T.keep}</Button>
            <Button type="button" onClick={onClose}>{T.discard}</Button>
          </div>
        </div>
      ) : null}
    </>
  )
}

function AttemptNotice({ attempt }: { readonly attempt: Attempt }) {
  if (attempt.phase === 'applied') return (
    <div className={styles.noticeOk} role="status" data-outcome={attempt.replayed ? 'replayed' : 'applied'}>
      <p className={styles.noticeTitle}>{attempt.replayed ? T.replayedTitle : T.appliedTitle(attempt.count)}</p>
      <p>{attempt.replayed ? T.replayedDetail : T.appliedDetail}</p>
    </div>
  )
  if (attempt.phase === 'invalid') return (
    <div className={styles.noticeError} role="alert" data-outcome="invalid">
      <p className={styles.noticeTitle}>{T.invalidTitle}</p>
      <ul>{attempt.errors.map((error) => <li key={error}>{error}</li>)}</ul>
    </div>
  )
  if (attempt.phase === 'refused') return (
    <div className={styles.noticeError} role="alert" data-outcome="refused">
      <p className={styles.noticeTitle}>{T.failedTitle}</p>
      <p>{outputBatchFailureText(attempt.failure, attempt.field)}</p>
    </div>
  )
  if (attempt.phase === 'unknown') return (
    <div className={styles.noticeWarn} role="alert" data-outcome="unknown">
      <p className={styles.noticeTitle}>{T.unknownTitle}</p>
      <p>{T.unknownDetail}</p>
      <p>{T.unknownHelp}</p>
    </div>
  )
  return null
}
