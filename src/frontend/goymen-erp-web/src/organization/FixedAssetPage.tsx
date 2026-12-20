/**
 * Ayarlar > Organizasyon > Demirbaş kartları — İP-15 / FNS-D146, FNS-D152, FNS-D153 (ORG-06). The company's fixed asset
 * cards on `organization.fixed-assets.manage` (company-wide, not Critical, granted to no role here).
 *
 * The number is given by the server and never changes; the screen proposes no value. A card stands in an active location
 * of the company and may carry a class from the Settings list; custodian, serial and Mikro code are optional free text.
 * Nothing is deleted: a card no longer used is recorded as "Elden çıkarıldı". No depreciation or book value exists (YOL-D3); the
 * acquisition date and amount are optional (Sinan #1189 7874116494).
 * Each write carries an Idempotency-Key and is audited server-side; an unknown outcome keeps the same key for "retry"; a
 * version conflict or a vanished card closes the form and re-reads.
 */

import { useState, type FormEvent } from 'react'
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
import { createFixedAsset, fetchFixedAssetChoices, fetchFixedAssets, recordFixedAssetVersion } from './fixedAssetApi'
import {
  FIXED_ASSET_INPUT,
  FIXED_ASSET_STALE_CODES,
  FIXED_ASSET_STATUS,
  isFixedAssetAmount,
  normalizeFixedAssetText,
  type FixedAsset,
  type FixedAssetChoices,
  type FixedAssetStatus,
} from './fixedAssetContract'
import { FIXED_ASSET_STATUS_LABEL, FIXED_ASSET_TEXT as T, fixedAssetRefusalText } from './fixedAssetText'

export function FixedAssetPage() {
  const shell = useShellState()
  const key = contextKey(shell)
  const namespace = key === null ? null : contextKeyString(key)
  return <FixedAssetScreen key={`${namespace ?? 'no-context'}::${shell.routeEntryGeneration}`} namespace={namespace} />
}

function FixedAssetScreen({ namespace }: { readonly namespace: string | null }) {
  const shell = useShellState()
  const companyId = shell.activeContext?.companyId ?? null
  const singleCompany = (shell.activeContext?.scopeMode ?? 'single') === 'single' && companyId !== null
  const ready = namespace !== null && singleCompany && hasCapability(shell, ORGANIZATION_CAPABILITY.fixedAssets)
  const scope = [namespace ?? 'no-context', shell.routeEntryGeneration]
  const list = useBoundaryRead([...scope, 'organization-fixed-assets'], ready, (signal) => fetchFixedAssets(companyId ?? '', signal))
  const choices = useBoundaryRead([...scope, 'organization-fixed-asset-choices'], ready, (signal) =>
    fetchFixedAssetChoices(companyId ?? '', signal),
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

  const listState = stateOf<readonly FixedAsset[]>(list.isPending, list.data)
  const choiceState = stateOf<FixedAssetChoices>(choices.isPending, choices.data)
  const retry = () => {
    void list.refetch()
    void choices.refetch()
  }
  return (
    <Frame title={T.title} intro={T.intro}>
      {listState.kind !== 'ready' ? (
        <StateBlock state={listState} subject={T.subject} onRetry={retry} />
      ) : choiceState.kind !== 'ready' ? (
        <StateBlock state={choiceState} subject={T.subject} onRetry={retry} />
      ) : (
        <ListBody rows={listState.data} choices={choiceState.data} companyId={companyId} onChanged={retry} />
      )}
    </Frame>
  )
}

type Editing = { readonly mode: 'add' } | { readonly mode: 'edit'; readonly id: string } | null

function ListBody({
  rows,
  choices,
  companyId,
  onChanged,
}: {
  readonly rows: readonly FixedAsset[]
  readonly choices: FixedAssetChoices
  readonly companyId: string
  readonly onChanged: () => void
}) {
  const [editing, setEditing] = useState<Editing>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const classes = new Map(choices.classes.map((choice) => [choice.id, choice]))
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
              <th scope="col">{T.columnNumber}</th>
              <th scope="col">{T.columnName}</th>
              <th scope="col">{T.columnClass}</th>
              <th scope="col">{T.columnLocation}</th>
              <th scope="col">{T.columnCustodian}</th>
              <th scope="col">{T.columnAcquired}</th>
              <th scope="col">{T.columnStatus}</th>
              <th scope="col">{T.columnVersion}</th>
              <th scope="col">{T.columnActions}</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id}>
                <td>{row.number}</td>
                <td>{row.name}</td>
                <td>{row.classId === null ? T.noValue : (classes.get(row.classId)?.name ?? T.unknownClass)}</td>
                <td>{`${row.locationCode} — ${row.locationName}`}</td>
                <td>{row.custodian ?? T.noValue}</td>
                <td>
                  {row.acquiredOn === null && row.acquisitionAmount === null
                    ? T.noValue
                    : [row.acquiredOn, row.acquisitionAmount === null ? null : `${row.acquisitionAmount} ${row.acquisitionCurrencyCode ?? ''}`]
                        .filter((part) => part !== null)
                        .join(' · ')}
                </td>
                <td>{FIXED_ASSET_STATUS_LABEL[row.status]}</td>
                <td>{row.version}</td>
                <td>
                  <Button
                    type="button"
                    variant="ghost"
                    aria-label={`${row.number}: ${T.edit}`}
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
        <CardForm row={null} choices={choices} companyId={companyId} onDone={finish} />
      ) : edited !== null ? (
        <CardForm key={`${edited.id}::${edited.version}`} row={edited} choices={choices} companyId={companyId} onDone={finish} />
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

function CardForm({
  row,
  choices,
  companyId,
  onDone,
}: {
  readonly row: FixedAsset | null
  readonly choices: FixedAssetChoices
  readonly companyId: string
  readonly onDone: (notice: string | null) => void
}) {
  // A new card starts empty; an edit starts from the stored latest version, never from an invented value.
  const [name, setName] = useState(row?.name ?? '')
  const [locationId, setLocationId] = useState(row?.locationId ?? '')
  const [classId, setClassId] = useState(row?.classId ?? '')
  const [custodian, setCustodian] = useState(row?.custodian ?? '')
  const [serial, setSerial] = useState(row?.serialNumber ?? '')
  const [mikro, setMikro] = useState(row?.mikroCode ?? '')
  const [status, setStatus] = useState<FixedAssetStatus>(row?.status ?? 'InUse')
  const [acquiredOn, setAcquiredOn] = useState(row?.acquiredOn ?? '')
  const [amount, setAmount] = useState(row?.acquisitionAmount ?? '')
  const [currencyId, setCurrencyId] = useState(row?.acquisitionCurrencyId ?? '')
  const [amountInvalid, setAmountInvalid] = useState(false)
  const [reason, setReason] = useState('')
  const [invalid, setInvalid] = useState(false)
  const attempt = useCommandAttempt<true>()
  const formId = row === null ? 'fixed-asset-add' : `fixed-asset-edit-${row.id}`
  // The stored location and class stay selectable on their own card even when they are no longer active.
  const locations = row !== null && !choices.locations.some((choice) => choice.id === row.locationId)
    ? [{ id: row.locationId, code: row.locationCode, name: row.locationName }, ...choices.locations]
    : choices.locations
  const classes = row?.classId != null && !choices.classes.some((choice) => choice.id === row.classId)
    ? [{ id: row.classId, code: '', name: T.unknownClass }, ...choices.classes]
    : choices.classes

  async function submit(event: FormEvent) {
    event.preventDefault()
    const normalizedName = normalizeFixedAssetText(name, FIXED_ASSET_INPUT.nameMaximumLength, true)
    const normalizedCustodian = normalizeFixedAssetText(custodian, FIXED_ASSET_INPUT.custodianMaximumLength, false)
    const normalizedSerial = normalizeFixedAssetText(serial, FIXED_ASSET_INPUT.serialNumberMaximumLength, false)
    const normalizedMikro = normalizeFixedAssetText(mikro, FIXED_ASSET_INPUT.mikroCodeMaximumLength, false)
    if (typeof normalizedName !== 'string' || locationId === '' || normalizedCustodian === undefined
      || normalizedSerial === undefined || normalizedMikro === undefined) {
      setInvalid(true)
      return
    }

    setInvalid(false)
    const trimmedAmount = amount.trim()
    if ((trimmedAmount !== '' || currencyId !== '')
      && (!isFixedAssetAmount(trimmedAmount) || currencyId === '' || acquiredOn === '')) {
      setAmountInvalid(true)
      return
    }
    setAmountInvalid(false)
    const card = {
      name: normalizedName,
      locationId,
      classId: classId === '' ? null : classId,
      custodian: normalizedCustodian,
      serialNumber: normalizedSerial,
      mikroCode: normalizedMikro,
      reason: reason.trim(),
      acquiredOn: acquiredOn === '' ? null : acquiredOn,
      acquisitionAmount: trimmedAmount === '' ? null : trimmedAmount,
      acquisitionCurrencyId: trimmedAmount === '' ? null : currencyId,
    }
    const outcome = row === null
      ? await attempt.run(card, (idempotencyKey) => createFixedAsset({ companyId, idempotencyKey }, card))
      : await attempt.run({ ...card, expectedVersion: row.version, status }, (idempotencyKey) =>
          recordFixedAssetVersion({ companyId, idempotencyKey }, row.id, { ...card, expectedVersion: row.version, status }),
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
      <h3 id={`${formId}-heading`}>{row === null ? T.addHeading : T.editHeading(row.number)}</h3>
      <p className={styles.muted}>{T.singleDeciderNote}</p>
      <TextInput label={T.nameLabel} help={T.nameHelp} value={name} onChange={setName} max={FIXED_ASSET_INPUT.nameMaximumLength} required />
      <Field label={T.locationLabel} help={locations.length === 0 ? T.noLocations : undefined}>
        {(control) => (
          <select {...control} required value={locationId} onChange={(event) => setLocationId(event.target.value)}>
            <option value="">{T.locationPlaceholder}</option>
            {locations.map((choice) => (
              <option key={choice.id} value={choice.id}>{`${choice.code} — ${choice.name}`}</option>
            ))}
          </select>
        )}
      </Field>
      <Field label={T.classLabel} help={choices.classesAvailable ? undefined : T.classesUnavailable}>
        {(control) => (
          <select {...control} value={classId} onChange={(event) => setClassId(event.target.value)}>
            <option value="">{T.classNone}</option>
            {classes.map((choice) => (
              <option key={choice.id} value={choice.id}>{choice.code === '' ? choice.name : `${choice.code} — ${choice.name}`}</option>
            ))}
          </select>
        )}
      </Field>
      <TextInput label={T.custodianLabel} value={custodian} onChange={setCustodian} max={FIXED_ASSET_INPUT.custodianMaximumLength} />
      <TextInput label={T.serialLabel} value={serial} onChange={setSerial} max={FIXED_ASSET_INPUT.serialNumberMaximumLength} />
      <TextInput label={T.mikroLabel} value={mikro} onChange={setMikro} max={FIXED_ASSET_INPUT.mikroCodeMaximumLength} />
      <Field label={T.acquiredOnLabel}>
        {(control) => <input {...control} type="date" value={acquiredOn} onChange={(event) => setAcquiredOn(event.target.value)} />}
      </Field>
      <TextInput label={T.amountLabel} help={T.amountHelp} value={amount} onChange={setAmount} max={FIXED_ASSET_INPUT.amountMaximumLength} />
      <Field label={T.currencyLabel}>
        {(control) => (
          <select {...control} value={currencyId} onChange={(event) => setCurrencyId(event.target.value)}>
            <option value="">{T.currencyNone}</option>
            {choices.currencies.map((currency) => (
              <option key={currency.id} value={currency.id}>{`${currency.code} — ${currency.name}`}</option>
            ))}
          </select>
        )}
      </Field>
      {amountInvalid ? (
        <p role="alert" className={styles.error}>
          {T.amountInvalid}
        </p>
      ) : null}
      {row !== null ? (
        <Field label={T.statusLabel}>
          {(control) => (
            <select {...control} value={status} onChange={(event) => setStatus(event.target.value as FixedAssetStatus)}>
              {FIXED_ASSET_STATUS.map((value) => (
                <option key={value} value={value}>{FIXED_ASSET_STATUS_LABEL[value]}</option>
              ))}
            </select>
          )}
        </Field>
      ) : null}
      <Field label={T.reasonLabel} help={T.reasonHelp}>
        {(control) => (
          <textarea
            {...control}
            required
            rows={3}
            maxLength={FIXED_ASSET_INPUT.reasonMaximumLength}
            value={reason}
            onChange={(event) => setReason(event.target.value)}
          />
        )}
      </Field>
      {invalid ? (
        <p role="alert" className={styles.error}>
          {T.invalid}
        </p>
      ) : null}
      <Footer status={attempt.status} hasPendingRetry={attempt.hasPendingRetry} onCancel={() => onDone(null)} />
    </form>
  )
}

function TextInput({
  label,
  help,
  value,
  onChange,
  max,
  required = false,
}: {
  readonly label: string
  readonly help?: string
  readonly value: string
  readonly onChange: (value: string) => void
  readonly max: number
  readonly required?: boolean
}) {
  return (
    <Field label={label} help={help}>
      {(control) => (
        <input
          {...control}
          type="text"
          required={required}
          autoComplete="off"
          maxLength={max}
          value={value}
          onChange={(event) => onChange(event.target.value)}
        />
      )}
    </Field>
  )
}

function staleRefusal<D>(outcome: CommandOutcome<D>): string | null {
  if (outcome.type !== 'refused' || outcome.code === null) return null
  return FIXED_ASSET_STALE_CODES.includes(outcome.code) ? fixedAssetRefusalText(outcome.status, outcome.code) : null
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
          {fixedAssetRefusalText(status.status, status.code)}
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
