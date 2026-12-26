import { isReceiptCostClass, RECEIPT_COST_CLASSES, RECEIPT_COST_CLASS_NOT_PICKED, RECEIPT_COST_CLASS_TEXT, type ReceiptCostClass } from './receiptCostClass'

/** Starts, and may stay, not picked: the screen warns and the receipt is still taken. */
export function ReceiptCostClassSelect({ control, value, onChange }: {
  readonly control: { readonly id?: string; readonly 'aria-describedby'?: string }
  readonly value: ReceiptCostClass | undefined
  readonly onChange: (next: ReceiptCostClass | undefined) => void
}) {
  return <select {...control} value={value ?? ''}
    onChange={(event) => onChange(isReceiptCostClass(event.target.value) ? event.target.value : undefined)}>
    <option value="">{RECEIPT_COST_CLASS_NOT_PICKED}</option>
    {RECEIPT_COST_CLASSES.map((code) => <option key={code} value={code}>{RECEIPT_COST_CLASS_TEXT[code]}</option>)}
  </select>
}
