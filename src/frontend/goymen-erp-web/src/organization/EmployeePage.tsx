/**
 * Ayarlar > Organizasyon > Çalışanlar — İP-15 / FNS-D142 (ORG-07; Sinan #1189 7874130749). The company's minimal employee
 * list on `organization.employees.manage` (company-wide, not Critical, granted to no role here; the grant is a human gate).
 *
 * Minimal personal data: a code (fixed for good, unique in the company), a name, an optional ERP user link and the active
 * flag. The list starts empty and the screen proposes no value. A user is picked from the company's active members by
 * name (the server checks membership again and links a user to at most one active employee). Nothing is deleted: a
 * leaver is made inactive. Each write carries an Idempotency-Key and is audited server-side; an unknown outcome keeps the
 * same key for "retry"; a version conflict or a vanished row closes the form and re-reads.
 */

import { useRef, useState, type FormEvent } from 'react'
import { Button } from '../ui/Button'
import { Field } from '../ui/Field'
import { StateBlock } from '../shell/StateBlock'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import type { CommandOutcome } from '../settings/discountLimitApi'
import { EditedAttemptNotice } from '../settings/EditedAttemptNotice'
import { Frame, stateOf, useBoundaryRead } from '../settings/SalesPolicyParts'
import { useCommandAttempt, type AttemptStatus } from '../settings/useCommandAttempt'
import styles from '../settings/settings.module.css'
import { ORGANIZATION_CAPABILITY } from './capabilities'
import { createEmployee, fetchEmployeeUserChoices, fetchEmployees, recordEmployeeVersion } from './employeeApi'
import {
  EMPLOYEE_INPUT,
  EMPLOYEE_STALE_CODES,
  isEmployeeCode,
  normalizeEmployeeText,
  type Employee,
  type EmployeeUserChoices,
} from './employeeContract'
import { EMPLOYEE_TEXT as T, employeeRefusalText } from './employeeText'

export function EmployeePage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <EmployeeScreen key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function EmployeeScreen({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const ready = namespace !== null && singleCompany && hasCapability(shell, ORGANIZATION_CAPABILITY.employees)
  const list = useBoundaryRead([namespace ?? 'no-context', shell.routeEntryGeneration, 'organization-employees'], ready, (signal) =>
    fetchEmployees(companyId ?? '', signal),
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

  const state = stateOf<readonly Employee[]>(list.isPending, list.data)
  return (
    <Frame title={T.title} intro={T.intro}>
      {state.kind !== 'ready' ? (
        <StateBlock state={state} subject={T.subject} onRetry={() => void list.refetch()} />
      ) : (
        <ListBody rows={state.data} companyId={companyId} onChanged={() => void list.refetch()} />
      )}
    </Frame>
  )
}

type Editing = { readonly mode: 'add' } | { readonly mode: 'edit'; readonly id: string } | null

function userText(row: Employee): string {
  if (row.userId === null) return T.noValue
  return row.userDisplayName ?? T.userNameUnavailable
}

function ListBody({
  rows,
  companyId,
  onChanged,
}: {
  readonly rows: readonly Employee[]
  readonly companyId: string
  readonly onChanged: () => void
}) {
  const [editing, setEditing] = useState<Editing>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const edited = editing?.mode === 'edit' ? (rows.find((row) => row.id === editing.id) ?? null) : null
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
      {rows.length === 0 ? (
        <p className={styles.muted}>{T.empty}</p>
      ) : (
        <table className={styles.table}>
          <caption>{T.caption}</caption>
          <thead>
            <tr>
              <th scope="col">{T.columnCode}</th>
              <th scope="col">{T.columnName}</th>
              <th scope="col">{T.columnUser}</th>
              <th scope="col">{T.columnStatus}</th>
              <th scope="col">{T.columnVersion}</th>
              <th scope="col">{T.columnActions}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id}>
                <td>{row.code}</td>
                <td>{row.name}</td>
                <td>{userText(row)}</td>
                <td>{row.active ? T.active : T.inactive}</td>
                <td>{row.version}</td>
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
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {editing?.mode === 'add' ? (
        <AddForm companyId={companyId} onDone={finish} />
      ) : edited !== null ? (
        <EditForm key={`${edited.id}::${edited.version}`} row={edited} companyId={companyId} onDone={finish} />
      ) : (
        <div className={styles.actions}>
          <Button type="button" variant="primary" onClick={() => open({ mode: 'add' })}>
            {T.add}
          </Button>
        </div>
      )}
    </>
  )
}

interface LinkedUser {
  readonly id: string
  readonly name: string
}

function AddForm({ companyId, onDone }: { readonly companyId: string; readonly onDone: (notice: string | null) => void }) {
  // Empty fields: the screen never proposes a code, a name or a user.
  const [code, setCode] = useState('')
  const [name, setName] = useState('')
  const [user, setUser] = useState<LinkedUser | null>(null)
  const [reason, setReason] = useState('')
  const attempt = useCommandAttempt<true>()
  const normalizedName = normalizeEmployeeText(name, EMPLOYEE_INPUT.nameMaximumLength)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (!isEmployeeCode(code) || normalizedName === undefined) return
    const body = { code, name: normalizedName, userId: user?.id ?? null, reason: reason.trim() }
    const outcome = await attempt.run(body, (idempotencyKey) => createEmployee({ companyId, idempotencyKey }, body))
    if (outcome.type === 'applied') onDone(outcome.replayed ? T.savedReplay : T.saved)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-labelledby="employee-add-heading">
      <h3 id="employee-add-heading">{T.addHeading}</h3>
      <p className={styles.muted}>{T.singleDeciderNote}</p>
      <Field label={T.codeLabel} help={T.codeHelp} error={code.length > 0 && !isEmployeeCode(code) ? T.codeError : undefined}>
        {(control) => (
          <input
            {...control}
            type="text"
            required
            autoComplete="off"
            maxLength={EMPLOYEE_INPUT.codeMaximumLength}
            value={code}
            onChange={(event) => setCode(event.target.value)}
          />
        )}
      </Field>
      <NameField value={name} onChange={setName} />
      <UserPicker companyId={companyId} value={user} onChange={setUser} idPrefix="employee-add" />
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
  readonly row: Employee
  readonly companyId: string
  readonly onDone: (notice: string | null) => void
}) {
  // The form starts from the stored latest version, never from an invented value.
  const [name, setName] = useState(row.name)
  const [active, setActive] = useState(row.active)
  const [user, setUser] = useState<LinkedUser | null>(
    row.userId === null ? null : { id: row.userId, name: row.userDisplayName ?? T.userNameUnavailable },
  )
  const [reason, setReason] = useState('')
  const attempt = useCommandAttempt<true>()
  const normalizedName = normalizeEmployeeText(name, EMPLOYEE_INPUT.nameMaximumLength)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (normalizedName === undefined) return
    const body = { expectedVersion: row.version, name: normalizedName, userId: user?.id ?? null, active, reason: reason.trim() }
    const outcome = await attempt.run(body, (idempotencyKey) => recordEmployeeVersion({ companyId, idempotencyKey }, row.id, body))
    if (outcome.type === 'applied') {
      onDone(outcome.replayed ? T.savedReplay : T.saved)
      return
    }
    const stale = staleRefusal(outcome)
    if (stale !== null) onDone(stale)
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-labelledby={`employee-edit-${row.id}-heading`}>
      <h3 id={`employee-edit-${row.id}-heading`}>{T.editHeading(row.code)}</h3>
      <p className={styles.muted}>{T.singleDeciderNote}</p>
      <NameField value={name} onChange={setName} />
      <UserPicker companyId={companyId} value={user} onChange={setUser} idPrefix={`employee-edit-${row.id}`} />
      <label className={styles.choice}>
        <input type="checkbox" checked={active} onChange={(event) => setActive(event.target.checked)} />
        {T.activeLabel}
      </label>
      <ReasonInput value={reason} onChange={setReason} />
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} onCancel={() => onDone(null)} />
    </form>
  )
}

type SearchState =
  | { readonly kind: 'idle' }
  | { readonly kind: 'busy' }
  | { readonly kind: 'failed' }
  | { readonly kind: 'done'; readonly result: EmployeeUserChoices }

/** Picks one active company member by name; the server checks the membership again when the employee is saved. */
function UserPicker({
  companyId,
  value,
  onChange,
  idPrefix,
}: {
  readonly companyId: string
  readonly value: LinkedUser | null
  readonly onChange: (value: LinkedUser | null) => void
  readonly idPrefix: string
}) {
  const [query, setQuery] = useState('')
  const [search, setSearch] = useState<SearchState>({ kind: 'idle' })
  const controller = useRef<AbortController | null>(null)

  async function runSearch() {
    controller.current?.abort()
    const current = new AbortController()
    controller.current = current
    setSearch({ kind: 'busy' })
    const outcome = await fetchEmployeeUserChoices(companyId, query, current.signal)
    if (current.signal.aborted) return
    setSearch(outcome.type === 'ok-single' ? { kind: 'done', result: outcome.data } : { kind: 'failed' })
  }

  return (
    <fieldset className={styles.form}>
      <legend>{T.userLegend}</legend>
      <p role="status">{value === null ? T.userNone : T.userSelected(value.name)}</p>
      {value !== null ? (
        <div className={styles.actions}>
          <Button type="button" variant="ghost" onClick={() => onChange(null)}>
            {T.userUnlink}
          </Button>
        </div>
      ) : null}
      <Field label={T.userSearchLabel} help={T.userSearchHelp}>
        {(control) => (
          <input
            {...control}
            type="search"
            autoComplete="off"
            maxLength={EMPLOYEE_INPUT.userQueryMaximumLength}
            value={query}
            onChange={(event) => setQuery(event.target.value)}
            onKeyDown={(event) => {
              if (event.key === 'Enter') {
                event.preventDefault()
                void runSearch()
              }
            }}
          />
        )}
      </Field>
      <div className={styles.actions}>
        <Button type="button" variant="ghost" disabled={search.kind === 'busy'} aria-busy={search.kind === 'busy'} onClick={() => void runSearch()}>
          {search.kind === 'busy' ? T.userSearching : T.userSearch}
        </Button>
      </div>
      {search.kind === 'failed' ? (
        <p role="alert" className={styles.error}>
          {T.userSearchFailed}
        </p>
      ) : null}
      {search.kind === 'done' ? (
        search.result.users.length === 0 ? (
          <p className={styles.muted}>{T.userNoResults}</p>
        ) : (
          <ul aria-label={T.userResultsLabel} id={`${idPrefix}-users`}>
            {search.result.users.map((user) => (
              <li key={user.id}>
                {user.displayName}{' '}
                <Button
                  type="button"
                  variant="ghost"
                  aria-label={`${user.displayName}: ${T.userPick}`}
                  aria-pressed={value?.id === user.id}
                  onClick={() => onChange({ id: user.id, name: user.displayName })}
                >
                  {T.userPick}
                </Button>
              </li>
            ))}
          </ul>
        )
      ) : null}
      {search.kind === 'done' && search.result.hasMore ? <p className={styles.muted}>{T.userHasMore}</p> : null}
    </fieldset>
  )
}

function NameField({ value, onChange }: { readonly value: string; readonly onChange: (value: string) => void }) {
  return (
    <Field
      label={T.nameLabel}
      help={T.nameHelp}
      error={value.length > 0 && normalizeEmployeeText(value, EMPLOYEE_INPUT.nameMaximumLength) === undefined ? T.nameError : undefined}
    >
      {(control) => (
        <input
          {...control}
          type="text"
          required
          autoComplete="off"
          maxLength={EMPLOYEE_INPUT.nameMaximumLength}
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
          maxLength={EMPLOYEE_INPUT.reasonMaximumLength}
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
  return EMPLOYEE_STALE_CODES.includes(outcome.code) ? employeeRefusalText(outcome.status, outcome.code) : null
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
          {employeeRefusalText(status.status, status.code)}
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
