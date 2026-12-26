/**
 * Which material certificate a line asks for (ALS-D169, SAT-D556). Same codes and words on quote, order, purchase and
 * dispatch; the codes are pinned to `MaterialCertificateRequestsV1.cs` by `CertificateRequest.test.tsx`.
 */
export const CERTIFICATE_REQUEST_LABEL = 'İstenen sertifika'

export const CERTIFICATE_REQUEST_TEXT = {
  NotSpecified: 'Belirtilmedi',
  NotRequired: 'İstenmiyor',
  Type31: '3.1',
  Type32: '3.2',
} as const

export type CertificateRequest = keyof typeof CERTIFICATE_REQUEST_TEXT

export const CERTIFICATE_REQUESTS = Object.keys(CERTIFICATE_REQUEST_TEXT) as readonly CertificateRequest[]

/** True only for an exact code; a decoder refuses the body on false instead of showing "Belirtilmedi". */
export const isCertificateRequest = (value: unknown): value is CertificateRequest =>
  typeof value === 'string' && (CERTIFICATE_REQUESTS as readonly string[]).includes(value)
