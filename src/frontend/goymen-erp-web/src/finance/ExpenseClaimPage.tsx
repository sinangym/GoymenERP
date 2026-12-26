/**
 * Finans > Masraf beyanlarım / Masraf beyanları — İP-15 / FNS-D142.
 *
 * Two routes, one screen: `/finans/masraf-beyanlarim` under `finance.expense-claims.submit-own` (the caller's own claims,
 * for the employee linked to their ERP user) and `/finans/masraf-beyanlari` under `finance.expense-claims.manage` (finance
 * enters for any active employee and sees every claim). Both names are registered and granted to no role here.
 *
 * A claim is saved as a draft first; receipts (fiş/fatura) are uploaded to the saved draft's documents and each line pins
 * one clean version. Submitting needs a receipt on every line (the server checks each again). A submitted claim never
 * changes; a draft or a submitted claim is withdrawn with a reason. Nothing is deleted. Every command carries an
 * Idempotency-Key and the expected version; an unknown outcome keeps the same key for "retry"; a conflict re-reads.
 * The amount's decimals come from the Settings money profile; the screen proposes no value and no scale.
 */

import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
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
import { DocumentsPanel } from '../documents/DocumentsPanel'
import { documentsQueryKey, fetchDocuments } from '../documents/api'
import { OWNER_KIND } from '../documents/contract'
import { FINANCE_CAPABILITY } from './capabilities'
import { changeExpenseClaim, fetchExpenseClaim, fetchExpenseClaimChoices, fetchExpenseClaims, saveExpenseClaimDraft } from './expenseClaimApi'
import {
  EXPENSE_CLAIM_INPUT,
  normalizeAmount,
  normalizeClaimText,
  type ExpenseClaim,
  type ExpenseClaimAction,
  type ExpenseClaimChoice,
  type ExpenseClaimChoices,
  type ExpenseClaimReceipt,
  type ExpenseClaimSummary,
} from './expenseClaimContract'
import { EXPENSE_CLAIM_TEXT as T, expenseClaimRefusalText } from './expenseClaimText'
import { ClaimSettlement, EmployeeAdvancePanel } from './EmployeeAdvancePanel'

export type ExpenseClaimMode = 'own' | 'manage'

export function ExpenseClaimPage({ mode }: { readonly mode: ExpenseClaimMode }) {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <ExpenseClaimScreen key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}::${mode}`} mode={mode} namespace={namespace} />
}

function ExpenseClaimScreen({ mode, namespace }: { readonly mode: ExpenseClaimMode; readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const capability = mode === 'own' ? FINANCE_CAPABILITY.expenseClaimsOwn : FINANCE_CAPABILITY.expenseClaims
  const ready = namespace !== null && singleCompany && hasCapability(shell, capability)
  const scope = [namespace ?? 'no-context', shell.routeEntryGeneration, mode] as const
  const list = useBoundaryRead([...scope, 'finance-expense-claims'], ready, (signal) => fetchExpenseClaims(companyId ?? '', signal))
  const choices = useBoundaryRead([...scope, 'finance-expense-claim-choices'], ready, (signal) =>
    fetchExpenseClaimChoices(companyId ?? '', signal),
  )
  const title = mode === 'own' ? T.ownTitle : T.manageTitle
  const intro = mode === 'own' ? T.ownIntro : T.manageIntro

  if (!singleCompany) {
    return (
      <Frame title={title} intro={intro}>
        <StateBlock state={{ kind: 'no-authorized-company' }} subject={T.subject} />
      </Frame>
    )
  }

  if (!ready || companyId === null || namespace === null) {
    return (
      <Frame title={title} intro={intro}>
        <StateBlock state={{ kind: 'not-found' }} subject={T.subject} />
      </Frame>
    )
  }

  const listState = stateOf<readonly ExpenseClaimSummary[]>(list.isPending, list.data)
  const choiceState = stateOf<ExpenseClaimChoices>(choices.isPending, choices.data)
  return (
    <Frame title={title} intro={intro}>
      {listState.kind !== 'ready' ? (
        <StateBlock state={listState} subject={T.subject} onRetry={() => void list.refetch()} />
      ) : choiceState.kind !== 'ready' ? (
        <StateBlock state={choiceState} subject={T.choicesSubject} onRetry={() => void choices.refetch()} />
      ) : (
        <ListBody
          rows={listState.data}
          choices={choiceState.data}
          companyId={companyId}
          namespace={namespace}
          entryGeneration={shell.routeEntryGeneration}
          onChanged={() => void list.refetch()}
        />
      )}
      {mode === 'manage' && choiceState.kind === 'ready' && (
        <EmployeeAdvancePanel companyId={companyId} scope={[...scope, 'employee-advance']}
          employees={choiceState.data.employees} currencies={choiceState.data.currencies} />
      )}
    </Frame>
  )
}

type Selection = { readonly mode: 'new'; readonly claimId: string } | { readonly mode: 'open'; readonly id: string; readonly token: number } | null

interface Scope {
  readonly choices: ExpenseClaimChoices
  readonly companyId: string
  readonly namespace: string
  readonly entryGeneration: number
}

function nameOf(choices: readonly ExpenseClaimChoice[], id: string): string {
  const row = choices.find((choice) => choice.id === id)
  return row === undefined ? T.noValue : `${row.code} — ${row.name}`
}

function currencyCode(choices: ExpenseClaimChoices, id: string): string {
  return choices.currencies.find((choice) => choice.id === id)?.code ?? T.noValue
}

function ListBody({
  rows,
  choices,
  companyId,
  namespace,
  entryGeneration,
  onChanged,
}: Scope & { readonly rows: readonly ExpenseClaimSummary[]; readonly onChanged: () => void }) {
  const [selected, setSelected] = useState<Selection>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const scope: Scope = { choices, companyId, namespace, entryGeneration }
  const canEnter = choices.employees.length > 0
  const open = (id: string, text: string | null) => {
    setNotice(text)
    setSelected((previous) => ({ mode: 'open', id, token: (previous?.mode === 'open' ? previous.token : 0) + 1 }))
    if (text !== null) onChanged()
  }

  return (
    <>
      {notice !== null ? (
        <p role="status" className={styles.notice}>
          {notice}
        </p>
      ) : null}
      {!choices.canManage && !canEnter ? <p className={styles.muted}>{T.noOwnEmployee}</p> : null}
      {rows.length === 0 ? (
        <p className={styles.muted}>{T.empty}</p>
      ) : (
        <table className={styles.table}>
          <caption>{T.caption}</caption>
          <thead>
            <tr>
              <th scope="col">{T.columnEmployee}</th>
              <th scope="col">{T.columnStatus}</th>
              <th scope="col">{T.columnTotal}</th>
              <th scope="col">{T.columnVersion}</th>
              <th scope="col">{T.columnPrepared}</th>
              <th scope="col">{T.columnActions}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id}>
                <td>{`${row.employeeCode} — ${row.employeeName}`}</td>
                <td>{T.status[row.status]}</td>
                <td>{`${row.total} ${currencyCode(choices, row.currencyId)}`}</td>
                <td>{row.version}</td>
                <td>{new Date(row.preparedAtUtc).toLocaleDateString('tr-TR')}</td>
                <td>
                  <Button
                    type="button"
                    variant="ghost"
                    aria-label={`${row.employeeCode}: ${T.open}`}
                    aria-expanded={selected?.mode === 'open' && selected.id === row.id}
                    onClick={() => open(row.id, null)}
                  >
                    {T.open}
                  </Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {selected?.mode === 'new' ? (
        <ClaimEditor
          scope={scope}
          claimId={selected.claimId}
          claim={null}
          onSaved={(claim, text) => open(claim.id, text)}
          onCancel={() => setSelected(null)}
        />
      ) : selected?.mode === 'open' ? (
        <ClaimLoader
          key={`${selected.id}::${selected.token}`}
          scope={scope}
          id={selected.id}
          onChanged={(claim, text) => open(claim.id, text)}
          onStale={(text) => open(selected.id, text)}
          onClose={() => setSelected(null)}
        />
      ) : canEnter ? (
        <div className={styles.actions}>
          <Button
            type="button"
            variant="primary"
            onClick={() => {
              setNotice(null)
              setSelected({ mode: 'new', claimId: crypto.randomUUID() })
            }}
          >
            {T.add}
          </Button>
        </div>
      ) : null}
    </>
  )
}

function ClaimLoader({
  scope,
  id,
  onChanged,
  onStale,
  onClose,
}: {
  readonly scope: Scope
  readonly id: string
  readonly onChanged: (claim: ExpenseClaim, notice: string) => void
  readonly onStale: (notice: string) => void
  readonly onClose: () => void
}) {
  const read = useBoundaryRead([scope.namespace, scope.entryGeneration, 'finance-expense-claim', id], true, (signal) =>
    fetchExpenseClaim(scope.companyId, id, signal),
  )
  const state = stateOf<ExpenseClaim>(read.isPending, read.data)
  if (state.kind !== 'ready') return <StateBlock state={state} subject={T.detailSubject} onRetry={() => void read.refetch()} />
  const claim = state.data
  return (
    <section className={styles.form} aria-labelledby={`claim-${claim.id}-heading`}>
      {claim.status === 'Draft' ? (
        <ClaimEditor scope={scope} claimId={claim.id} claim={claim} onSaved={onChanged} onCancel={onClose} onStale={onStale} />
      ) : (
        <ClaimView scope={scope} claim={claim} onClose={onClose} />
      )}
      {claim.status === 'Draft' || claim.status === 'Submitted' || claim.status === 'FirstApproved' ? (
        <StateChange scope={scope} claim={claim} onChanged={onChanged} onStale={onStale} />
      ) : null}
      <DocumentsPanel
        ownerKind={OWNER_KIND.financeExpenseClaim}
        ownerId={claim.id}
        companyId={scope.companyId}
        namespace={scope.namespace}
        entryGeneration={scope.entryGeneration}
        heading={T.documentsHeading}
      />
    </section>
  )
}

function ClaimView({ scope, claim, onClose }: { readonly scope: Scope; readonly claim: ExpenseClaim; readonly onClose: () => void }) {
  return (
    <>
      <h3 id={`claim-${claim.id}-heading`}>{T.viewHeading(claim.employeeCode)}</h3>
      <p>{`${T.columnStatus}: ${T.status[claim.status]}`}</p>
      <p>{claim.description}</p>
      <table className={styles.table}>
        <caption>{T.linesLegend}</caption>
        <thead>
          <tr>
            <th scope="col">{T.itemLabel}</th>
            <th scope="col">{T.costCenterLabel}</th>
            <th scope="col">{T.dateLabel}</th>
            <th scope="col">{T.amountLabel}</th>
            <th scope="col">{T.lineDescriptionLabel}</th>
            <th scope="col">{T.receiptLabel}</th>
          </tr>
        </thead>
        <tbody>
          {claim.lines.map((line) => (
            <tr key={line.lineNo}>
              <td>{nameOf(scope.choices.expenseItems, line.expenseItemId)}</td>
              <td>{nameOf(scope.choices.costCenters, line.costCenterId)}</td>
              <td>{line.spentOn}</td>
              <td>{line.amount}</td>
              <td>{line.description}</td>
              <td>{line.receipt === null ? T.receiptNone : T.receiptPinned}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>{T.total(claim.total, currencyCode(scope.choices, claim.currencyId))}</p>
      {scope.choices.canManage && claim.status === 'Approved' && (
        <ClaimSettlement companyId={scope.companyId} claimId={claim.id} version={claim.version} currencyId={claim.currencyId}
          employeeId={claim.employeeId} done={() => undefined} />
      )}
      <div className={styles.actions}>
        <Button type="button" variant="ghost" onClick={onClose}>
          {T.close}
        </Button>
      </div>
    </>
  )
}

interface LineDraft {
  readonly key: string
  readonly expenseItemId: string
  readonly costCenterId: string
  readonly spentOn: string
  readonly amount: string
  readonly description: string
  readonly receipt: string
}

function receiptKey(receipt: ExpenseClaimReceipt | null): string {
  return receipt === null ? '' : `${receipt.documentId}|${receipt.versionNo}|${receipt.sha256}`
}

function receiptOf(key: string): ExpenseClaimReceipt | null {
  if (key === '') return null
  const [documentId, versionNo, sha256] = key.split('|')
  return { documentId, versionNo: Number(versionNo), sha256 }
}

function emptyLine(): LineDraft {
  return { key: crypto.randomUUID(), expenseItemId: '', costCenterId: '', spentOn: '', amount: '', description: '', receipt: '' }
}

function ClaimEditor({
  scope,
  claimId,
  claim,
  onSaved,
  onCancel,
  onStale,
}: {
  readonly scope: Scope
  readonly claimId: string
  readonly claim: ExpenseClaim | null
  readonly onSaved: (claim: ExpenseClaim, notice: string) => void
  readonly onCancel: () => void
  readonly onStale?: (notice: string) => void
}) {
  const { choices } = scope
  // The form starts from the stored version or empty fields; the screen never proposes a value.
  const [employeeId, setEmployeeId] = useState(claim?.employeeId ?? '')
  const [currencyId, setCurrencyId] = useState(claim?.currencyId ?? '')
  const [description, setDescription] = useState(claim?.description ?? '')
  const [lines, setLines] = useState<readonly LineDraft[]>(
    claim === null
      ? [emptyLine()]
      : claim.lines.map((line) => ({
          key: crypto.randomUUID(),
          expenseItemId: line.expenseItemId,
          costCenterId: line.costCenterId,
          spentOn: line.spentOn,
          amount: line.amount,
          description: line.description,
          receipt: receiptKey(line.receipt),
        })),
  )
  const attempt = useCommandAttempt<ExpenseClaim>()
  const documents = useQuery({
    queryKey: documentsQueryKey(scope.namespace, scope.entryGeneration, OWNER_KIND.financeExpenseClaim, claimId),
    queryFn: ({ signal }) => fetchDocuments(OWNER_KIND.financeExpenseClaim, claimId, scope.companyId, signal),
    enabled: claim !== null,
  })
  const receiptOptions =
    documents.data?.type === 'ok-single' ? documents.data.data.items.filter((row) => row.downloadable) : []
  const pinned = new Set(receiptOptions.map((row) => `${row.id}|${row.versionNo}|${row.sha256.toUpperCase()}`))

  const update = (key: string, change: Partial<LineDraft>) =>
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...change } : line)))

  const normalizedDescription = normalizeClaimText(description, EXPENSE_CLAIM_INPUT.descriptionMaximumLength)
  const validLines = lines.every(
    (line) =>
      line.expenseItemId !== '' &&
      line.costCenterId !== '' &&
      line.spentOn !== '' &&
      normalizeAmount(line.amount) !== null &&
      normalizeClaimText(line.description, EXPENSE_CLAIM_INPUT.lineDescriptionMaximumLength) !== undefined,
  )
  const ownEmployee = choices.canManage ? null : (choices.employees[0] ?? null)

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (normalizedDescription === undefined || currencyId === '' || !validLines || (choices.canManage && employeeId === '')) return
    const body = {
      claimId,
      expectedVersion: claim?.version ?? null,
      employeeId: choices.canManage ? employeeId : null,
      currencyId,
      description: normalizedDescription,
      lines: lines.map((line) => ({
        expenseItemId: line.expenseItemId,
        costCenterId: line.costCenterId,
        spentOn: line.spentOn,
        amount: normalizeAmount(line.amount) ?? line.amount,
        description: normalizeClaimText(line.description, EXPENSE_CLAIM_INPUT.lineDescriptionMaximumLength) ?? line.description,
        receipt: receiptOf(line.receipt),
      })),
    }
    const outcome = await attempt.run(body, (idempotencyKey) => saveExpenseClaimDraft({ companyId: scope.companyId, idempotencyKey }, body))
    if (outcome.type === 'applied') {
      onSaved(outcome.data, outcome.replayed ? T.savedReplay : T.saved)
      return
    }
    if (onStale !== undefined && isStale(outcome)) onStale(expenseClaimRefusalText(outcome.status, outcome.code))
  }

  const headingId = `claim-${claimId}-heading`
  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-labelledby={headingId}>
      <h3 id={headingId}>{claim === null ? T.newHeading : T.editHeading(claim.employeeCode)}</h3>
      {choices.canManage && claim === null ? (
        <Field label={T.employeeLabel} help={T.employeeHelp}>
          {(control) => (
            <select {...control} required value={employeeId} onChange={(event) => setEmployeeId(event.target.value)}>
              <option value="">{T.employeeChoose}</option>
              {choices.employees.map((choice) => (
                <option key={choice.id} value={choice.id}>{`${choice.code} — ${choice.name}`}</option>
              ))}
            </select>
          )}
        </Field>
      ) : (
        <p>{T.ownEmployee(claim !== null ? `${claim.employeeCode} — ${claim.employeeName}` : ownEmployee === null ? T.noValue : `${ownEmployee.code} — ${ownEmployee.name}`)}</p>
      )}
      <Field label={T.currencyLabel}>
        {(control) => (
          <select {...control} required value={currencyId} onChange={(event) => setCurrencyId(event.target.value)}>
            <option value="">{T.currencyChoose}</option>
            {choices.currencies.map((choice) => (
              <option key={choice.id} value={choice.id}>{`${choice.code} — ${choice.name}`}</option>
            ))}
          </select>
        )}
      </Field>
      <Field label={T.descriptionLabel} help={T.descriptionHelp}>
        {(control) => (
          <textarea
            {...control}
            required
            rows={2}
            maxLength={EXPENSE_CLAIM_INPUT.descriptionMaximumLength}
            value={description}
            onChange={(event) => setDescription(event.target.value)}
          />
        )}
      </Field>
      <fieldset className={styles.form}>
        <legend>{T.linesLegend}</legend>
        {lines.map((line, index) => (
          <fieldset key={line.key} className={styles.form}>
            <legend>{T.lineHeading(index + 1)}</legend>
            <ChoiceSelect label={T.itemLabel} empty={T.itemChoose} options={choices.expenseItems} value={line.expenseItemId}
              onChange={(value) => update(line.key, { expenseItemId: value })} />
            <ChoiceSelect label={T.costCenterLabel} empty={T.costCenterChoose} options={choices.costCenters} value={line.costCenterId}
              onChange={(value) => update(line.key, { costCenterId: value })} />
            <Field label={T.dateLabel}>
              {(control) => (
                <input {...control} type="date" required value={line.spentOn} onChange={(event) => update(line.key, { spentOn: event.target.value })} />
              )}
            </Field>
            <Field
              label={T.amountLabel}
              help={T.amountHelp}
              error={line.amount.length > 0 && normalizeAmount(line.amount) === null ? T.amountError : undefined}
            >
              {(control) => (
                <input
                  {...control}
                  type="text"
                  inputMode="decimal"
                  required
                  autoComplete="off"
                  maxLength={EXPENSE_CLAIM_INPUT.amountMaximumLength}
                  value={line.amount}
                  onChange={(event) => update(line.key, { amount: event.target.value })}
                />
              )}
            </Field>
            <Field label={T.lineDescriptionLabel}>
              {(control) => (
                <input
                  {...control}
                  type="text"
                  required
                  maxLength={EXPENSE_CLAIM_INPUT.lineDescriptionMaximumLength}
                  value={line.description}
                  onChange={(event) => update(line.key, { description: event.target.value })}
                />
              )}
            </Field>
            {claim === null ? (
              <p className={styles.muted}>{T.receiptNeedsSave}</p>
            ) : (
              <Field label={T.receiptLabel}>
                {(control) => (
                  <select {...control} value={line.receipt} onChange={(event) => update(line.key, { receipt: event.target.value })}>
                    <option value="">{T.receiptNone}</option>
                    {line.receipt !== '' && !pinned.has(line.receipt) ? <option value={line.receipt}>{T.receiptPinned}</option> : null}
                    {receiptOptions.map((row) => (
                      <option key={`${row.id}|${row.versionNo}`} value={`${row.id}|${row.versionNo}|${row.sha256.toUpperCase()}`}>
                        {T.receiptOption(row.fileName, row.versionNo)}
                      </option>
                    ))}
                  </select>
                )}
              </Field>
            )}
            {lines.length > 1 ? (
              <div className={styles.actions}>
                <Button type="button" variant="ghost" onClick={() => setLines((current) => current.filter((item) => item.key !== line.key))}>
                  {T.removeLine(index + 1)}
                </Button>
              </div>
            ) : null}
          </fieldset>
        ))}
        {lines.length < EXPENSE_CLAIM_INPUT.maximumLines ? (
          <div className={styles.actions}>
            <Button type="button" variant="ghost" onClick={() => setLines((current) => [...current, emptyLine()])}>
              {T.addLine}
            </Button>
          </div>
        ) : null}
      </fieldset>
      {claim !== null ? <p>{T.total(claim.total, currencyCode(choices, claim.currencyId))}</p> : null}
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} onCancel={onCancel} submitText={T.save} />
    </form>
  )
}

function ChoiceSelect({
  label,
  empty,
  options,
  value,
  onChange,
}: {
  readonly label: string
  readonly empty: string
  readonly options: readonly ExpenseClaimChoice[]
  readonly value: string
  readonly onChange: (value: string) => void
}) {
  return (
    <Field label={label} help={options.length === 0 ? T.noChoices : undefined}>
      {(control) => (
        <select {...control} required value={value} onChange={(event) => onChange(event.target.value)}>
          <option value="">{empty}</option>
          {options.map((choice) => (
            <option key={choice.id} value={choice.id}>{`${choice.code} — ${choice.name}`}</option>
          ))}
        </select>
      )}
    </Field>
  )
}

function StateChange({
  scope,
  claim,
  onChanged,
  onStale,
}: {
  readonly scope: Scope
  readonly claim: ExpenseClaim
  readonly onChanged: (claim: ExpenseClaim, notice: string) => void
  readonly onStale: (notice: string) => void
}) {
  const [action, setAction] = useState<ExpenseClaimAction>(claim.status === 'Draft' ? 'submit' : 'withdraw')
  const [reason, setReason] = useState('')
  const attempt = useCommandAttempt<ExpenseClaim>()
  const normalizedReason = normalizeClaimText(reason, EXPENSE_CLAIM_INPUT.reasonMaximumLength)
  const choices: readonly (readonly [ExpenseClaimAction, string])[] = claim.status === 'Draft'
    ? [['submit', T.submit], ['withdraw', T.withdraw]]
    : [['withdraw', T.withdraw], ['return-to-draft', T.returnToDraft]]
  const label = action === 'submit' ? T.submit : action === 'withdraw' ? T.withdraw : T.returnToDraft

  async function submit(event: FormEvent) {
    event.preventDefault()
    if (normalizedReason === undefined) return
    const body = { claimId: claim.id, expectedVersion: claim.version, reason: normalizedReason }
    const outcome = await attempt.run({ action, ...body }, (idempotencyKey) =>
      changeExpenseClaim({ companyId: scope.companyId, idempotencyKey }, action, body),
    )
    if (outcome.type === 'applied') {
      onChanged(outcome.data, outcome.replayed ? T.savedReplay
        : action === 'submit' ? T.submitted : action === 'withdraw' ? T.withdrawn : T.returnedToDraft)
      return
    }
    if (isStale(outcome)) onStale(expenseClaimRefusalText(outcome.status, outcome.code))
  }

  return (
    <form className={styles.form} onSubmit={(event) => void submit(event)} aria-label={claim.status === 'Draft' ? T.submitHeading : T.waitingHeading}>
      <fieldset>
        <legend>{claim.status === 'Draft' ? T.submitHeading : T.waitingHeading}</legend>
        {choices.map(([value, text]) => (
          <label key={value} className={styles.choice}>
            <input type="radio" name={`claim-${claim.id}-action`} checked={action === value} onChange={() => setAction(value)} />
            {text}
          </label>
        ))}
      </fieldset>
      {action === 'submit' ? <p className={styles.muted}>{T.submitNote}</p> : null}
      {action === 'return-to-draft' ? <p className={styles.muted}>{T.returnToDraftNote}</p> : null}
      <Field label={action === 'submit' ? T.submitReasonLabel : action === 'withdraw' ? T.withdrawReasonLabel : T.returnToDraftReasonLabel} help={T.reasonHelp}>
        {(control) => (
          <textarea
            {...control}
            required
            rows={2}
            maxLength={EXPENSE_CLAIM_INPUT.reasonMaximumLength}
            value={reason}
            onChange={(event) => setReason(event.target.value)}
          />
        )}
      </Field>
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} submitText={label} />
    </form>
  )
}

/** A refusal after which the screen's copy is stale (the version or the state moved, the claim vanished): re-read. */
function isStale<D>(outcome: CommandOutcome<D>): outcome is Extract<CommandOutcome<D>, { type: 'refused' }> {
  if (outcome.type !== 'refused') return false
  return outcome.status === 409 || outcome.code === 'finance_expense_claim_status_invalid' || outcome.code === 'finance_expense_claim_not_found'
}

function Footer<D>({
  status,
  hasPendingRetry,
  onCancel,
  submitText,
}: {
  readonly status: AttemptStatus<D>
  readonly hasPendingRetry: boolean
  readonly onCancel?: () => void
  readonly submitText: string
}) {
  return (
    <>
      {status.kind === 'refused' ? (
        <p role="alert" className={styles.error}>
          {expenseClaimRefusalText(status.status, status.code)}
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
          {status.kind === 'busy' ? T.saving : hasPendingRetry ? T.retrySame : submitText}
        </Button>
        {onCancel !== undefined ? (
          <Button type="button" variant="ghost" onClick={onCancel} disabled={status.kind === 'busy'}>
            {T.cancel}
          </Button>
        ) : null}
      </div>
    </>
  )
}
