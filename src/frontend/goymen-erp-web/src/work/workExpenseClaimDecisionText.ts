/**
 * İP-15 3a-2: why Onaylarım may refuse an expense claim decision. Work keeps the owner's codes on the owner surface (a
 * refusal reaches this screen as its status only), so the screen names the owner's possible reasons in one sentence.
 */
export const EXPENSE_CLAIM_DECISION_REFUSAL_HINT =
  'Masraf beyanında olası nedenler: beyanın çalışanı, gireni, düzelteni, göndereni, taslağa döndüreni veya ilk onaylayanı karar veremez; '
  + 'ikinci adımı yalnız onay matrisindeki kuralın rolü onaylar veya reddeder; ilk onayda kaydedilen matris değiştiyse '
  + 'ya da sona erdiyse beyan ilk onaylı olarak bekler.'

/**
 * The hint under a refused expense claim decision: Work answers the owner's business-rule refusals (maker ≠ checker,
 * second-step role, a changed matrix, a decided claim) as a 422; other statuses carry no hint.
 */
export const expenseClaimRefusalHint = (status: number): string | null =>
  status === 422 ? EXPENSE_CLAIM_DECISION_REFUSAL_HINT : null
