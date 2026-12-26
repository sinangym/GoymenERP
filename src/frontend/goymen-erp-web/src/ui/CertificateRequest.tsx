/**
 * The certificate a line asks for: one select for entry screens, one text for read-only screens. Codes, words and the
 * wire check live in `certificateRequest.ts`.
 *
 * It owns the options and their words only. Whether the line may change, the reason, the revision and the received
 * certificate stay with the module. Wrap the select in the screen's own `Field`, one per line, so each line has its
 * own id and its own value.
 */

import {
  CERTIFICATE_REQUESTS,
  CERTIFICATE_REQUEST_TEXT,
  isCertificateRequest,
  type CertificateRequest,
} from './certificateRequest'
import type { FieldControlProps } from './Field'

export function CertificateRequestSelect({
  control,
  value,
  onChange,
  disabled,
  className,
}: {
  readonly control: FieldControlProps
  readonly value: CertificateRequest
  readonly onChange: (next: CertificateRequest) => void
  readonly disabled?: boolean
  readonly className?: string
}) {
  return (
    <select
      {...control}
      className={className}
      value={value}
      disabled={disabled}
      onChange={(event) => {
        if (isCertificateRequest(event.target.value)) onChange(event.target.value)
      }}
    >
      {CERTIFICATE_REQUESTS.map((code) => (
        <option key={code} value={code}>
          {CERTIFICATE_REQUEST_TEXT[code]}
        </option>
      ))}
    </select>
  )
}

export function CertificateRequestText({ value }: { readonly value: CertificateRequest }) {
  return <>{CERTIFICATE_REQUEST_TEXT[value]}</>
}
