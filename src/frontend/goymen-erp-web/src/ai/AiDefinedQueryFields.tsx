import type { OtifQueryFields } from './aiDefinedQuery'
import { AI_DEFINED_QUERY_TEXT as T } from './aiDefinedQueryText'
import styles from './AiPanel.module.css'

export function AiDefinedQueryFields({ value, onChange, invalid, disabled }: {
  readonly value: OtifQueryFields
  readonly onChange: (value: OtifQueryFields) => void
  readonly invalid: boolean
  readonly disabled: boolean
}) {
  return (
    <fieldset disabled={disabled} aria-describedby="ai-otif-query-scope">
      <legend>{T.heading}</legend>
      <p id="ai-otif-query-scope" className={styles.hint}>{T.scope}</p>
      {(['from', 'to', 'page', 'pageSize'] as const).map(field => (
        <label key={field} className={styles.field}>
          {T[field]}
          <input
            type={field === 'from' || field === 'to' ? 'date' : 'text'}
            inputMode={field === 'page' || field === 'pageSize' ? 'numeric' : undefined}
            value={value[field]}
            aria-invalid={invalid || undefined}
            aria-describedby={invalid ? 'ai-arguments-hint' : 'ai-otif-query-scope'}
            onChange={event => onChange({ ...value, [field]: event.target.value })}
          />
        </label>
      ))}
    </fieldset>
  )
}
