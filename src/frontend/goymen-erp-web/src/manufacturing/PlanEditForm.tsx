import { PaintSelectionEditor } from './PaintSelectionEditor'
import { PAINT_SELECTION_TEXT } from './paintSelectionText'
import type { PlanProcessSpecView } from './contract'
/**
 * MFG-PLAN-EDIT: the Draft plan's edit form, inside the plan detail.
 *
 * It starts from the plan's CURRENT content — the last history entry, which carries the Inventory label version
 * accepted for each roll — and sends the new content as a whole. The work center, the planned inputs (keep, change kg,
 * remove, add from Inventory's candidate read) and the target may change; the process never does. The server decides
 * every rule again (`ProductionPlan.Revise`) and revalidates each roll's exact label version; this form only refuses
 * what it can already see (missing fields, a roll with no label version, a change of nothing) so nothing is sent for
 * it. Reads follow the create form's pattern: the auth boundary hears a 401/403 and a superseded read is dropped.
 *
 * M01.2: a plan's stored cut lines (the current revision's) travel in every revision it sends — the server would read
 * an omitted member as "no cut lines" and clear them.
 *
 * M01.3: the cut lines are edited here with the shared editor: the stored rows open with their ids, list order and
 * values; a row's value, its place in the list, an added row (explicit `Sıra no`, new id minted once) or a removed row
 * is a real change. A stored definition keeps at least one row — r1 has no clear — and an invalid row sends nothing.
 *
 * Üretim U2-a / U2-b1: the stored line speed and process spec are not edited here yet (U2-c); like the cut lines they
 * travel unchanged in every revision, since the server reads an omitted member as "none" and would clear them.
 *
 * AG-179 / MRK-231: `RevisePlanRequestV1` carries no slitting spec, so the server keeps the stored one. The net usable
 * width is therefore shown READ-ONLY here (the stored value, or that none was entered) — never an editable field whose
 * change the server would silently ignore — and the preview keeps sending the stored spec.
 */

import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react'
import { fetchWorkCenters } from '../organization/api'
import type { WorkCenterSummary } from '../organization/contract'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { isKilogramText, type ProductionPlanView } from './contract'
import { CUT_LINE_TEXT, PLAN_EDIT_TEXT } from './planEditText'
import { SLITTING_NET_WIDTH_TEXT, TARGET_BASIS_LABEL } from './manufacturingText'
import { PLAN_FORM_TEXT, readFailureText } from './planText'
import type { CapturedPlanCommercialContext, PlanRevision } from './planRevisionContract'
import { sameLineSpeed, sameProcessSpec, type PlanTargetBasis, type RevisePlanRequest } from './planCommandApi'
import { CutToLengthLinesEditor } from './CutToLengthLinesEditor'
import { fetchParentRollCandidates, type ParentRollCandidate, type ParentRollCandidates } from './planReferences'
import { PlanPreviewPanel } from './PlanPreviewPanel'
import {
  cutToLengthDraftInput,
  cutToLengthDrafts,
  cutToLengthSpecRequest,
  planPreviewInput,
  usePlanPreview,
  type CutToLengthLineDraft,
} from './usePlanPreview'
import styles from './PlanPage.module.css'
import { Button } from '../ui/Button'

type ReadState<T> =
  | { readonly type: 'idle' | 'loading' }
  | { readonly type: 'ready'; readonly data: T }
  | { readonly type: 'failed'; readonly message: string }

interface EditRow {
  readonly parentRollId: string
  /** Known only for a roll added from the candidate read in this form. */
  readonly labelCode: string | null
  readonly labelVersion: string | null
  /** Immutable commercial ownership/account provenance captured when this planned input was accepted. */
  readonly commercialContext: CapturedPlanCommercialContext | null
  readonly plannedKg: string
}

export interface PlanEditFormProps {
  readonly companyId: string
  readonly plan: ProductionPlanView
  readonly current: PlanRevision
  readonly busy: boolean
  readonly onSubmit: (request: RevisePlanRequest) => void
  readonly onCancel: () => void
}

function positiveKilograms(value: string): boolean {
  return isKilogramText(value) && /[1-9]/.test(value)
}

/** The server's lossless text: no insignificant trailing fractional zero. */
function canonicalKilograms(value: string): string {
  if (!value.includes('.')) return value
  return value.replace(/0+$/, '').replace(/\.$/, '')
}

function sameCommercialContext(
  current: CapturedPlanCommercialContext | null,
  sent: CapturedPlanCommercialContext | null,
): boolean {
  if (current === null || sent === null) return current === sent
  return (
    current.partyId.toLowerCase() === sent.partyId.toLowerCase() &&
    current.companyPartyAccountId.toLowerCase() === sent.companyPartyAccountId.toLowerCase() &&
    current.partyVersion === sent.partyVersion &&
    current.accountVersion === sent.accountVersion
  )
}

/** Exact cut-line equality against the current revision: list order, ids, signed sequences, lengths and counts. */
function sameCutLines(current: PlanRevision, request: RevisePlanRequest): boolean {
  const sent = request.cutToLengthSpec
  if (sent === undefined || current.cutToLengthSpec === null) return sent === undefined && current.cutToLengthSpec === null
  return (
    current.cutToLengthSpec.lines.length === sent.lines.length &&
    current.cutToLengthSpec.lines.every((line, index) => {
      const requested = sent.lines[index]
      return (
        line.lineId.toLowerCase() === requested.lineId.toLowerCase() &&
        line.sequence === requested.sequence &&
        line.lengthMm === canonicalKilograms(requested.lengthMm) &&
        line.count === requested.count
      )
    })
  )
}

function sameContent(current: PlanRevision, request: RevisePlanRequest): boolean {
  const target = request.target
  const sameTarget = target === null
    ? current.target === null
    : current.target?.basis === target.basis && current.target.kg === canonicalKilograms(target.kg)
  return (
    current.workCenterId === request.workCenterId &&
    sameTarget &&
    sameCutLines(current, request) &&
    sameLineSpeed(current.lineSpeedMetresPerMinute, request.lineSpeedMetresPerMinute) &&
    sameProcessSpec(current.processSpec, request.processSpec) &&
    current.inputs.length === request.inputs.length &&
    current.inputs.every((input, index) => {
      const sent = request.inputs[index]
      return (
        input.parentRollId === sent.parentRollId &&
        input.plannedKg === canonicalKilograms(sent.plannedKg) &&
        input.expectedLabelVersion === sent.expectedLabelVersion &&
        sameCommercialContext(input.commercialContext, sent.commercialContext ?? null)
      )
    })
  )
}

export function PlanEditForm({ companyId, plan, current, busy, onSubmit, onCancel }: PlanEditFormProps) {
  const authBoundary = useAuthBoundary()
  const { capture: captureSecurity, report: reportSecurity } = authBoundary
  const [workCenters, setWorkCenters] = useState<ReadState<readonly WorkCenterSummary[]>>({ type: 'loading' })
  const [workCenterId, setWorkCenterId] = useState(current.workCenterId)
  const [rows, setRows] = useState<readonly EditRow[]>(() =>
    current.inputs.map((input) => ({
      parentRollId: input.parentRollId,
      labelCode: null,
      labelVersion: input.expectedLabelVersion,
      commercialContext: input.commercialContext,
      plannedKg: input.plannedKg,
    })),
  )
  const [targetBasis, setTargetBasis] = useState<'' | PlanTargetBasis>(
    current.target?.basis === 'InputMass' || current.target?.basis === 'GoodOutputMass' ? current.target.basis : '',
  )
  const [targetKg, setTargetKg] = useState(current.target?.kg ?? '')
  const [reason, setReason] = useState('')
  const [paintSpec, setPaintSpec] = useState<PlanProcessSpecView | null>(current.processSpec)
  const [paintQuantitiesValid, setPaintQuantitiesValid] = useState(true)
  const paintBlocked = plan.process === 'Paint' && !paintQuantitiesValid
  // M01.3: the stored lines as authored rows (same ids, order and values); a null plan starts with none.
  const [cutLines, setCutLines] = useState<readonly CutToLengthLineDraft[]>(() => cutToLengthDrafts(current.cutToLengthSpec))
  const released = plan.requiresReapproval === true
  const storedCut = current.cutToLengthSpec !== null
  const cutEditable = plan.process === 'CutToLength' || storedCut
  // A stored definition is always sent (an empty one is refused, never a clear); a plan without one sends rows only
  // when the user explicitly added some.
  const cutInput = storedCut || cutLines.length > 0 ? cutToLengthDraftInput(cutLines) : null
  const [search, setSearch] = useState('')
  const [candidates, setCandidates] = useState<ReadState<ParentRollCandidates>>({ type: 'idle' })
  const [formError, setFormError] = useState<string | null>(null)
  const candidateGeneration = useRef(0)

  useEffect(() => {
    const controller = new AbortController()
    async function read() {
      const security = captureSecurity()
      const outcome = await fetchWorkCenters(companyId, controller.signal)
      if (controller.signal.aborted) return
      if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
        reportSecurity(outcome.status, security)
      }
      setWorkCenters(
        outcome.type === 'ok-single'
          ? { type: 'ready', data: outcome.data }
          : { type: 'failed', message: readFailureText(PLAN_FORM_TEXT.workCenter, outcome) },
      )
    }
    void read()
    return () => {
      controller.abort()
      candidateGeneration.current += 1
    }
  }, [captureSecurity, companyId, reportSecurity])

  const readCandidates = useCallback(async () => {
    const generation = ++candidateGeneration.current
    setCandidates({ type: 'loading' })
    const security = captureSecurity()
    const outcome = await fetchParentRollCandidates(companyId, search)
    if (generation !== candidateGeneration.current) return
    if (outcome.type === 'http' && (outcome.status === 401 || outcome.status === 403)) {
      reportSecurity(outcome.status, security)
    }
    setCandidates(
      outcome.type === 'ok-single'
        ? { type: 'ready', data: outcome.data }
        : { type: 'failed', message: readFailureText(PLAN_FORM_TEXT.parentRoll, outcome) },
    )
  }, [captureSecurity, companyId, reportSecurity, search])

  // AT-061 / AT-062: the same button-less backend preview as the create form, for the content being edited. It writes
  // nothing and never gates the revision below (the reason is not part of what is calculated).
  const previewInput = planPreviewInput(
    workCenterId,
    rows.map((row) => ({
      parentRollId: row.parentRollId,
      label: row.labelCode ?? row.parentRollId,
      labelVersion: row.labelVersion,
      commercialContext: row.commercialContext,
      plannedKg: row.plannedKg,
    })),
    targetBasis,
    targetKg,
    undefined,
    cutInput,
  )
  const preview = usePlanPreview(companyId, paintBlocked ? { type: 'incomplete', reasons: [PAINT_SELECTION_TEXT.invalidQuantities] } : previewInput.type === 'ready' ? {
    type: 'ready',
    request: {
      ...previewInput.request,
      ...(plan.slittingSpec === null ? {} : { slittingSpec: plan.slittingSpec }),
      ...(current.lineSpeedMetresPerMinute === null ? {} : { lineSpeedMetresPerMinute: current.lineSpeedMetresPerMinute }),
      ...((plan.process === 'Paint' ? paintSpec : current.processSpec) === null ? {} : { processSpec: (plan.process === 'Paint' ? paintSpec : current.processSpec) as PlanProcessSpecView }),
    },
  } : previewInput, authBoundary)

  function labelOf(parentRollId: string): string {
    return rows.find((row) => row.parentRollId === parentRollId)?.labelCode ?? parentRollId
  }

  function workCenterLabel(id: string): string {
    const found = workCenters.type === 'ready' ? workCenters.data.find((workCenter) => workCenter.id === id) : undefined
    return found === undefined ? id : `${found.code} — ${found.name}`
  }

  function addCandidate(candidate: ParentRollCandidate) {
    if (!candidate.draftSelectable) return
    setRows((existing) => {
      const index = existing.findIndex((row) => row.parentRollId === candidate.labelId)
      if (index < 0) {
        return [...existing, {
          parentRollId: candidate.labelId,
          labelCode: candidate.labelCode,
          labelVersion: candidate.labelVersion,
          commercialContext: released ? current.inputs[0].commercialContext : null,
          plannedKg: '',
        }]
      }
      // A kept roll re-read from Inventory: its current label version replaces the one the plan accepted.
      return existing.map((row, position) => position === index
        ? { ...row, labelCode: candidate.labelCode, labelVersion: candidate.labelVersion }
        : row)
    })
  }

  function submit(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    if (workCenterId === '' || rows.length === 0 || rows.some((row) => !positiveKilograms(row.plannedKg))) {
      setFormError(PLAN_FORM_TEXT.formRequired)
      return
    }
    if (rows.some((row) => row.labelVersion === null)) {
      setFormError(PLAN_EDIT_TEXT.legacyRequired)
      return
    }
    if ((targetBasis === '') !== (targetKg === '') || (targetKg !== '' && !positiveKilograms(targetKg))) {
      setFormError(PLAN_FORM_TEXT.targetPair)
      return
    }
    const cutReasons: string[] = []
    const cutToLengthSpec = cutInput === null ? null : cutToLengthSpecRequest(cutInput, cutReasons)
    if (cutReasons.length > 0) {
      setFormError(cutReasons.join(' '))
      return
    }
    const trimmed = reason.trim()
    if (trimmed.length === 0 || trimmed.length > 256) {
      setFormError(PLAN_EDIT_TEXT.reasonRequired)
      return
    }
    if (plan.process === 'Paint' && paintSpec?.paintSelection === undefined) { setFormError(PAINT_SELECTION_TEXT.required); return }
    if (paintBlocked) { setFormError(PAINT_SELECTION_TEXT.invalidQuantities); return }
    const request: RevisePlanRequest = {
      expectedVersion: plan.version,
      workCenterId,
      inputs: rows.map((row) => ({
        parentRollId: row.parentRollId,
        plannedKg: row.plannedKg,
        expectedLabelVersion: row.labelVersion as string,
        commercialContext: row.commercialContext,
      })),
      target: targetBasis === '' ? null : { basis: targetBasis, kg: targetKg },
      reason: trimmed,
      ...(cutToLengthSpec === null ? {} : { cutToLengthSpec }),
      // U2-a / U2-b1: values this form does not edit travel unchanged; an omitted member would clear them on the server.
      ...(current.lineSpeedMetresPerMinute === null ? {} : { lineSpeedMetresPerMinute: current.lineSpeedMetresPerMinute }),
      ...((plan.process === 'Paint' ? paintSpec : current.processSpec) === null ? {} : { processSpec: (plan.process === 'Paint' ? paintSpec : current.processSpec) as PlanProcessSpecView }),
    }
    if (sameContent(current, request)) {
      setFormError(PLAN_EDIT_TEXT.noChange)
      return
    }
    setFormError(null)
    onSubmit(request)
  }

  const knownWorkCenter = workCenters.type === 'ready'
    && workCenters.data.some((workCenter) => workCenter.id === current.workCenterId)

  return (
    <section className={styles.commandCard} aria-labelledby="manufacturing-plan-edit-heading">
      <h2 id="manufacturing-plan-edit-heading">{released ? PLAN_EDIT_TEXT.recalculateHeading : PLAN_EDIT_TEXT.formHeading}</h2>
      {plan.process === 'Paint' ? <PaintSelectionEditor companyId={companyId} value={paintSpec} disabled={busy} onChange={setPaintSpec} onValidityChange={setPaintQuantitiesValid} /> : null}
      {released ? <p className={styles.note}>{PLAN_EDIT_TEXT.recalculateNote}</p> : null}
      {formError === null ? null : <p className={styles.error} role="alert">{formError}</p>}
      <form className={styles.form} onSubmit={submit} noValidate>
        <fieldset disabled={busy || released}>
          <legend>{PLAN_FORM_TEXT.workCenter}</legend>
          <p className={styles.note}>{PLAN_EDIT_TEXT.processNote(plan.process)}</p>
          {workCenters.type === 'loading' ? <p role="status">{PLAN_FORM_TEXT.workCentersLoading}</p> : null}
          {workCenters.type === 'failed' ? <p role="alert">{workCenters.message}</p> : null}
          <select aria-label={PLAN_FORM_TEXT.workCenter} value={workCenterId} onChange={(event) => setWorkCenterId(event.target.value)}>
            {knownWorkCenter ? null : <option value={current.workCenterId}>{current.workCenterId}{PLAN_EDIT_TEXT.currentSuffix}</option>}
            {workCenters.type === 'ready'
              ? workCenters.data.map((workCenter) => (
                  <option key={workCenter.id} value={workCenter.id}>
                    {workCenter.code} — {workCenter.name}{workCenter.isActive ? '' : PLAN_FORM_TEXT.inactiveSuffix}
                    {workCenter.id === current.workCenterId ? PLAN_EDIT_TEXT.currentSuffix : ''}
                  </option>
                ))
              : null}
          </select>
        </fieldset>

        <fieldset disabled={busy}>
          <legend>{PLAN_FORM_TEXT.plannedInputs}</legend>
          <p className={styles.note}>{PLAN_EDIT_TEXT.inputsNote}</p>
          {rows.length === 0 ? <p>{PLAN_EDIT_TEXT.noInputs}</p> : (
            <div className={styles.tableWrap}>
              <table className={styles.table}>
                <thead>
                  <tr>
                    <th scope="col">{PLAN_FORM_TEXT.parentRoll}</th>
                    <th scope="col">{PLAN_FORM_TEXT.labelVersion}</th>
                    <th scope="col">{PLAN_FORM_TEXT.plannedKg}</th>
                    <th scope="col">{PLAN_FORM_TEXT.action}</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row) => {
                    const name = row.labelCode ?? row.parentRollId
                    return (
                      <tr key={row.parentRollId}>
                        <th scope="row">
                          {row.labelCode === null ? null : <>{row.labelCode}<br /></>}
                          <span className={styles.mono}>{row.parentRollId}</span>
                        </th>
                        <td>{row.labelVersion ?? <span className={styles.error}>{PLAN_EDIT_TEXT.legacyLabel}</span>}</td>
                        <td>
                          <input
                            aria-label={PLAN_FORM_TEXT.plannedKgFor(name)}
                            inputMode="decimal"
                            value={row.plannedKg}
                            onChange={(event) => {
                              const value = event.target.value
                              setRows((existing) => existing.map((candidate) =>
                                candidate.parentRollId === row.parentRollId ? { ...candidate, plannedKg: value } : candidate))
                            }}
                          />
                        </td>
                        <td>
                          <Button
                            type="button"
                            aria-label={PLAN_EDIT_TEXT.removeFor(name)}
                            onClick={() => setRows((existing) =>
                              existing.filter((candidate) => candidate.parentRollId !== row.parentRollId))}
                          >
                            {PLAN_FORM_TEXT.remove}
                          </Button>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
          <div className={styles.searchRow}>
            <label htmlFor="plan-edit-roll-search">{PLAN_EDIT_TEXT.search}</label>
            <input id="plan-edit-roll-search" maxLength={64} value={search} onChange={(event) => setSearch(event.target.value)} />
            <Button type="button" onClick={() => void readCandidates()}>{PLAN_EDIT_TEXT.searchAction}</Button>
          </div>
          {candidates.type === 'loading' ? <p role="status">{PLAN_FORM_TEXT.rollsLoading}</p> : null}
          {candidates.type === 'failed' ? <p role="alert">{candidates.message}</p> : null}
          {candidates.type === 'ready' ? (
            <div className={styles.tableWrap}>
              <table className={styles.table}>
                <thead>
                  <tr><th scope="col">{PLAN_FORM_TEXT.label}</th><th scope="col">{PLAN_EDIT_TEXT.version}</th><th scope="col">{PLAN_FORM_TEXT.physicalKg}</th><th scope="col">{PLAN_FORM_TEXT.choice}</th></tr>
                </thead>
                <tbody>
                  {candidates.data.items.map((candidate) => {
                    const row = rows.find((existing) => existing.parentRollId === candidate.labelId)
                    const label = !candidate.draftSelectable
                      ? PLAN_FORM_TEXT.unselectable
                      : row === undefined
                        ? PLAN_FORM_TEXT.add
                        : row.labelVersion === candidate.labelVersion
                          ? PLAN_EDIT_TEXT.inPlan
                          : PLAN_EDIT_TEXT.updateVersion
                    return (
                      <tr key={candidate.labelId}>
                        <th scope="row">{candidate.labelCode}<div className={styles.mono}>{candidate.labelId}</div></th>
                        <td>{candidate.labelVersion}</td>
                        <td>{candidate.physicalKg} kg</td>
                        <td>
                          <Button
                            type="button"
                            disabled={label === PLAN_FORM_TEXT.unselectable || label === PLAN_EDIT_TEXT.inPlan}
                            aria-label={`${candidate.labelCode} ${label}`}
                            onClick={() => addCandidate(candidate)}
                          >
                            {label}
                          </Button>
                          {!candidate.draftSelectable ? <div className={styles.muted}>{candidate.draftRefusalCode}</div> : null}
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          ) : null}
        </fieldset>

        <fieldset disabled={busy || released}>
          <legend>{PLAN_FORM_TEXT.optionalTarget}</legend>
          <div className={styles.formGrid}>
            <label htmlFor="plan-edit-target-basis">{PLAN_FORM_TEXT.targetBasis}</label>
            <select
              id="plan-edit-target-basis"
              value={targetBasis}
              onChange={(event) => setTargetBasis(event.target.value as '' | PlanTargetBasis)}
            >
              <option value="">{PLAN_FORM_TEXT.targetNone}</option>
              <option value="InputMass">{TARGET_BASIS_LABEL.InputMass}</option>
              <option value="GoodOutputMass">{TARGET_BASIS_LABEL.GoodOutputMass}</option>
            </select>
            <label htmlFor="plan-edit-target-kg">{PLAN_FORM_TEXT.targetKg}</label>
            <input id="plan-edit-target-kg" inputMode="decimal" value={targetKg} onChange={(event) => setTargetKg(event.target.value)} />
          </div>
        </fieldset>

        {plan.process === 'Slitting' ? <StoredNetWidth plan={plan} /> : null}

        {cutEditable ? (
          <fieldset disabled={busy || released}>
            <legend>{CUT_LINE_TEXT.legend}</legend>
            <CutToLengthLinesEditor idPrefix="plan-edit-cut" lines={cutLines} onChange={setCutLines} keepOne={storedCut} />
          </fieldset>
        ) : null}

        <PlanPreviewPanel state={preview} labelOf={labelOf} workCenterLabel={workCenterLabel} />

        <fieldset disabled={busy}>
          <legend>{PLAN_EDIT_TEXT.reasonLabel}</legend>
          <label htmlFor="plan-edit-reason">{PLAN_EDIT_TEXT.reasonLabel}</label>
          <input
            id="plan-edit-reason"
            maxLength={256}
            value={reason}
            onChange={(event) => setReason(event.target.value)}
          />
          <p className={styles.muted}>{PLAN_EDIT_TEXT.reasonHelp}</p>
        </fieldset>

        <div className={styles.actions}>
          <Button variant="primary" type="submit" disabled={busy} aria-busy={busy}>
            {busy ? PLAN_EDIT_TEXT.saving : PLAN_EDIT_TEXT.save}
          </Button>
          <Button type="button" disabled={busy} onClick={onCancel}>{PLAN_EDIT_TEXT.cancel}</Button>
        </div>
      </form>
    </section>
  )
}

/** AG-179: the stored net usable width, read-only; a revision cannot change it (the server keeps the stored spec). */
function StoredNetWidth({ plan }: { readonly plan: ProductionPlanView }) {
  const T = SLITTING_NET_WIDTH_TEXT
  const spec = plan.slittingSpec
  const netWidth = spec?.netUsableWidthMm ?? null
  return (
    <section aria-labelledby="plan-edit-net-width-heading" data-testid="plan-edit-net-width">
      <h3 id="plan-edit-net-width-heading">{T.readOnlyHeading}</h3>
      {spec === null ? (
        <p className={styles.note} data-state="no-definition">{T.readOnlyNoDefinition}</p>
      ) : (
        <>
          <dl>
            <dt>{T.label}</dt>
            <dd data-state={netWidth === null ? 'missing' : 'stored'}>
              {netWidth === null ? T.readOnlyMissing : T.readOnlyValue(netWidth)}
            </dd>
          </dl>
          <p className={styles.note}>{T.readOnlyNote}</p>
          {netWidth === null ? <p className={styles.error} data-state="missing">{T.readOnlyMissingNote}</p> : null}
        </>
      )}
    </section>
  )
}
