import { prepareBankInstitutionFromText } from './bankInstitutionNaturalPreparationApi'
import { useEffect, useLayoutEffect, useRef, useState, type FormEvent } from 'react'
import { useNavigate } from 'react-router'
import { useShellState } from '../shell/shellContext'
import { contextKey, contextKeyString, hasCapability } from '../shell/shellState'
import { useAuthBoundary } from '../shell/useAuthBoundary'
import { useBoundaryRead } from '../settings/SalesPolicyParts'
import { fetchBankInstitutions } from '../settings/collateralPolicyApi'
import { SETTINGS_CAPABILITY } from '../settings/capabilities'
import { FINANCE_POLICY_CAPS } from '../settings/financePolicyContract'
import { Field } from '../ui/Field'
import { Button } from '../ui/Button'
import { prepareAiBankInstitution } from './aiApi'
import { BANK_PREPARATION_SCREEN, BANK_PREPARATION_STATE, type BankPreparation, type BankProposal } from './bankInstitutionPreparation'
import { BANK_PREPARATION_TEXT as T, BANK_PREPARATION_FIELD_TEXT } from './bankInstitutionPreparationText'

export function BankInstitutionPreparationPanel({ companyId }: { readonly companyId: string }) {
  const shell = useShellState(), context = contextKey(shell)
  const lifetime = JSON.stringify([shell.sessionEpoch, context === null ? null : contextKeyString(context), companyId, shell.routeEntryGeneration])
  return <BankInstitutionPreparationBody key={lifetime} companyId={companyId} lifetime={lifetime} />
}
function BankInstitutionPreparationBody({ companyId, lifetime }: { readonly companyId: string; readonly lifetime: string }) {
  const shell = useShellState(), boundary = useAuthBoundary(), navigate = useNavigate()
  const actor = shell.activeContext?.userId ?? '', allowed = shell.activeContext?.scopeMode === 'single' && shell.activeContext.companyId === companyId && hasCapability(shell, FINANCE_POLICY_CAPS.prepare) && hasCapability(shell, SETTINGS_CAPABILITY.bankInstitutions)
  const source = useBoundaryRead(['ai-bank-preparation', shell.sessionEpoch, companyId, shell.routeEntryGeneration], allowed, signal => fetchBankInstitutions(companyId, signal))
  const data = source.data?.type === 'ok-single' ? source.data.data : null
  const [bankId, setBankId] = useState(''), [name, setName] = useState(''), [eft, setEft] = useState(''), [active, setActive] = useState(true)
  const [question, setQuestion] = useState('')
  const [from, setFrom] = useState(''), [through, setThrough] = useState(''), [reason, setReason] = useState('')
  const [result, setResult] = useState<{ proposal: BankProposal; preparation: BankPreparation } | null>(null), [busy, setBusy] = useState(false), [error, setError] = useState(false)
  const latest = data?.versions.toSorted((a, b) => b.version - a.version)[0]
  const currentVersion = latest?.version ?? 0
  const draft = JSON.stringify([bankId, name, eft, active, from, through, reason, question, currentVersion, data?.businessDate])
  const [preparedKey, setPreparedKey] = useState('')
  const alive = useRef(true), sequence = useRef(0)
  const current = useRef({ lifetime, companyId, actor, allowed, draft })
  useLayoutEffect(() => { current.current = { lifetime, companyId, actor, allowed, draft } }, [lifetime, companyId, actor, allowed, draft])
  useEffect(() => { alive.current = true; return () => { alive.current = false } }, [])
  async function preview(event: FormEvent) {
    event.preventDefault(); if (!allowed || !data || busy || !Number.isSafeInteger(currentVersion)) return
    const captured = boundary.capture(), key = draft, binding = current.current, requestSequence = ++sequence.current
    const proposal: BankProposal = { expectedVersion: String(currentVersion), bankInstitutionId: bankId || null, name, eftCode: eft, active, validFrom: from || data.businessDate, validThrough: through || null, reason }
    setBusy(true); setResult(null); setError(false)
    const answer = await prepareAiBankInstitution(proposal, companyId, actor)
    if (!alive.current || sequence.current !== requestSequence || current.current.lifetime !== binding.lifetime
      || current.current.companyId !== binding.companyId || current.current.actor !== binding.actor || !current.current.allowed) return
    setBusy(false)
    if (current.current.draft !== key) { setError(true); return }
    if (answer.type === 'http') boundary.report(answer.status, captured)
    if (answer.type === 'ok-single') { setResult({ proposal, preparation: answer.data }); setPreparedKey(key) } else setError(true)
  }
  async function previewNatural() {
    if (!allowed || !data || busy || !question.trim() || !Number.isSafeInteger(currentVersion)) return
    const captured = boundary.capture(), key = draft, binding = current.current, requestSequence = ++sequence.current
    setBusy(true); setResult(null); setError(false)
    const answer = await prepareBankInstitutionFromText({ question, expectedVersion: String(currentVersion), bankInstitutionId: bankId || null }, companyId, actor)
    if (!alive.current || sequence.current !== requestSequence || current.current.lifetime !== binding.lifetime
      || current.current.companyId !== binding.companyId || current.current.actor !== binding.actor || !current.current.allowed) return
    setBusy(false)
    if (current.current.draft !== key) { setError(true); return }
    if (answer.type === 'http') boundary.report(answer.status, captured)
    if (answer.type === 'ok-single') { setResult(answer.data); setPreparedKey(key) } else setError(true)
  }
  if (!allowed) return null
  return <section><h3>{T.title}</h3><p>{T.intro}</p><p role="note">{T.unknown}</p>
    {!data ? <p role="status">{source.isFetching ? T.busy : T.unavailable}</p> : <form onSubmit={e => void preview(e)}><fieldset disabled={busy}>
      <Field label={T.choose}>{props => <select {...props} value={bankId} onChange={e => { setBankId(e.target.value); const entry = latest?.entries.find(x => x.bankInstitutionId === e.target.value); setName(entry?.name ?? ''); setEft(entry?.eftCode ?? ''); setActive(entry?.active ?? true) }}><option value="">{T.choose}</option>{latest?.entries.map(x => <option key={x.bankInstitutionId} value={x.bankInstitutionId}>{x.name}</option>)}</select>}</Field>
      <Field label={T.question}>{props => <textarea {...props} value={question} onChange={e => setQuestion(e.target.value)} />}</Field>
      <Button type="button" disabled={!question.trim()} onClick={() => void previewNatural()}>{T.fromText}</Button>
      <Field label={T.name}>{props => <input {...props} required maxLength={200} value={name} onChange={e => setName(e.target.value)} />}</Field>
      <Field label={T.eft}>{props => <input {...props} required maxLength={32} value={eft} onChange={e => setEft(e.target.value)} />}</Field>
      <label><input type="checkbox" checked={active} onChange={e => setActive(e.target.checked)} />{T.active}</label>
      <Field label={T.from}>{props => <input {...props} type="date" required min={data.businessDate} value={from || data.businessDate} onChange={e => setFrom(e.target.value)} />}</Field>
      <Field label={T.through}>{props => <input {...props} type="date" min={from || data.businessDate} value={through} onChange={e => setThrough(e.target.value)} />}</Field>
      <Field label={T.reason}>{props => <textarea {...props} required maxLength={4000} value={reason} onChange={e => setReason(e.target.value)} />}</Field>
      <Button type="submit">{T.preview}</Button></fieldset></form>}
    {error && <p role="alert">{T.unavailable}</p>}
    {result && preparedKey === draft && <><p>{result.preparation.nativeRequest.expectedVersion} / {result.preparation.sourceSha256}</p><ul>{result.preparation.changes.map(x => <li key={x.field}>{BANK_PREPARATION_FIELD_TEXT[x.field]}: {x.before ?? '—'} → {x.after ?? '—'}</li>)}</ul>
      <Button type="button" onClick={() => void navigate(BANK_PREPARATION_SCREEN, { state: { [BANK_PREPARATION_STATE]: result } })}>{T.open}</Button></>}
  </section>
}
