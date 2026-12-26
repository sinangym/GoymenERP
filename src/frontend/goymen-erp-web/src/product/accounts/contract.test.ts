/** Decoder sources over the five answers C's server produced on real SQL (26 Dec). No endpoint, SQL or grant acceptance claimed. */
import { describe, expect, it } from 'vitest'
import { decodeProductAccounts, decodeRule } from './contract'
import { PRODUCT, PRODUCT_2, RULES, SERVER_ENDED, SERVER_LOCATION, SERVER_PENDING, SERVER_RULE, SERVER_TEMPLATE } from './testFixtures'

describe('Z-01 Hesaplar decoder (server answers)', () => {
  it('accepts all five server answers', () => {
    expect(decodeProductAccounts(SERVER_TEMPLATE, PRODUCT)?.roles.map((role) => [role.accountCode, role.basis, role.ruleVersion]))
      .toEqual([['150.01', 'group-template', 1], [null, 'group-template', 1], ['152.01', 'group-template', 1], [null, 'group-template', 1]])
    expect(decodeProductAccounts(SERVER_RULE, PRODUCT)?.rules.map((rule) => rule.accountVerified)).toEqual([null, false])
    expect(decodeProductAccounts(SERVER_ENDED, PRODUCT)?.rules.map((rule) => [rule.effect, rule.status])).toEqual([
      ['NotApplicable', 'Approved'], ['Ended', 'Approved'], ['Account', 'Superseded']])
    expect(decodeProductAccounts(SERVER_LOCATION, PRODUCT)?.roles[0].ruleId).toBe('d1b4fce3-7aae-4c30-b6cc-c781c0b78f3d')
    expect(decodeRule(SERVER_PENDING.rules[0], PRODUCT_2)?.status).toBe('Proposed')
  })

  it('fails closed on a disagreeing role source, a verification state that contradicts the account, a self decision or an extra key', () => {
    const template = SERVER_TEMPLATE.roles
    // A group template never names a rule; a product rule always does; a source always has its version.
    expect(decodeProductAccounts({ ...SERVER_TEMPLATE, roles: [{ ...template[0], ruleId: RULES.PRODUCT_RULE.id }, ...template.slice(1)] }, PRODUCT)).toBeNull()
    expect(decodeProductAccounts({ ...SERVER_TEMPLATE, roles: [{ ...template[0], basis: 'product-rule' }, ...template.slice(1)] }, PRODUCT)).toBeNull()
    expect(decodeProductAccounts({ ...SERVER_TEMPLATE, roles: [{ ...template[0], ruleVersion: null }, ...template.slice(1)] }, PRODUCT)).toBeNull()
    expect(decodeProductAccounts({ ...SERVER_TEMPLATE, roles: [...template].reverse() }, PRODUCT)).toBeNull()
    expect(decodeRule({ ...RULES.NOT_APPLICABLE_RULE, accountVerified: false }, PRODUCT)).toBeNull()
    expect(decodeRule({ ...RULES.PRODUCT_RULE, accountVerified: null }, PRODUCT)).toBeNull()
    expect(decodeRule({ ...RULES.PRODUCT_RULE, decidedByUserId: RULES.PRODUCT_RULE.proposedByUserId }, PRODUCT)).toBeNull()
    expect(decodeRule({ ...RULES.PRODUCT_RULE, status: 'Proposed' }, PRODUCT)).toBeNull()
    expect(decodeProductAccounts(SERVER_RULE, PRODUCT_2)).toBeNull()
    expect(decodeProductAccounts({ ...SERVER_RULE, extra: 1 }, PRODUCT)).toBeNull()
  })
})
