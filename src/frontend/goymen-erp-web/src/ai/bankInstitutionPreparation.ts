import { financePolicyShape as S } from '../settings/financePolicyContract'
export const BANK_PREPARATION_PATH = '/ai/preparations/bank-institutions'
export const BANK_PREPARATION_STATE = 'aiBankInstitutionPreparation'
export const BANK_PREPARATION_SCREEN = '/ayarlar/banka-kurumlari'
export interface BankProposal { readonly expectedVersion: string; readonly bankInstitutionId: string | null; readonly name: string; readonly eftCode: string; readonly active: boolean; readonly validFrom: string; readonly validThrough: string | null; readonly reason: string }
export interface BankInput { readonly bankInstitutionId: string | null; readonly name: string; readonly eftCode: string; readonly active: boolean }
export interface BankPreparation { readonly companyId: string; readonly actorId: string; readonly sourceSha256: string; readonly screenPath: typeof BANK_PREPARATION_SCREEN; readonly nativeRequest: { readonly expectedVersion: string; readonly validFrom: string; readonly validThrough: string | null; readonly entries: readonly BankInput[]; readonly reason: string }; readonly changes: readonly { readonly field: string; readonly before: string | null; readonly after: string | null }[]; readonly hasSegregationOfDutiesConflict: null; readonly affectedOperations: null }
export interface BankPreparationHandoff { readonly proposal: BankProposal; readonly preparation: BankPreparation }
const version = (x: unknown): x is string => typeof x === 'string' && /^(0|[1-9][0-9]*)$/.test(x) && BigInt(x) <= 9223372036854775807n
export function decodeBankProposal(raw: unknown): BankProposal | null {
  return S.object(raw) && S.exact(raw, ['expectedVersion', 'bankInstitutionId', 'name', 'eftCode', 'active', 'validFrom', 'validThrough', 'reason']) && version(raw.expectedVersion)
    && (raw.bankInstitutionId === null || S.guid(raw.bankInstitutionId)) && S.text(raw.name) && S.text(raw.eftCode) && typeof raw.active === 'boolean'
    && S.date(raw.validFrom) && (raw.validThrough === null || S.date(raw.validThrough)) && S.text(raw.reason) ? raw as unknown as BankProposal : null
}
export function decodeBankPreparation(raw: unknown, company: string, actor: string): BankPreparation | null {
  if (!S.object(raw) || !S.exact(raw, ['companyId', 'actorId', 'sourceSha256', 'screenPath', 'nativeRequest', 'changes', 'hasSegregationOfDutiesConflict', 'affectedOperations'])
    || raw.companyId !== company || raw.actorId !== actor || raw.screenPath !== BANK_PREPARATION_SCREEN || typeof raw.sourceSha256 !== 'string' || !/^[0-9a-f]{64}$/.test(raw.sourceSha256)
    || raw.hasSegregationOfDutiesConflict !== null || raw.affectedOperations !== null || !S.object(raw.nativeRequest)) return null
  const n = raw.nativeRequest
  if (!S.exact(n, ['expectedVersion', 'validFrom', 'validThrough', 'entries', 'reason']) || !version(n.expectedVersion) || !S.date(n.validFrom)
    || !(n.validThrough === null || S.date(n.validThrough)) || !S.text(n.reason) || !Array.isArray(n.entries) || n.entries.length > 256
    || !n.entries.every(x => S.object(x) && S.exact(x, ['bankInstitutionId', 'name', 'eftCode', 'active']) && (x.bankInstitutionId === null || S.guid(x.bankInstitutionId)) && S.text(x.name) && S.text(x.eftCode) && typeof x.active === 'boolean')
    || !S.unique(n.entries, x => (x as BankInput).eftCode) || n.entries.filter(x => (x as BankInput).bankInstitutionId === null).length > 1
    || !S.unique(n.entries.filter(x => (x as BankInput).bankInstitutionId !== null), x => (x as BankInput).bankInstitutionId)
    || !Array.isArray(raw.changes) || !raw.changes.every(x => S.object(x) && S.exact(x, ['field', 'before', 'after']) && typeof x.field === 'string' && ['name', 'eftCode', 'active', 'validFrom', 'validThrough'].includes(x.field) && (x.before === null || typeof x.before === 'string') && (x.after === null || typeof x.after === 'string')) || !S.unique(raw.changes, x => (x as { field: string }).field)) return null
  return raw as unknown as BankPreparation
}
export function decodeBankHandoff(raw: unknown, company: string, actor: string): BankPreparationHandoff | null {
  if (!S.object(raw) || !S.exact(raw, ['proposal', 'preparation'])) return null
  const proposal = decodeBankProposal(raw.proposal), preparation = decodeBankPreparation(raw.preparation, company, actor)
  return proposal && preparation && proposal.expectedVersion === preparation.nativeRequest.expectedVersion ? { proposal, preparation } : null
}
