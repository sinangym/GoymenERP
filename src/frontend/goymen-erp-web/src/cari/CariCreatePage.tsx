/**
 * C-02 Yeni Cari — the create SUBSET the accepted backend supports
 * (CARI_C02_LINK_JIT_SPEC_v1 §2.1, §3, §4, §5; screen id `C-02`, route `cari.create`).
 *
 * One submit creates a Party and its active-company account. Optional native
 * VKN/TCKN creation is gated by the owner duplicate-warning read; omitted tax
 * identity retains the legacy four-field command. No other card data is invented.
 *
 * The company is shell truth, shown read-only. It is never a form value and
 * nothing here can override the `X-Company-Id` the transport sends (§3.2).
 */

import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import { checkCreateTaxIdentityDuplicates, checkForeignTaxIdentityDuplicates } from './taxIdentityApi'
import type { TaxDuplicate } from './taxIdentity'
import { createCounterparty, hasCreateIdentity, type CreateCounterpartyPayload } from './commandApi'
import type { CounterpartyMutationResult } from './mutationContract'
import { PARTY_KIND, rolesFromFlags, type PartyKind } from './contract'
import {
  EMPTY_CREATE_FORM,
  LEGAL_NAME_MAX,
  TRADE_NAME_MAX,
  isCreateFormPristine,
  validateCreateForm,
  type CreateFormErrors,
  type CreateFormValues,
} from './createForm'
import { canBeginAttempt, isAttemptFrozen, repeatsUnresolvedAttempt } from './commandAttempt'
import { atomicCreateBindingForShell,rememberAtomicCreateAttempt,recallAtomicCreateAttempt,forgetAtomicCreateAttempt } from './pendingTaxIdentityAttempt'
import { attemptBinding } from './useCommandAttempt'
import { useCommandAttempt } from './useCommandAttempt'
import { CariRoleFieldset } from './CariRoleFieldset'
import { CommandAttemptNotice } from './CommandAttemptNotice'
import { CariBackLink } from './CariBackLink'
import {
  CARI_COMMAND_TEXT as COMMAND_TEXT,
  CARI_CONTRACT_REFUSAL_TEXT,
  CARI_CREATE_TEXT as TEXT,
  CARI_KIND_LABEL,
  CARI_ROLE_LABEL,
} from './cariCommandText'
import { useShellDispatch, useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import {
  API_BASE,
  contractReadSeq,
  isCommandContractReady,
  type ContractContext,
} from './clientContract'
import { fetchCounterparties } from './api'
import { CAPABILITY } from '../shell/capabilities'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useCompanyDirectory } from '../shell/useShellOrchestrator'
import { classifyOutcome, type RemoteViewState } from '../shell/uiState'
import { StateBlock } from '../shell/StateBlock'
import styles from './CariCreatePage.module.css'

/** The dirty scope this form registers with the shell (spec §4.2). */
export const CARI_CREATE_DIRTY_SCOPE = 'cari.create'

/** Operation id of the create command inside a logical attempt (§4.3). */
const CREATE_OPERATION = 'counterparty.create'

/**
 * Remounted on every context change, exactly like C-01/C-03. The form, its
 * validation state and — above all — its in-memory idempotency attempt belong to
 * ONE actor in ONE company; a new context gets a new, empty form, never a form
 * carried over. `confirming-switch` keeps the same key on purpose: nothing has
 * changed yet, and "Kal" must find the form as it was.
 */
interface InlineCreate {
  readonly initialRoles: number
  readonly onCreated: (result: CounterpartyMutationResult) => void
  readonly onUnresolvedChange?: (unresolved: boolean) => void
}
export function CariCreatePage({ inline }: { readonly inline?: InlineCreate } = {}) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <CariCreateForm key={namespace ?? 'no-context'} namespace={namespace} inline={inline} />
}

function CariCreateForm({ namespace, inline }: { readonly namespace: string | null; readonly inline?: InlineCreate }) {
  const shell = useShellState()
  const dispatch = useShellDispatch()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const directory = useCompanyDirectory()
  const retainedOwner=atomicCreateBindingForShell(shell,API_BASE)
  const attempt = useCommandAttempt<CreateCounterpartyPayload, CounterpartyMutationResult>({
    initialState:()=>recallAtomicCreateAttempt(retainedOwner,attemptBinding(shell)),
    restoreSender:payload=>(idempotencyKey,signal)=>createCounterparty({companyId:shell.activeContext!.companyId!,idempotencyKey,contract:{origin:API_BASE,namespace:namespace??''}},payload,signal),
    onStateChange:state=>rememberAtomicCreateAttempt(retainedOwner,state),
  })

  const activeCompanyId = shell.activeContext?.companyId ?? null
  const singleCompanyContext = shell.activeContext?.scopeMode === 'single' && activeCompanyId !== null
  // The detail is a SEPARATE grant (#182). Success navigates there only when held;
  // otherwise the record is summarised here, with no link the route would refuse.
  const canOpenDetail = inline === undefined && hasCapability(shell, CAPABILITY.cariPartiesDetail)
  // The "look it up in the list instead" advice is only advice if the list EXISTS. C-02 is published
  // ahead of C-01, so a creator without the detail grant would otherwise be sent to a screen the shell
  // has not mounted — the same defect as the two back links, reached through a sentence rather than a
  // link, and found by the same enumeration. Suppressed rather than reworded: no user-facing text is
  // invented here, and the sentence returns unchanged when C-01 publishes.
  const canOpenList = hasCapability(shell, CAPABILITY.cariPartiesList)
  const canCreate = inline === undefined || hasCapability(shell, CAPABILITY.cariPartiesCreate)
  const activeCompany = useMemo(
    () => directory.find((company) => company.id === activeCompanyId) ?? null,
    [directory, activeCompanyId],
  )
  const companyLabel =
    activeCompany === null ? TEXT.activeCompanyUnknown : `${activeCompany.legalName} (${activeCompany.code})`

  /**
   * THE COMPATIBILITY PROBE (spec §4.2).
   *
   * No Cari write opens until a fresh, successful, decoder-valid Cari GET in THIS
   * context has come back with the server's acknowledgment. This form issues no read
   * of its own otherwise, so without this probe it could only ever have discovered
   * an incompatible server by writing to it — which is the one thing the protocol
   * exists to prevent.
   *
   * A single row is enough and is what the handoff's own example asks for: this is a
   * compatibility question, not a data one. It is entry-scoped like every other Cari
   * read, so returning to the form re-proves compatibility rather than trusting a
   * boolean from a previous visit.
   */
  const contractContext: ContractContext | null = useMemo(
    () => (namespace === null ? null : { origin: API_BASE, namespace }),
    [namespace],
  )
  // The same central security boundary every other Cari read goes through.
  const boundary = useAuthBoundary()
  const probe = useQuery({
    queryKey: [namespace ?? 'no-context', shell.routeEntryGeneration, 'cari-contract-probe'],
    enabled: namespace !== null && singleCompanyContext && canCreate,
    queryFn: async ({ signal }) => {
      /**
       * Captured BEFORE the request, exactly as in api.ts/detailApi.ts. Deriving the
       * bindings at response time would let a slow 401 from a departed actor reset
       * the session of whoever is here now — and a probe is the easiest read to
       * forget, because nothing on screen depends on its rows.
       */
      const security = boundary.capture()
      const outcome = await fetchCounterparties(
        { mode: 'single', companyId: activeCompanyId },
        { pageSize: 1 },
        signal,
        contractContext,
      )
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        // 401 invalidates the session and clears the cache; 403 re-fences the
        // capability. Storing the result and showing a compatibility warning
        // instead would leave the old shell authority standing.
        boundary.report(outcome.status, security)
      }
      return outcome
    },
  })

  /**
   * Writing is possible only once the probe has actually answered. `probe.isFetching`
   * matters as much as the readiness flag: mid-flight, "not ready" is the question
   * still being asked, not an answer, and showing the incompatibility notice then
   * would accuse a server that has not spoken yet.
   */
  /**
   * An attempt that is still unresolved — unknown, or abandoned while unknown. Its
   * existence changes what every other warning on this screen is allowed to say.
   */
  const unresolvedAttempt =
    attempt.state.phase === 'unknown' || attempt.state.phase === 'abandoned'

  const probeAnswered = !probe.isPending && !probe.isFetching
  const writeReady = isCommandContractReady(contractContext)

  /**
   * What the probe actually found, by TYPE.
   *
   * Calling every probe failure "incompatible client" was wrong twice over: it
   * mislabels a 500, an offline browser or a malformed body as a version problem,
   * and it diagnoses an old server from the absence of an acknowledgment on an
   * ERROR — which the contract says proves nothing, since failures raised before
   * the compatibility filter carry no acknowledgment either.
   *
   * So only a SUCCESSFUL, decoder-valid read that came back without the
   * acknowledgment is evidence of an incompatible server. Everything else is
   * reported as what it is.
   */
  const probeState = (
    probe.isPending
      ? { kind: 'initial-loading' }
      : classifyOutcome(probe.data ?? { type: 'malformed' })
  ) as RemoteViewState<unknown>
  const probeSucceeded = probeState.kind === 'ready'
  const probeFailed = probeAnswered && !probeSucceeded
  const incompatibleServer = probeAnswered && probeSucceeded && !writeReady

  const [values, setValues] = useState<CreateFormValues>(() => attempt.state.phase==='idle'?{...EMPTY_CREATE_FORM,roles:inline?.initialRoles??0}:{...attempt.state.snapshot.payload,tradeName:attempt.state.snapshot.payload.tradeName??'',taxIdentityNumber:attempt.state.snapshot.payload.taxIdentityNumber??'',
    identityKind:attempt.state.snapshot.payload.foreignTaxCountryCode!=null?'foreign':'domestic',foreignCountry:attempt.state.snapshot.payload.foreignTaxCountryCode??'',foreignNumber:attempt.state.snapshot.payload.foreignTaxNumber??''})
  const [showErrors, setShowErrors] = useState(false)
  // Focus targets: the validation summary (UX-AC-001: it — not the first invalid
  // field — receives focus on an invalid submit) and the abandoned-attempt box.
  // The summary is rendered by the same state change that asks for the focus, so
  // the focus is applied by an effect after that render, via a request counter.
  const summaryRef = useRef<HTMLDivElement>(null)
  const unresolvedRef = useRef<HTMLDivElement>(null)
  const [summaryFocusRequest, setSummaryFocusRequest] = useState(0)

  const [checkingTax,setCheckingTax]=useState(false)
  const [taxWarning,setTaxWarning]=useState<{readonly fingerprint:string;readonly duplicates:readonly TaxDuplicate[]}|null>(null)
  const [taxUnavailable,setTaxUnavailable]=useState(false)
  const taxProbe=useRef<AbortController|null>(null)
  const taxScope=JSON.stringify([namespace,shell.routeEntryGeneration,activeCompanyId,canCreate])
  const taxScopeRef=useRef(taxScope)
  useEffect(()=>{taxScopeRef.current=taxScope},[taxScope])
  useEffect(()=>()=>taxProbe.current?.abort(),[])
  const phase = attempt.state.phase
  const atomicAbandoned=attempt.state.phase==='abandoned' && hasCreateIdentity(attempt.state.snapshot.payload)
  const frozen = isAttemptFrozen(attempt.state) || checkingTax || atomicAbandoned
  const inlineUnresolved = frozen || phase === 'abandoned'
  const onUnresolvedChange = inline?.onUnresolvedChange
  useEffect(() => { onUnresolvedChange?.(inlineUnresolved) }, [inlineUnresolved, onUnresolvedChange])
  useEffect(() => () => onUnresolvedChange?.(false), [onUnresolvedChange])
  /**
   * A new attempt may start from `idle` or from an ABANDONED (unfrozen) one — and
   * only once compatibility has been proven here. `writeReady` is checked again in
   * the transport; this one is so the button never invites a submit that cannot go.
   */
  const canSubmit = canBeginAttempt(attempt.state) && writeReady && canCreate && !checkingTax && !atomicAbandoned
  const completed = attempt.state.phase === 'completed' ? attempt.state : null
  const failure = attempt.state.phase === 'failed' ? attempt.state.failure : null

  const validation = validateCreateForm(values)
  const errors: CreateFormErrors = showErrors && !validation.ok ? validation.errors : {}
  const errorList = [errors.kind, errors.legalName, errors.tradeName, errors.roles, errors.taxIdentityNumber, errors.foreignCountry, errors.foreignNumber].filter(
    (message): message is string => message !== undefined,
  )
  // After "İşlemi bırak" the attempt is still unresolved. While the form holds
  // the very payload that was sent, submitting again would be that attempt under
  // a new key (C-004-P1-001); the notice below offers the same-key retry instead.
  const repeatsUnresolved =
    validation.ok && repeatsUnresolvedAttempt(attempt.state, CREATE_OPERATION, validation.payload)

  /**
   * Whether a retry control is actually RENDERED right now.
   *
   * `CommandAttemptNotice` draws nothing for an abandoned attempt whose payload no
   * longer repeats it, so "unresolved" alone does not mean "there is a button". Any
   * warning that names one has to ask this, not the phase.
   */
  const retryOffered =
    attempt.state.phase === 'unknown' || (attempt.state.phase === 'abandoned' && repeatsUnresolved)
  const retryLabel =
    attempt.state.phase === 'abandoned' ? COMMAND_TEXT.abandoned.retry : COMMAND_TEXT.unknown.retry

  // Dirty scope (§4.2): from the first user change until success or an explicit
  // reset. A frozen attempt is dirty even if the fields were somehow pristine —
  // the pending write is the thing a silent switch must not carry.
  const dirty = frozen || (completed === null && (!isCreateFormPristine({ ...values, roles: 0 }) || values.roles !== (inline?.initialRoles ?? 0)))
  useEffect(() => {
    dispatch({ type: dirty ? 'DIRTY_SET' : 'DIRTY_CLEAR', scope: CARI_CREATE_DIRTY_SCOPE })
  }, [dirty, dispatch])
  useEffect(() => () => dispatch({ type: 'DIRTY_CLEAR', scope: CARI_CREATE_DIRTY_SCOPE }), [dispatch])

  function update(patch: Partial<CreateFormValues>) {
    taxProbe.current?.abort();taxProbe.current=null;setCheckingTax(false);setTaxWarning(null);setTaxUnavailable(false)
    // Editing after a definite failure makes the next submit a NEW business
    // attempt with a new snapshot and key; the old key is never reused for a
    // different payload (§4.3).
    if (failure !== null) attempt.abandon()
    setValues((current) => ({ ...current, ...patch }))
  }

  // UX-AC-001: the validation summary receives focus on an invalid submit. It is
  // rendered by the same state change that requests the focus, so the focus is
  // applied here, after that render. Each field keeps its own error linked by
  // aria-describedby; Tab from the summary reaches the first control to fix.
  useEffect(() => {
    if (summaryFocusRequest > 0) summaryRef.current?.focus()
  }, [summaryFocusRequest])

  async function onSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    // Double submit, a frozen snapshot or an unacknowledged failure: nothing is sent.
    if (!canSubmit || activeCompanyId === null || taxProbe.current!==null) return
    const result = validateCreateForm(values)
    if (!result.ok) {
      // Client-invalid: the summary lists every error and takes focus; each control
      // is linked to its own error text. NO key is minted (§4.3).
      setShowErrors(true)
      setSummaryFocusRequest((count) => count + 1)
      return
    }
    setShowErrors(false)
    const payload = result.payload
    const companyId = activeCompanyId
    const fingerprint=JSON.stringify(payload)
    if(payload.taxIdentityNumber!=null && taxWarning?.fingerprint!==fingerprint){
      const controller=new AbortController(),capturedScope=taxScope,security=boundary.capture()
      taxProbe.current=controller;setCheckingTax(true);setTaxUnavailable(false)
      const answer=await checkCreateTaxIdentityDuplicates(companyId,payload.taxIdentityNumber,controller.signal)
      if(answer.type==='http' && (answer.status===401 || answer.status===403))boundary.report(answer.status,security)
      if(controller.signal.aborted || taxScopeRef.current!==capturedScope || taxProbe.current!==controller)return
      taxProbe.current=null;setCheckingTax(false)
      if(answer.type!=='ok'){setTaxUnavailable(true);return}
      if(answer.data.duplicates.length>0){setTaxWarning({fingerprint,duplicates:answer.data.duplicates});return}
    }
    // KIM-D74: the same country + number on another card of this company is a warning; a country alone warns about nothing.
    if(payload.foreignTaxCountryCode!=null && payload.foreignTaxNumber!=null && taxWarning?.fingerprint!==fingerprint){
      const controller=new AbortController(),capturedScope=taxScope,security=boundary.capture()
      taxProbe.current=controller;setCheckingTax(true);setTaxUnavailable(false)
      const answer=await checkForeignTaxIdentityDuplicates(companyId,payload.foreignTaxCountryCode,payload.foreignTaxNumber,controller.signal)
      if(answer.type==='http' && (answer.status===401 || answer.status===403))boundary.report(answer.status,security)
      if(controller.signal.aborted || taxScopeRef.current!==capturedScope || taxProbe.current!==controller)return
      taxProbe.current=null;setCheckingTax(false)
      if(answer.type!=='ok'){setTaxUnavailable(true);return}
      if(answer.data.duplicates.length>0){setTaxWarning({fingerprint,duplicates:answer.data.duplicates});return}
    }
    const outcome = attempt.submit(CREATE_OPERATION, payload, (idempotencyKey, signal) =>
      createCounterparty({ companyId, idempotencyKey, contract: { origin: API_BASE, namespace: namespace ?? '' } }, payload, signal),
    )
    // The unchanged payload of an abandoned, unresolved attempt: nothing was sent
    // and no key was minted. The explanation is already on screen; focus lands on
    // it so the refusal is perceivable without sight (UX-AC-001).
    if (outcome === 'unchanged') unresolvedRef.current?.focus()
  }

  // Completion happens ONCE per snapshot. A replay (`Idempotency-Replayed: true`)
  // settles the same snapshot and therefore reaches the same, single completion:
  // one announcement, one navigation, no second record (§4.4).
  const completedKeyRef = useRef<string | null>(null)
  useEffect(() => {
    if (completed === null || completedKeyRef.current === completed.snapshot.key) return
    completedKeyRef.current = completed.snapshot.key
    if(hasCreateIdentity(completed.snapshot.payload))forgetAtomicCreateAttempt(retainedOwner)
    // Reads cached under this context predate the new record.
    if (namespace !== null) {
      void queryClient.invalidateQueries({ predicate: (query) => query.queryKey[0] === namespace })
    }
    // The canonical detail route, from the VERIFIED id — never the Location header.
    if (inline !== undefined) { inline.onCreated(completed.result); return }
    if (canOpenDetail) void navigate(`/cari/${completed.result.id}`)
  }, [completed, canOpenDetail, namespace, navigate, queryClient, inline, retainedOwner])

  const announcement = completed === null ? '' : TEXT.announceCreated(completed.result.code)

  if (!singleCompanyContext) {
    return (
      <section aria-labelledby="cari-create-heading" className={styles.page}>
        <h1 id="cari-create-heading">{TEXT.title}</h1>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={TEXT.noSingleCompany} />
      </section>
    )
  }

  // 403 / 401: the form and anything typed into it are withheld, not just the
  // submit. The boundary has already re-fenced the capability or ended the
  // session; this is the frame before the route closes.
  if (failure === 'forbidden' || failure === 'unauthenticated') {
    return (
      <section aria-labelledby="cari-create-heading" className={styles.page}>
        <h1 id="cari-create-heading">{TEXT.title}</h1>
        {inline === undefined ? <CariBackLink label={TEXT.backToList} /> : null}
        <StateBlock state={{ kind: failure }} subject={TEXT.subject} />
      </section>
    )
  }

  if (completed !== null && !canOpenDetail) {
    const record = completed.result
    return (
      <section aria-labelledby="cari-create-heading" className={styles.page}>
        <h1 id="cari-create-heading">{TEXT.title}</h1>
        {inline === undefined ? <CariBackLink label={TEXT.backToList} /> : null}
        <div role="status" aria-live="polite" className={styles.announce}>
          {announcement}
        </div>
        <div className={styles.success} data-outcome="created">
          <h2 className={styles.successTitle}>{TEXT.successTitle}</h2>
          <dl className={styles.facts}>
            <Fact label={TEXT.successCode} value={record.code} />
            <Fact label={TEXT.legalName} value={record.legalName} />
            {record.tradeName !== null && record.tradeName !== record.legalName ? (
              <Fact label={TEXT.tradeName} value={record.tradeName} />
            ) : null}
            <Fact label={TEXT.kind} value={CARI_KIND_LABEL[record.kind]} />
            <Fact label={TEXT.successCompany} value={companyLabel} />
            <Fact
              label={TEXT.successRoles}
              value={rolesFromFlags(record.account.roles)
                .map((role) => CARI_ROLE_LABEL[role])
                .join(', ')}
            />
          </dl>
          {canOpenList && inline === undefined ? <p className={styles.successNote}>{TEXT.successNoDetail}</p> : null}
          {inline === undefined ? <button
            type="button"
            className={styles.secondary}
            onClick={() => {
              attempt.abandon()
              setValues(EMPTY_CREATE_FORM)
              setShowErrors(false)
            }}
          >
            {TEXT.createAnother}
          </button> : null}
        </div>
      </section>
    )
  }

  const summaryId = 'cari-create-summary'
  const showSummary = showErrors && errorList.length > 0

  return (
    <section aria-labelledby="cari-create-heading" className={styles.page}>
      <h1 id="cari-create-heading">{TEXT.title}</h1>
      {inline === undefined ? <CariBackLink label={TEXT.backToList} /> : null}
      <div role="status" aria-live="polite" className={styles.announce}>
        {announcement}
      </div>

      {/* The server on the other end cannot represent a role-less counterparty, so
          the form is closed rather than left to discover that by writing (spec §4.2).
          Stated only once the probe has answered — mid-flight silence is not a
          verdict. */}
      {/* A probe that FAILED is not a version verdict: it is a 401, a 403, a 503, an
          offline browser or a body we could not read, and it says so. The form stays
          closed either way, because compatibility is unproven in both cases. */}
      {probeFailed ? (
        <StateBlock state={probeState} subject={TEXT.versionCheckSubject} onRetry={() => void probe.refetch()} />
      ) : null}

      {incompatibleServer ? (
        <div role="alert" data-state="client-contract" className={styles.contractBlocked}>
          <p>
            <strong>{CARI_CONTRACT_REFUSAL_TEXT.title}</strong>
          </p>
          {/*
            TWO DIFFERENT SITUATIONS, and one sentence cannot serve both.

            With nothing pending, the form simply never opened and "no request was
            sent" is true. But once an attempt is unresolved, that sentence is FALSE
            — a request went out and may have been processed — and "reload the page"
            is actively harmful: the attempt and its idempotency key live in this
            screen's memory, so a reload drops them and the next submit could mint a
            new key for a command the server may already hold.
          */}
          {/*
            THREE situations, and a sentence that fits two of them is still wrong for
            the third.

            An abandoned attempt whose box is not on screen — because the payload has
            since been edited — is the case that caught this out: the warning pointed
            at a retry button that was not offered. What a warning names has to be
            something the user can actually do here.
          */}
          {!unresolvedAttempt ? (
            <p>{CARI_CONTRACT_REFUSAL_TEXT.formClosed}</p>
          ) : retryOffered ? (
            <p>
              Daha önce gönderilen işlemin sonucu belirsiz kaldı ve bu ekranda korunuyor.
              Sayfayı yenilemeyin; aşağıdaki “{retryLabel}” düğmesini kullanın. Böylece işlem
              iki kez kaydedilmez.
            </p>
          ) : (
            <p>
              Daha önce gönderilen işlemin sonucu belirsiz kaldı ve bu ekranda korunuyor;
              bilgileri değiştirdiğiniz için o işlemin yeniden deneme seçeneği şu an
              gösterilmiyor. Sayfayı yenilemeyin — yenilerseniz bekleyen işlem kaybolur.
              Önceki işlemi yeniden denemek için alanları eski değerlerine geri getirin.
            </p>
          )}
        </div>
      ) : null}

      <form
        className={styles.form}
        noValidate
        onSubmit={event=>void onSubmit(event)}
        aria-describedby={showSummary ? summaryId : undefined}
      >
        {/* Shell truth, read-only: company code + legal name from the directory,
            never a raw id, never an input (§4.1). */}
        <div className={styles.readonly}>
          <span className={styles.readonlyLabel}>{TEXT.activeCompany}</span>
          <span className={styles.readonlyValue}>{companyLabel}</span>
        </div>

        {/* Validation summary BEFORE the fields: it takes focus on an invalid
            submit (UX-AC-001), so the controls it lists follow it in tab order. */}
        {showSummary ? (
          <div id={summaryId} ref={summaryRef} tabIndex={-1} role="alert" className={styles.summary}>
            <p>{TEXT.errorSummary}</p>
            <ul>
              {errorList.map((message) => (
                <li key={message}>{message}</li>
              ))}
            </ul>
          </div>
        ) : null}

        {/* Frozen while a request is in flight or its outcome is unknown: the
            submitted snapshot cannot be edited under the same key (§4.3). */}
        <fieldset className={styles.fields} disabled={frozen}>
          <legend className={styles.srOnly}>{TEXT.formLegend}</legend>

          <div className={styles.field}>
            <label htmlFor="cari-create-kind">{TEXT.kind}</label>
            <select
              id="cari-create-kind"
              value={values.kind === '' ? '' : String(values.kind)}
              required
              aria-required="true"
              aria-invalid={errors.kind ? true : undefined}
              aria-describedby={errors.kind ? 'cari-create-kind-error' : undefined}
              onChange={(event) =>
                update({ kind: event.target.value === '' ? '' : (Number(event.target.value) as PartyKind) })
              }
            >
              <option value="">{TEXT.kindPlaceholder}</option>
              <option value={String(PARTY_KIND.LegalEntity)}>{CARI_KIND_LABEL[PARTY_KIND.LegalEntity]}</option>
              <option value={String(PARTY_KIND.NaturalPerson)}>{CARI_KIND_LABEL[PARTY_KIND.NaturalPerson]}</option>
            </select>
            <FieldError id="cari-create-kind-error" message={errors.kind} />
          </div>

          <div className={styles.field}>
            <label htmlFor="cari-create-legal-name">{TEXT.legalName}</label>
            <input
              id="cari-create-legal-name"
              type="text"
              autoComplete="organization"
              value={values.legalName}
              required
              aria-required="true"
              aria-invalid={errors.legalName ? true : undefined}
              aria-describedby={errors.legalName ? 'cari-create-legal-name-error' : 'cari-create-legal-name-hint'}
              onChange={(event) => update({ legalName: event.target.value })}
            />
            <span id="cari-create-legal-name-hint" className={styles.hint}>
              {TEXT.maxLengthHint(LEGAL_NAME_MAX)}
            </span>
            <FieldError id="cari-create-legal-name-error" message={errors.legalName} />
          </div>

          <div className={styles.field}>
            <label htmlFor="cari-create-trade-name">
              {TEXT.tradeName} <span className={styles.optional}>({TEXT.optional})</span>
            </label>
            <input
              id="cari-create-trade-name"
              type="text"
              value={values.tradeName}
              aria-invalid={errors.tradeName ? true : undefined}
              aria-describedby={errors.tradeName ? 'cari-create-trade-name-error' : 'cari-create-trade-name-hint'}
              onChange={(event) => update({ tradeName: event.target.value })}
            />
            <span id="cari-create-trade-name-hint" className={styles.hint}>
              {TEXT.maxLengthHint(TRADE_NAME_MAX)}
            </span>
            <FieldError id="cari-create-trade-name-error" message={errors.tradeName} />
          </div>

          <fieldset className={styles.field}>
            <legend>{TEXT.identityKind}</legend>
            <label><input type="radio" name="cari-create-identity-kind" checked={values.identityKind!=='foreign'}
              onChange={()=>update({identityKind:'domestic',foreignCountry:'',foreignNumber:''})}/> {TEXT.identityDomestic}</label>
            <label><input type="radio" name="cari-create-identity-kind" checked={values.identityKind==='foreign'}
              onChange={()=>update({identityKind:'foreign',taxIdentityNumber:''})}/> {TEXT.identityForeign}</label>
          </fieldset>
          {values.identityKind==='foreign'?<>
          <div className={styles.field}>
            <label htmlFor="cari-create-foreign-country">{TEXT.foreignCountry}</label>
            <input id="cari-create-foreign-country" autoComplete="off" maxLength={2} value={values.foreignCountry??''}
              aria-invalid={errors.foreignCountry?true:undefined} aria-describedby={errors.foreignCountry?"cari-create-foreign-country-error":undefined}
              onChange={event=>update({foreignCountry:event.target.value})}/>
            <FieldError id="cari-create-foreign-country-error" message={errors.foreignCountry}/>
          </div>
          <div className={styles.field}>
            <label htmlFor="cari-create-foreign-number">{TEXT.foreignNumber}</label>
            <input id="cari-create-foreign-number" autoComplete="off" maxLength={64} value={values.foreignNumber??''}
              aria-invalid={errors.foreignNumber?true:undefined} aria-describedby={errors.foreignNumber?"cari-create-foreign-hint cari-create-foreign-number-error":"cari-create-foreign-hint"}
              onChange={event=>update({foreignNumber:event.target.value})}/>
            <span id="cari-create-foreign-hint" className={styles.hint}>{TEXT.foreignNotice}</span><FieldError id="cari-create-foreign-number-error" message={errors.foreignNumber}/>
          </div>
          </>:
          <div className={styles.field}>
            <label htmlFor="cari-create-tax-identity">{TEXT.taxIdentity}</label>
            <input id="cari-create-tax-identity" inputMode="numeric" autoComplete="off" maxLength={32} value={values.taxIdentityNumber??''}
              aria-invalid={errors.taxIdentityNumber?true:undefined} aria-describedby={errors.taxIdentityNumber?"cari-create-tax-hint cari-create-tax-error":"cari-create-tax-hint"} onChange={event=>update({taxIdentityNumber:event.target.value})}/>
            <span id="cari-create-tax-hint" className={styles.hint}>{TEXT.taxNotice}</span><FieldError id="cari-create-tax-error" message={errors.taxIdentityNumber}/>
          </div>}
          <CariRoleFieldset
            idPrefix="cari-create"
            legend={TEXT.roles}
            value={values.roles}
            onChange={(roles) => update({ roles })}
            error={errors.roles}
          />
        </fieldset>

        {checkingTax?<p role="status">{TEXT.taxChecking}</p>:null}
        {taxUnavailable?<p role="alert">{TEXT.taxUnavailable}</p>:null}
        {taxWarning!==null?<div role="status"><p>{TEXT.taxDuplicates}</p><ul>{taxWarning.duplicates.map(row=><li key={row.partyId}>{row.code} · {row.legalName}</li>)}</ul></div>:null}
        <CommandAttemptNotice
          state={attempt.state}
          onRetry={() =>
            attempt.retry(async () => {
              /**
               * A fresh, authorized, acknowledged read in THIS context — not the
               * grant the first send rode on, and not merely a promise that
               * resolved. A refetch can settle from cache or be cancelled and
               * reverted and still resolve, so the recorded-read counter has to
               * have MOVED: that is the only evidence a read actually landed.
               */
              if (!canCreate) return false
              const before = contractReadSeq()
              await probe.refetch()
              return contractReadSeq() > before && isCommandContractReady(contractContext)
            })
          }
          onAbandon={attempt.abandon}
          onAcknowledge={attempt.abandon}
          repeatsUnresolved={repeatsUnresolved}
          abandonedDetail={atomicAbandoned ? TEXT.atomicAbandoned : undefined}
          unresolvedRef={unresolvedRef}
        />

        <div className={styles.actions}>
          <button
            type="submit"
            className={styles.primary}
            disabled={!canSubmit}
            aria-busy={phase === 'submitting' || undefined}
          >
            {phase === 'submitting' ? TEXT.submitting : checkingTax ? TEXT.taxChecking : taxWarning!==null ? TEXT.taxConfirm : TEXT.submit}
          </button>
        </div>
      </form>
    </section>
  )
}

function FieldError({ id, message }: { readonly id: string; readonly message?: string }) {
  if (!message) return null
  return (
    <p id={id} className={styles.error}>
      {message}
    </p>
  )
}

function Fact({ label, value }: { readonly label: string; readonly value: string }) {
  return (
    <div className={styles.fact}>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  )
}
