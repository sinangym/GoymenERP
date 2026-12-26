/**
 * MOD-03 → Sales (SAT-D93/D97/D140/D147/D158): the tax inputs the order forms share — the order's buyer tax situation (with the
 * exemption code and the buyer's document where the chosen situation needs them) and a line's tax choice. Every option comes
 * from the Settings lists the server answered (`useTaxOptions`); nothing is typed free and nothing is computed here. While the
 * lists cannot be read the fields say why (loading, unavailable, empty with the Settings reason).
 */
import { HelpTip } from '../ui/HelpTip'
import type { ViewOutcome } from '../shell/uiState'
import {
  readOptions,
  situationOf,
  VAT_MODE,
  type BuyerTaxInput,
  type LineTaxChoiceInput,
  type TaxOptions,
} from './orderTax'
import { ORDER_TAX_TEXT as T } from './salesText'
import styles from './SalesPages.module.css'

export function BuyerTaxFields({
  idPrefix,
  value,
  outcome,
  disabled,
  onChange,
  onRetry,
  retrying = false,
}: {
  readonly idPrefix: string
  readonly value: BuyerTaxInput
  readonly outcome: ViewOutcome<TaxOptions> | undefined
  readonly disabled: boolean
  readonly onChange: (next: BuyerTaxInput) => void
  /** Reads the Settings lists again; offered while they could not be read. */
  readonly onRetry?: () => void
  readonly retrying?: boolean
}) {
  const { options, notice } = readOptions(outcome)
  // SAT-D140: without the list the order still opens "Normal", but the screen must not present that as a verified choice.
  const unverified = outcome !== undefined && outcome.type !== 'ok-single'
  const kept = situationOf(options, value.situation) === undefined
    ? [
        ...(value.exemptionCode.trim() === '' ? [] : [[T.exemptionCodeLabel, value.exemptionCode] as const]),
        ...(value.documentNo.trim() === '' ? [] : [[T.documentNoLabel, value.documentNo] as const]),
        ...(value.documentDate.trim() === '' ? [] : [[T.documentDateLabel, value.documentDate] as const]),
      ]
    : []
  const situation = situationOf(options, value.situation)
  const listed = options?.buyerSituations ?? []
  // The stored / start value stays selectable even before the list is read (it is the server's to accept or refuse).
  const choices = listed.some((candidate) => candidate.code === value.situation) || value.situation === ''
    ? listed
    : [{ code: value.situation, name: value.situation, withholdingApplies: true, vatMode: VAT_MODE.normal, documentRequired: false }, ...listed]
  return (
    <fieldset className={styles.line} disabled={disabled} data-testid={`${idPrefix}-buyer-tax`}
      aria-labelledby={`${idPrefix}-buyer-tax-name`} aria-describedby={`${idPrefix}-buyer-tax-hint`}>
      <legend>
        <span id={`${idPrefix}-buyer-tax-name`}>{T.buyerTaxLegend}</span>{' '}
        <HelpTip subject={T.buyerTaxLegend} id={`${idPrefix}-buyer-tax-hint`}>{T.buyerSituationHint}</HelpTip>
      </legend>
      {unverified ? <div className={styles.notice} data-tone="unknown" role="status" data-testid={`${idPrefix}-buyer-tax-unverified`}>
        <p>{T.situationUnverified}</p>
        <p>{T.situationUnverifiedEffect}</p>
        {onRetry === undefined ? null
          : <button type="button" onClick={onRetry} disabled={retrying}>{retrying ? T.situationRetrying : T.situationRetry}</button>}
      </div>
        : notice === null ? null : <p className={styles.muted} role="status" data-testid={`${idPrefix}-buyer-tax-notice`}>{notice}</p>}
      {kept.length === 0 ? null : <div className={styles.muted} data-testid={`${idPrefix}-buyer-tax-kept`}>
        <p id={`${idPrefix}-buyer-tax-kept-name`}>{T.keptValuesLabel}</p>
        <dl aria-labelledby={`${idPrefix}-buyer-tax-kept-name`}>
          {kept.map(([label, typed]) => <div key={label}><dt>{label}</dt><dd>{typed}</dd></div>)}
        </dl>
      </div>}
      <label htmlFor={`${idPrefix}-buyer-situation`}>{T.buyerSituationLabel}</label>
      <select
        id={`${idPrefix}-buyer-situation`}
        value={value.situation}
        onChange={(event) => onChange({ ...value, situation: event.target.value, exemptionCode: '', documentNo: '', documentDate: '' })}
      >
        {choices.map((candidate) => <option key={candidate.code} value={candidate.code}>{candidate.name}</option>)}
      </select>
      {situation?.vatMode === VAT_MODE.zeroWithExemptionCode ? (
        <>
          <label htmlFor={`${idPrefix}-buyer-exemption`}>{T.exemptionCodeLabel}</label>
          <select
            id={`${idPrefix}-buyer-exemption`}
            value={value.exemptionCode}
            onChange={(event) => onChange({ ...value, exemptionCode: event.target.value })}
          >
            <option value="">{T.exemptionCodeNone}</option>
            {(options?.exemptionCodes ?? []).map((code) => <option key={code.code} value={code.code}>{`${code.code} — ${code.name}`}</option>)}
          </select>
          {options !== null && options.exemptionCodes.length === 0
            ? <p className={styles.muted} data-testid={`${idPrefix}-exemption-empty`}>{T.exemptionCodesEmpty}</p> : null}
        </>
      ) : null}
      {situation?.documentRequired ? (
        <>
          <p className={styles.muted}>{T.documentHint}</p>
          <label htmlFor={`${idPrefix}-buyer-document-no`}>{T.documentNoLabel}</label>
          <input
            id={`${idPrefix}-buyer-document-no`}
            maxLength={64}
            value={value.documentNo}
            onChange={(event) => onChange({ ...value, documentNo: event.target.value })}
          />
          <label htmlFor={`${idPrefix}-buyer-document-date`}>{T.documentDateLabel}</label>
          <input
            id={`${idPrefix}-buyer-document-date`}
            type="date"
            value={value.documentDate}
            onChange={(event) => onChange({ ...value, documentDate: event.target.value })}
          />
        </>
      ) : null}
    </fieldset>
  )
}

export function LineTaxFields({
  idPrefix,
  value,
  options,
  onChange,
  allowKeep = true,
}: {
  readonly idPrefix: string
  readonly value: LineTaxChoiceInput
  readonly options: TaxOptions | null
  readonly onChange: (next: LineTaxChoiceInput) => void
  readonly allowKeep?: boolean
}) {
  const situation = situationOf(options, value.buyerSituation)
  return (
    <div data-testid={`${idPrefix}-tax`}>
      <label htmlFor={`${idPrefix}-tax-mode`}>{T.lineTaxLabel}</label>
      <select
        id={`${idPrefix}-tax-mode`}
        value={value.mode}
        onChange={(event) => onChange({ ...value, mode: event.target.value as LineTaxChoiceInput['mode'] })}
      >
        {allowKeep ? <option value="keep">{T.lineTaxMode.keep}</option> : null}
        <option value="default">{T.lineTaxMode.default}</option>
        <option value="override">{T.lineTaxMode.override}</option>
      </select>
      {value.mode !== 'override' ? null : (
        <>
          <label htmlFor={`${idPrefix}-tax-situation`}>{T.lineTaxSituation}</label>{' '}
          <HelpTip subject={T.lineTaxSituation} id={`${idPrefix}-tax-situation-hint`}>{T.lineTaxHint}</HelpTip>
          <select
            id={`${idPrefix}-tax-situation`}
            aria-describedby={`${idPrefix}-tax-situation-hint`}
            value={value.buyerSituation}
            onChange={(event) => onChange({ ...value, buyerSituation: event.target.value, exemptionCode: '' })}
          >
            <option value="">—</option>
            {(options?.buyerSituations ?? []).map((candidate) => <option key={candidate.code} value={candidate.code}>{candidate.name}</option>)}
          </select>
          <label htmlFor={`${idPrefix}-tax-item-type`}>{T.lineTaxItemType}</label>
          <select id={`${idPrefix}-tax-item-type`} value={value.itemType} onChange={(event) => onChange({ ...value, itemType: event.target.value })}>
            <option value="">{T.lineTaxItemTypeProduct}</option>
            {(options?.itemTypes ?? []).map((itemType) => <option key={itemType} value={itemType}>{T.itemType[itemType] ?? itemType}</option>)}
          </select>
          {/* SAT-D181 (EK26): only the entries of the Settings VAT rate / withholding ratio lists; a percent is never typed. */}
          <label htmlFor={`${idPrefix}-tax-vat-rate`}>{T.lineTaxVatRate}</label>
          <select id={`${idPrefix}-tax-vat-rate`} value={value.vatRateCode ?? ''}
            onChange={(event) => onChange({ ...value, vatRateCode: event.target.value })}>
            <option value="">{T.lineTaxRateDefault}</option>
            {(options?.vatRates ?? []).map((rate) => <option key={rate.code} value={rate.code}>{`%${rate.percent} — ${rate.name}`}</option>)}
          </select>
          {options !== null && options.vatRates.length === 0
            ? <p className={styles.muted} data-testid={`${idPrefix}-tax-vat-rates-empty`}>{T.rateListEmpty}</p> : null}
          <label htmlFor={`${idPrefix}-tax-withholding`}>{T.lineTaxWithholdingRatio}</label>
          <select id={`${idPrefix}-tax-withholding`} value={value.withholdingRatioCode ?? ''}
            onChange={(event) => onChange({ ...value, withholdingRatioCode: event.target.value })}>
            <option value="">{T.lineTaxRateDefault}</option>
            {(options?.withholdingRatios ?? []).map((rate) => <option key={rate.code} value={rate.code}>{`${rate.code} — ${rate.name}`}</option>)}
          </select>
          {situation?.vatMode === VAT_MODE.zeroWithExemptionCode
            || options?.vatRates.find((rate) => rate.code === value.vatRateCode)?.percent === '0' ? (
            <>
              <label htmlFor={`${idPrefix}-tax-exemption`}>{T.exemptionCodeLabel}</label>
              <select id={`${idPrefix}-tax-exemption`} value={value.exemptionCode} onChange={(event) => onChange({ ...value, exemptionCode: event.target.value })}>
                <option value="">{T.exemptionCodeNone}</option>
                {(options?.exemptionCodes ?? []).map((code) => <option key={code.code} value={code.code}>{`${code.code} — ${code.name}`}</option>)}
              </select>
            </>
          ) : null}
          <label htmlFor={`${idPrefix}-tax-reason`}>{T.lineTaxReason}</label>
          <textarea
            id={`${idPrefix}-tax-reason`}
            maxLength={4000}
            value={value.reason}
            onChange={(event) => onChange({ ...value, reason: event.target.value })}
          />
        </>
      )}
    </div>
  )
}
