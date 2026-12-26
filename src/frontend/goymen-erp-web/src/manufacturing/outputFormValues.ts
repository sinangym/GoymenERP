/** What the output forms (one output, or a list of them) read from their text fields. */
export function factTiming(value: string): { readonly occurredAtUtc: string; readonly effectiveOn: string } | null {
  const milliseconds = value.length === 0 ? Number.NaN : new Date(value).getTime()
  if (Number.isNaN(milliseconds)) return null
  const occurredAtUtc = new Date(milliseconds).toISOString()
  return { occurredAtUtc, effectiveOn: occurredAtUtc.slice(0, 10) }
}

export function cleanOptional(value: string): string | null {
  const cleaned = value.trim()
  return cleaned.length === 0 ? null : cleaned
}

export function documentLines(value: string): readonly string[] {
  return value.split(/\r?\n/).map((item) => item.trim()).filter((item) => item.length > 0)
}
