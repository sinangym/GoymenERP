import { Link, useLocation } from 'react-router'
import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { useShellState } from '../shell/shellContext'
import { capabilityFailClosed, contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { StateBlock } from '../shell/StateBlock'
import { classifyOutcome, type ViewOutcome } from '../shell/uiState'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { DocumentsPanel } from '../documents/DocumentsPanel'
import { documentsQueryKey, fetchDocuments } from '../documents/api'
import { OWNER_KIND } from '../documents/contract'
import { isDateOnly } from '../sales/wirePrimitives'
import { PURCHASING_CAPABILITY as C } from './capabilities'
import {
  fetchUnorderedAcceptanceProductCandidates,
  fetchUnorderedSuppliers,
  fetchUnorderedServices,
  fetchUnorderedUnits,
  prepareUnorderedAcceptanceAttempt,
  recallUnorderedAcceptanceAttempt,
  recordUnorderedAcceptance,
  type UnorderedAcceptanceAttempt,
  type UnorderedAcceptanceOutcome,
  type UnorderedAcceptanceScope,
} from './unorderedAcceptanceApi'
import { buildUnorderedAcceptance, unorderedSafeVersion } from './unorderedAcceptanceFormContract'
import { UNORDERED_ACCEPTANCE_TEXT as T } from './unorderedAcceptanceText'
import { unorderedGuid } from './unorderedAcceptanceContract'
import { fetchUnorderedPhysicalOptionsById } from './unorderedPhysicalReceiptApi'
import { UNORDERED_PHYSICAL_TEXT as P } from './unorderedPhysicalReceiptText'
import { UNORDERED_SERVICE_CONTROL_TEXT as SERVICE } from './unorderedServiceControlText'
import { UnorderedPhysicalReceipt } from './UnorderedPhysicalReceipt'
import styles from './purchasing.module.css'
export function UnorderedAcceptancePage() {
  const shell = useShellState()
  const context = contextKey(shell)
  const location = useLocation()
  const params = new URLSearchParams(location.search)
  if (params.has('acceptanceId') || params.has('lineId')) return <ReloadPhysical key={`${context === null ? 'closed' : contextKeyString(context)}:${shell.routeEntryGeneration}:${location.search}`}
    acceptanceId={params.get('acceptanceId') ?? ''} lineId={params.get('lineId') ?? ''} />
  return <UnorderedForm key={`${context === null ? 'closed' : contextKeyString(context)}:${shell.routeEntryGeneration}`} />
}
function ReloadPhysical({ acceptanceId, lineId }: { readonly acceptanceId: string; readonly lineId: string }) {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const company = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actor = shell.activeContext?.userId
  const scope: UnorderedAcceptanceScope | null = company && actor && shell.sessionBinding && !capabilityFailClosed(shell) && hasCapability(shell, C.unorderedAcceptanceRecord)
    ? { companyId: company, actorId: actor, sessionBinding: shell.sessionBinding, contextRevision: shell.committedContextRevision } : null
  const live = useRef(scope); live.current = scope
  useEffect(() => () => { live.current = null }, [])
  const valid = unorderedGuid(acceptanceId) && unorderedGuid(lineId)
  const options = useQuery({ queryKey: ['nopo-reload', scope?.sessionBinding, scope?.actorId, company, scope?.contextRevision, acceptanceId, lineId],
    enabled: scope !== null && valid, retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null) return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      const result = await fetchUnorderedPhysicalOptionsById(scope, acceptanceId, lineId, () => live.current, signal)
      if (result.type === 'http' && (result.status === 401 || result.status === 403)) boundary.report(result.status, fence)
      return result
    } })
  if (scope === null) return <p role="status">{T.unavailable}</p>
  if (!valid) return <p role="alert">{P.invalidLink}</p>
  const data = !options.isFetching && options.data?.type === 'ok-single' ? options.data.data : null
  return <section aria-label={T.heading}><h1>{T.heading}</h1>
    {options.isFetching ? <p role="status">{P.loading}</p> : data === null && options.data !== undefined
      ? <StateBlock state={classifyOutcome(options.data)} subject={P.heading} /> : null}
    {data !== null ? <UnorderedPhysicalReceipt scope={scope} occurrence={data.occurrence} initialOptions={data}
      readScope={() => live.current} onPendingChange={() => {}} /> : null}
  </section>
}
function UnorderedForm() {
  const shell = useShellState()
  const boundary = useAuthBoundary()
  const context = contextKey(shell)
  const company = shell.activeContext?.scopeMode === 'single' ? shell.activeContext.companyId : null
  const actor = shell.activeContext?.userId
  const scope: UnorderedAcceptanceScope | null = context !== null && company && actor && shell.sessionBinding && !capabilityFailClosed(shell) && hasCapability(shell, C.unorderedAcceptanceRecord)
    ? { companyId: company, actorId: actor, sessionBinding: shell.sessionBinding, contextRevision: shell.committedContextRevision } : null
  const live = useRef<UnorderedAcceptanceScope | null>(scope)
  live.current = scope
  useEffect(() => () => { live.current = null; }, [])
  const getScope = () => live.current
  const namespace = context === null ? 'closed' : contextKeyString(context)
  const generation = shell.routeEntryGeneration
  const [businessDate, setBusinessDate] = useState('')
  const [occurred, setOccurred] = useState('')
  const [kind, setKind] = useState<'Goods' | 'Service'>('Goods')
  const [supplierSearch, setSupplierSearch] = useState('')
  const [productSearch, setProductSearch] = useState('')
  const [serviceSearch, setServiceSearch] = useState('')
  const [unitSearch, setUnitSearch] = useState('')
  const [supplierKey, setSupplierKey] = useState('')
  const [productKey, setProductKey] = useState('')
  const [serviceKey, setServiceKey] = useState('')
  const [unitKey, setUnitKey] = useState('')
  const [documentKey, setDocumentKey] = useState('')
  const [line, setLine] = useState('')
  const [quantity, setQuantity] = useState('')
  const [reason, setReason] = useState('')
  const [attempt, setAttempt] = useState<UnorderedAcceptanceAttempt | null>(() => recallUnorderedAcceptanceAttempt(scope))
  const [sending, setSending] = useState(false)
  const [physicalPending, setPhysicalPending] = useState(false)
  const [outcome, setOutcome] = useState<UnorderedAcceptanceOutcome | null>(() => attempt === null ? null : { type: 'unknown', reason: 'network-error' })
  const [error, setError] = useState<string | null>(null)
  const frozen = sending || attempt !== null && outcome?.type !== 'applied' && outcome?.type !== 'failed'
  const completed = outcome?.type === 'applied'
  const dated = scope !== null && isDateOnly(businessDate)
  function report<T>(result: ViewOutcome<T>, fence: ReturnType<typeof boundary.capture>) {
    if (result.type === 'http' && (result.status === 401 || result.status === 403))
      boundary.report(result.status, fence)
    return result
  }
  const suppliers = useQuery({
    queryKey: [namespace, generation, 'nopo-suppliers', supplierSearch], enabled: scope !== null, retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null)
        return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      return report(await fetchUnorderedSuppliers(scope, supplierSearch, getScope, signal), fence)
    }
  })
  const products = useQuery({
    queryKey: [namespace, generation, 'nopo-products', businessDate, productSearch], enabled: dated && kind === 'Goods', retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null)
        return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      return report(await fetchUnorderedAcceptanceProductCandidates(scope, businessDate, productSearch, getScope, signal), fence)
    }
  })
  const services = useQuery({
    queryKey: [namespace, generation, 'nopo-services', serviceSearch], enabled: scope !== null && kind === 'Service', retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null)
        return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      return report(await fetchUnorderedServices(scope, serviceSearch, getScope, signal), fence)
    }
  })
  const units = useQuery({
    queryKey: [namespace, generation, 'nopo-units', businessDate, unitSearch], enabled: dated, retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null)
        return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      return report(await fetchUnorderedUnits(scope, businessDate, unitSearch, getScope, signal), fence)
    }
  })
  const supplierPage = ready(suppliers.data, suppliers.isFetching)
  const productPage = ready(products.data, products.isFetching)
  const servicePage = ready(services.data, services.isFetching)
  const unitPage = ready(units.data, units.isFetching)
  const supplier = supplierPage?.items.find(row => row.companyAccountId === supplierKey)
  const product = productPage?.items.find(row => row.productId === productKey)
  const service = servicePage?.items.find(row => row.serviceTypeId === serviceKey)
  const offeredUnits = unitPage === null ? null : { ...unitPage, items: unitPage.items.filter(unit => kind === 'Service' || product !== undefined && unit.unitId === product.unitId && unit.profileId === product.profileId && unit.profileVersion === product.profileVersion) }
  const unit = offeredUnits?.items.find(row => row.unitId === unitKey)
  const documents = useQuery({
    queryKey: documentsQueryKey(namespace, generation, OWNER_KIND.counterpartyParty, supplier?.partyId ?? ''), enabled: scope !== null && supplier !== undefined, retry: false, gcTime: 0, staleTime: 0, queryFn: async ({ signal }) => {
      if (scope === null || supplier === undefined)
        return { type: 'fence-stale' } as const
      const fence = boundary.capture()
      const captured = { ...scope }
      const result = await fetchDocuments(OWNER_KIND.counterpartyParty, supplier.partyId, scope.companyId, signal)
      const current = getScope()
      if (current === null || current.sessionBinding !== captured.sessionBinding || current.actorId !== captured.actorId || current.companyId !== captured.companyId || current.contextRevision !== captured.contextRevision || signal.aborted) {
        return { type: 'fence-stale' } as const
      }
      // Documents has its own owner permission. Its denial does not revoke the NOPO record capability.
      if (result.type === 'http' && result.status === 401) boundary.report(401, fence)
      return result
    }
  })
  const documentPage = ready(documents.data, documents.isFetching)
  const choices = documentPage?.items.filter(row => row.downloadable && row.scanState === 'Clean') ?? []
  const document = choices.find(row => `${row.id}:${row.versionNo}:${row.sha256}` === documentKey)
  async function send(saved: UnorderedAcceptanceAttempt) {
    if (sending)
      return
    setSending(true)
    const fence = boundary.capture()
    const answer = await recordUnorderedAcceptance(saved, getScope)
    if (getScope() === null)
      return
    setSending(false)
    setOutcome(answer)
    if (answer.type === 'unknown' && answer.reason === 'authority' && answer.status !== undefined && (answer.status === 401 || answer.status === 403))
      boundary.report(answer.status, fence)
    if (answer.type === 'failed')
      setAttempt(null)
  }
  function submit() {
    if (frozen || completed || scope === null)
      return
    if (supplier === undefined || unit === undefined || document === undefined || kind === 'Goods' && product === undefined || kind === 'Service' && service === undefined) {
      setError(T.fields)
      return
    }
    const request = buildUnorderedAcceptance({
      supplier, unit, document, sourceLineId: line, quantity, occurredUtc: occurred, businessDate, reason,
      subject: kind === 'Goods' && product !== undefined ? { kind: 'Goods', product } : { kind: 'Service', service: service! }
    }, crypto.randomUUID(), crypto.randomUUID())
    if (request === null) {
      setError(T.fields)
      return
    }
    const saved = prepareUnorderedAcceptanceAttempt(scope, request, crypto.randomUUID())
    if (saved === null) {
      setError(T.fields)
      return
    }
    setError(null)
    setAttempt(saved)
    void send(saved)
  }
  if (scope === null) {
    return (
      <section className={styles.page}>
        <h1>{T.heading}</h1>
        <p role="status">{T.unavailable}</p>
      </section>
    )
  }
  return (
    <section className={styles.page}>
      <h1>{T.heading}</h1>
      <p>{T.intro}</p>
      <fieldset disabled={frozen || completed}>
        <Field label={T.businessDate}>
          {props => <input {...props} type="date" value={businessDate} onChange={event => {
            setBusinessDate(event.target.value)
            setProductKey('')
            setUnitKey('')
          }} />}
        </Field>
        <Field label={T.occurred} help={T.occurredHelp}>
          {props => <input {...props} type="datetime-local" step="0.001" value={occurred} onChange={event => setOccurred(event.target.value)} />}
        </Field>
        <Picker label={T.supplier} result={suppliers.data} fetching={suppliers.isFetching}
          data={supplierPage} value={supplierKey} onChange={value => {
            setSupplierKey(value)
            setDocumentKey('')
          }} onSearch={setSupplierSearch} id={row => row.companyAccountId} labelOf={row => `${row.code} — ${row.name}`} />
        <Field label={T.kind}>
          {props => (
            <select {...props} value={kind} onChange={event => {
              setKind(event.target.value as 'Goods' | 'Service')
              setProductKey('')
              setServiceKey('')
              setUnitKey('')
            }}>
              <option value="Goods">{T.goods}</option>
              <option value="Service">{T.services}</option>
            </select>
          )}
        </Field>
        {kind === 'Goods' ? (
          <Picker label={T.product} result={products.data} fetching={products.isFetching}
            data={productPage} value={productKey} onChange={value => {
              setProductKey(value)
              setUnitKey('')
            }} onSearch={setProductSearch} id={row => row.productId} labelOf={row => `${row.code} — ${row.name}`} />
        ) : (
          <Picker label={T.service} result={services.data} fetching={services.isFetching}
            data={servicePage} value={serviceKey} onChange={value => {
              setServiceKey(value)
              setUnitKey('')
            }} onSearch={setServiceSearch} id={row => row.serviceTypeId} labelOf={row => `${row.code} — ${row.name}`} />
        )}
        <Picker label={T.unit} result={units.data} fetching={units.isFetching} data={offeredUnits}
          value={unitKey} onChange={setUnitKey} onSearch={setUnitSearch} id={row => row.unitId} labelOf={row => row.code} />
        {unit !== undefined && unorderedSafeVersion(unit.profileVersion) === null ? <p role="alert">{T.profileUnsafe}</p> : null}
        <Field label={T.quantity}>
          {props => <input {...props} inputMode="decimal" value={quantity} onChange={event => setQuantity(event.target.value)} />}
        </Field>
        <Field label={T.reason}>
          {props => <textarea {...props} maxLength={4000} value={reason} onChange={event => setReason(event.target.value)} />}
        </Field>
        {supplier !== undefined ? (
          <section aria-label={T.documentHeading}>
            <h2>{T.documentHeading}</h2>
            <DocumentsPanel ownerKind={OWNER_KIND.counterpartyParty} ownerId={supplier.partyId}
              companyId={scope.companyId} namespace={namespace} entryGeneration={generation} heading={T.documentVault} />
            {documents.data?.type === 'http' && (documents.data.status === 401 || documents.data.status === 403)
              ? <p role="alert">{T.documentDenied}</p> : null}
            <Field label={T.document}>
              {props => (
                <select {...props} value={documentKey} onChange={event => setDocumentKey(event.target.value)} disabled={documents.isFetching}>
                  <option value="">{T.choose}</option>
                  {choices.map(row => (
                    <option key={`${row.id}:${row.versionNo}`} value={`${row.id}:${row.versionNo}:${row.sha256}`}>
                      {row.fileName} — {row.versionNo}
                    </option>
                  ))}
                </select>
              )}
            </Field>
            {!documents.isFetching && choices.length === 0 ? <p>{T.noDocument}</p> : null}
            <Button type="button" disabled={documents.isFetching} onClick={() => void documents.refetch()}>{T.refresh}</Button>
            <Field label={T.line} help={T.lineHelp}>
              {props => <input {...props} value={line} onChange={event => setLine(event.target.value)} />}
            </Field>
          </section>
        ) : null}
        <Button type="button" onClick={submit}>{T.save}</Button>
      </fieldset>
      {error !== null ? <p role="alert">{error}</p> : null}
      {sending ? <p role="status">{T.sending}</p> : null}
      {outcome?.type === 'unknown' || outcome?.type === 'fence-stale' ? (
        <div role="alert">
          <p>{T.unknown}</p>
          <Button type="button" disabled={sending || attempt === null} onClick={() => {
            if (attempt !== null) void send(attempt)
          }}>{T.retry}</Button>
        </div>
      ) : null}
      {outcome?.type === 'failed' ? <p role="alert">{T.failed} ({outcome.status})</p> : null}
      {outcome?.type === 'applied' ? (
        <div>
          <p role="status">{T.done}</p>
          {outcome.response.record.source.subject.kind === 'Goods' ? (
            <>
              <Link to={`?acceptanceId=${outcome.response.record.source.acceptanceId}&lineId=${outcome.response.record.source.acceptanceLineId}`}>{P.reopen}</Link>
              <UnorderedPhysicalReceipt scope={scope} occurrence={outcome.response.record} readScope={getScope} onPendingChange={setPhysicalPending} />
            </>
          ) : hasCapability(shell, C.unorderedServiceControlDecide) ? <Link to={`/satinalma/hizmet-kabul-kontrolu?acceptanceId=${outcome.response.record.source.acceptanceId}&lineId=${outcome.response.record.source.acceptanceLineId}&version=${outcome.response.record.source.version}`}>{SERVICE.open}</Link> : null}
          <details>
            <summary>{T.documentHeading}</summary>
            <p>{outcome.response.record.source.acceptanceId} / {outcome.response.record.source.acceptanceLineId}</p>
          </details>
          <Button type="button" disabled={physicalPending} onClick={() => {
            setOutcome(null)
            setAttempt(null)
            setQuantity('')
            setLine('')
            setError(null)
          }}>{T.new}</Button>
        </div>
      ) : null}
    </section>
  )
}

function ready<T>(result: ViewOutcome<T> | undefined, fetching: boolean): T | null { return !fetching && result?.type === 'ok-single' ? result.data : null; }
function Picker<T>({ label, result, fetching, data, value, onChange, onSearch, id, labelOf }: {
  readonly label: string
  readonly result?: ViewOutcome<unknown>
  readonly fetching: boolean
  readonly data: {
    readonly items: readonly T[]
    readonly searchWindowFull: boolean
  } | null
  readonly value: string
  readonly onChange: (value: string) => void
  readonly onSearch: (value: string) => void
  readonly id: (row: T) => string
  readonly labelOf: (row: T) => string
}) {
  const [search, setSearch] = useState('')
  return <section aria-label={label}><Field label={label}>{props => <select {...props} disabled={fetching} value={value} onChange={e => onChange(e.target.value)}><option value="">{T.choose}</option>{data?.items.map(row => <option key={id(row)} value={id(row)}>{labelOf(row)}</option>)}</select>}</Field>
    <input aria-label={`${label} — ${T.search}`} maxLength={100} value={search} onChange={e => setSearch(e.target.value)} /><Button type="button" onClick={() => { onChange(''); onSearch(search); }}>{T.search}</Button>
    {fetching ? <StateBlock state={{ kind: 'initial-loading' }} subject={label} /> : result !== undefined && result.type !== 'ok-single' ? <StateBlock state={classifyOutcome(result)} subject={label} /> : null}
    {data?.searchWindowFull ? <p>{T.sourceFull}</p> : null}
  </section>
}
