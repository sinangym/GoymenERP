/**
 * Ayarlar > Masraf merkezleri — İP-15 / FNS-D145 (YOL-D72). The company's two-level cost centers (department → line/plant)
 * on `settings.cost-centers.manage` (company-wide, not Critical, granted to no role here; the grant is a human gate).
 *
 * The list starts empty: nothing is seeded and the screen suggests no department or line. Adding takes a code (fixed for
 * good, unique in the company), a name and a required reason; a line is added under one department and stays there. A new
 * version changes the name or the active flag against the expected version. Nothing is deleted: a cost center no longer used
 * is made inactive (the server refuses to deactivate a department with an active line). Each write carries an
 * Idempotency-Key and is audited server-side.
 *
 * Remounted per committed context and route entry; a group (multi-company) context shows the no-company state; a version
 * conflict or a vanished row closes the form and re-reads; an unknown outcome keeps the same Idempotency-Key for "retry".
 */

import { EditedAttemptNotice } from './EditedAttemptNotice'
import { useState, type FormEvent } from 'react'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { SETTINGS_CAPABILITY } from './capabilities'
import type { CommandOutcome } from './discountLimitApi'
import { createCostCenter, fetchCostCenters, recordCostCenterVersion } from './costCenterApi'
import {
  COST_CENTER_DEPARTMENT_KINDS,
  COST_CENTER_INPUT,
  COST_CENTER_LEVEL,
  isCostCenterDepartmentKind,
  COST_CENTER_STALE_CODES,
  type CostCenter,
  type CostCenterListView,
} from './costCenterContract'
import { isReferenceListCode, normalizeReferenceListName } from './referenceListContract'
import { COST_CENTER_DEPARTMENT_KIND_LABEL, COST_CENTER_TEXT as T, costCenterRefusalText } from './costCenterText'
import { Frame, stateOf, useBoundaryRead } from './SalesPolicyParts'
import { useCommandAttempt, type AttemptStatus } from './useCommandAttempt'
import styles from './settings.module.css'

export function CostCenterPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <CostCenterScreen key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function CostCenterScreen({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const ready = namespace !== null && singleCompany && hasCapability(shell, SETTINGS_CAPABILITY.costCenters)
  const read = useBoundaryRead([namespace ?? 'no-context', shell.routeEntryGeneration, 'settings-cost-centers'], ready, (signal) =>
    fetchCostCenters(companyId ?? '', signal),
  )

  if (!singleCompany) {
    return (
      <Frame title={T.title} intro={T.intro}>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      </Frame>
    )
  }

  if (!ready || companyId === null) {
    return (
      <Frame title={T.title} intro={T.intro}>
        <StateBlock state={{ kind: 'not-found' }} subject={T.subject} />
      </Frame>
    )
  }

  const state = stateOf<CostCenterListView>(read.isPending, read.data)
  return (
    <Frame title={T.title} intro={T.intro}>
      {state.kind !== 'ready' ? (
        <StateBlock state={state} subject={T.subject} onRetry={() => void read.refetch()} />
      ) : (
        <ListBody view={state.data} companyId={companyId} onChanged={() => void read.refetch()} />
      )}
    </Frame>
  )
}

type Editing =
  | { readonly mode: 'add-department' }
  | { readonly mode: 'add-line'; readonly departmentId: string }
  | { readonly mode: 'edit'; readonly id: string }
  | null

function ListBody({
  view,
  companyId,
  onChanged,
}: {
  readonly view: CostCenterListView
  readonly companyId: string
  readonly onChanged: () => void
}) {
  const [editing, setEditing] = useState<Editing>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const byId = new Map(view.costCenters.map((row) => [row.id, row]))
  const edited = editing?.mode === 'edit' ? (byId.get(editing.id) ?? null) : null
  const lineParent = editing?.mode === 'add-line' ? (byId.get(editing.departmentId) ?? null) : null
  const finish = (text: string | null) => {
    setEditing(null)
    setNotice(text)
    if (text !== null) onChanged()
  }
  const open = (next: Editing) => {
    setNotice(null)
    setEditing(next)
  }

  return (
    <>
      {notice !== null ? (
        <p role="status" className={styles.notice}>
          {notice}
        </p>
      ) : null}
      {view.costCenters.length === 0 ? (
        <p className={styles.muted}>{T.empty}</p>
      ) : (
        <table className={styles.table}>
          <caption>{T.caption}</caption>
          <thead>
            <tr>
              <th scope="col">{T.columnLevel}</th>
              <th scope="col">{T.columnCode}</th>
              <th scope="col">{T.columnName}</th>
              <th scope="col">{T.columnStatus}</th>
              <th scope="col">{T.columnVersion}</th>
              <th scope="col">{T.columnRecorded}</th>
              <th scope="col">{T.columnActions}</th>
            </tr>
          </thead>
          <tbody>
            {view.costCenters.map((row) => (
              <tr key={row.id}>
                <td>
                  {row.parentId === null
                    ? T.departmentOf(row.departmentKind === null ? '' : COST_CENTER_DEPARTMENT_KIND_LABEL[row.departmentKind])
                    : T.lineOf(byId.get(row.parentId)?.code ?? '')}
                </td>
                <td>{row.code}</td>
                <td>{row.name}</td>
                <td>{row.active ? T.active : T.inactive}</td>
                <td>{row.version}</td>
                <td>
                  <code>{row.recordedBy}</code> · <time dateTime={row.recordedAtUtc}>{row.recordedAtUtc}</time>
                </td>
                <td>
                  <Button
                    type="button"
                    variant="ghost"
                    aria-label={`${row.code}: ${T.edit}`}
                    aria-expanded={editing?.mode === 'edit' && editing.id === row.id}
                    onClick={() => open({ mode: 'edit', id: row.id })}
                  >
                    {T.edit}
                  </Button>
                  {row.level === COST_CENTER_LEVEL.department && row.active ? (
                    <Button
                      type="button"
                      variant="ghost"
                      aria-label={`${row.code}: ${T.addLine}`}
                      onClick={() => open({ mode: 'add-line', departmentId: row.id })}
                    >
                      {T.addLine}
                    </Button>
                  ) : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {editing?.mode === 'add-department' ? (
        <AddForm parent={null} companyId={companyId} onDone={finish} />
      ) : lineParent !== null ? (
        <AddForm key={lineParent.id} parent={lineParent} companyId={companyId} onDone={finish} />
      ) : edited !== null ? (
        <EditForm key={`${edited.id}::${edited.version}`} row={edited} companyId={companyId} onDone={finish} />
      ) : (
        <div className={styles.actions}>
          <Button type="button" variant="primary" onClick={() => open({ mode: 'add-department' })}>
            {T.addDepartment}
          </Button>
        </div>
      )}
    </>
  )
}

function AddForm({
  parent,
  companyId,
  onDone,
}: {
  readonly parent: CostCenter | null
  readonly companyId: string
  readonly onDone: (notice: string | null) => void
}) {
  // Empty fields: the screen never proposes a code or a name (nothing seeded).
  const [code, setCode] = useState('')
  const [kind, setKind] = useState('')
  const [name, setName] = useState('')
  const [reason, setReason] = useState('')
  const [kindMissing, setKindMissing] = useState(false)
  const attempt = useCommandAttempt<true>()
  const normalizedName = normalizeReferenceListName(name)
  const formId = parent === null ? 'cost-center-add-department' : `cost-center-add-line-${parent.id}`

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!isReferenceListCode(code) || normalizedName === null) return
    // A department needs one of the seven FNS-D145 kinds (no default is proposed); a line has none of its own.
    const departmentKind = parent === null ? (isCostCenterDepartmentKind(kind) ? kind : null) : null
    if (parent === null && departmentKind === null) {
      setKindMissing(true)
      return
    }
    const body = {
      level: parent === null ? COST_CENTER_LEVEL.department : COST_CENTER_LEVEL.line,
      departmentKind,
      parentId: parent?.id ?? null,
      code,
      name: normalizedName,
      reason: reason.trim(),
    }
    const outcome = await attempt.run(body, (idempotencyKey) => createCostCenter({ companyId, idempotencyKey }, body))
    if (outcome.type === 'applied') onDone(outcome.replayed ? T.savedReplay : T.saved)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-labelledby={`${formId}-heading`}>
      <h3 id={`${formId}-heading`}>{parent === null ? T.addDepartmentHeading : T.addLineHeading(parent.code)}</h3>
      <p className={styles.muted}>{T.singleDeciderNote}</p>
      {parent === null ? (
        <Field label={T.kindLabel} help={T.kindHelp} error={kindMissing && !isCostCenterDepartmentKind(kind) ? T.kindError : undefined}>
          {(control) => (
            <select {...control} required value={kind} onChange={(event) => setKind(event.target.value)}>
              <option value="">{T.kindPlaceholder}</option>
              {COST_CENTER_DEPARTMENT_KINDS.map((value) => (
                <option key={value} value={value}>
                  {COST_CENTER_DEPARTMENT_KIND_LABEL[value]}
                </option>
              ))}
            </select>
          )}
        </Field>
      ) : null}
      <Field label={T.codeLabel} help={T.codeHelp} error={code.length > 0 && !isReferenceListCode(code) ? T.codeError : undefined}>
        {(control) => (
          <input
            {...control}
            type="text"
            required
            autoComplete="off"
            maxLength={COST_CENTER_INPUT.codeMaximumLength}
            value={code}
            onChange={(event) => setCode(event.target.value)}
          />
        )}
      </Field>
      <NameField value={name} onChange={setName} />
      <ReasonInput value={reason} onChange={setReason} />
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} onCancel={() => onDone(null)} />
    </form>
  )
}

function EditForm({
  row,
  companyId,
  onDone,
}: {
  readonly row: CostCenter
  readonly companyId: string
  readonly onDone: (notice: string | null) => void
}) {
  // The form starts from the stored latest version, never from an invented value.
  const [name, setName] = useState(row.name)
  const [active, setActive] = useState(row.active)
  const [reason, setReason] = useState('')
  const attempt = useCommandAttempt<true>()
  const normalizedName = normalizeReferenceListName(name)
  const formId = `cost-center-edit-${row.id}`

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (normalizedName === null) return
    const body = { expectedVersion: row.version, name: normalizedName, active, reason: reason.trim() }
    const outcome = await attempt.run(body, (idempotencyKey) =>
      recordCostCenterVersion({ companyId, idempotencyKey }, row.id, body),
    )
    if (outcome.type === 'applied') {
      onDone(outcome.replayed ? T.savedReplay : T.saved)
      return
    }
    const stale = staleRefusal(outcome)
    if (stale !== null) onDone(stale)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-labelledby={`${formId}-heading`}>
      <h3 id={`${formId}-heading`}>{T.editHeading(row.code)}</h3>
      <p className={styles.muted}>{T.singleDeciderNote}</p>
      <NameField value={name} onChange={setName} />
      <label className={styles.choice}>
        <input type="checkbox" checked={active} onChange={(event) => setActive(event.target.checked)} />
        {T.activeLabel}
      </label>
      <ReasonInput value={reason} onChange={setReason} />
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} onCancel={() => onDone(null)} />
    </form>
  )
}

function NameField({ value, onChange }: { readonly value: string; readonly onChange: (value: string) => void }) {
  return (
    <Field
      label={T.nameLabel}
      help={T.nameHelp}
      error={value.length > 0 && normalizeReferenceListName(value) === null ? T.nameError : undefined}
    >
      {(control) => (
        <input
          {...control}
          type="text"
          required
          autoComplete="off"
          maxLength={COST_CENTER_INPUT.nameMaximumLength}
          value={value}
          onChange={(event) => onChange(event.target.value)}
        />
      )}
    </Field>
  )
}

function ReasonInput({ value, onChange }: { readonly value: string; readonly onChange: (value: string) => void }) {
  return (
    <Field label={T.reasonLabel} help={T.reasonHelp}>
      {(control) => (
        <textarea
          {...control}
          required
          rows={3}
          maxLength={COST_CENTER_INPUT.reasonMaximumLength}
          value={value}
          onChange={(event) => onChange(event.target.value)}
        />
      )}
    </Field>
  )
}

/** A refusal after which the screen's copy is stale (the version moved, the row vanished): close and re-read. */
function staleRefusal<D>(outcome: CommandOutcome<D>): string | null {
  if (outcome.type !== 'refused' || outcome.code === null) return null
  return COST_CENTER_STALE_CODES.includes(outcome.code) ? costCenterRefusalText(outcome.status, outcome.code) : null
}

function Footer<D>({
  status,
  hasPendingRetry,
  onCancel,
}: {
  readonly status: AttemptStatus<D>
  readonly hasPendingRetry: boolean
  readonly onCancel: () => void
}) {
  return (
    <>
      {status.kind === 'refused' ? (
        <p role="alert" className={styles.error}>
          {costCenterRefusalText(status.status, status.code)}
        </p>
      ) : null}
      <EditedAttemptNotice status={status} />
      {status.kind === 'unknown' ? (
        <p role="alert" className={styles.error}>
          {T.unknownOutcome}
        </p>
      ) : null}
      <div className={styles.actions}>
        <Button type="submit" variant="primary" disabled={status.kind === 'busy'} aria-busy={status.kind === 'busy'}>
          {status.kind === 'busy' ? T.saving : hasPendingRetry ? T.retrySame : T.save}
        </Button>
        <Button type="button" variant="ghost" onClick={onCancel} disabled={status.kind === 'busy'}>
          {T.cancel}
        </Button>
      </div>
    </>
  )
}
