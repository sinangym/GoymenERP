/**
 * The five answers C's server produced on real SQL. Copied verbatim from C's message,
 * not written by hand: group template, product rule + not applicable, ended + superseded, a location rule, a pending one.
 */
export const PRODUCT = 'a7410000-0000-4000-8000-0000000000a1'
export const PRODUCT_2 = 'a7410000-0000-4000-8000-0000000000a2'
export const FAMILY = 'a7410000-0000-4000-8000-0000000000f1'

const templateMissing = (role: string) => ({ role, accountId: null, accountCode: null, basis: 'group-template', ruleId: null, ruleVersion: 1,
  accountVerified: false, waitingReason: 'accounting_product_account_rule_missing' })

// 1) GROUP TEMPLATE (ruleId null, ruleVersion present)
export const SERVER_TEMPLATE = {"productId":"a7410000-0000-4000-8000-0000000000a1","day":"2027-03-01","roles":[{"role":"150","accountId":"a7410000-0000-4000-8000-000000000151","accountCode":"150.01","basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":null},{"role":"151","accountId":null,"accountCode":null,"basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":"accounting_product_account_rule_missing"},{"role":"152","accountId":"a7410000-0000-4000-8000-000000000153","accountCode":"152.01","basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":null},{"role":"153","accountId":null,"accountCode":null,"basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":"accounting_product_account_rule_missing"}],"rules":[],"unverifiedAccountCount":2}

const NOT_APPLICABLE_RULE = {"id":"256a1874-5f21-4917-af7a-35805e675991","productId":"a7410000-0000-4000-8000-0000000000a1","role":"152","locationId":null,"branchId":null,"effect":"NotApplicable","accountId":null,"accountCode":null,"validFrom":"2027-02-01","reason":"SENTETIK grup onerisi","status":"Approved","version":2,"proposedByUserId":"20000000-0000-0000-0000-000000000001","proposedAtUtc":"2026-12-26T10:20:59.2975629+00:00","decidedByUserId":"20000000-0000-0000-0000-000000000004","decidedAtUtc":"2026-12-26T10:20:59.6652236+00:00","decisionNote":"SENTETIK karar","accountVerified":null}
const PRODUCT_RULE = {"id":"1d9519cc-f26f-4c93-ac63-4e72a6b3b6fa","productId":"a7410000-0000-4000-8000-0000000000a1","role":"150","locationId":null,"branchId":null,"effect":"Account","accountId":"a7410000-0000-4000-8000-000000000152","accountCode":"150.02","validFrom":"2027-02-01","reason":"SENTETIK grup onerisi","status":"Approved","version":2,"proposedByUserId":"20000000-0000-0000-0000-000000000001","proposedAtUtc":"2026-12-26T10:20:59.2975629+00:00","decidedByUserId":"20000000-0000-0000-0000-000000000004","decidedAtUtc":"2026-12-26T10:20:59.6652236+00:00","decisionNote":"SENTETIK karar","accountVerified":false}

// 2) PRODUCT RULE (150) + NOT APPLICABLE (152; accountVerified null)
export const SERVER_RULE = {"productId":"a7410000-0000-4000-8000-0000000000a1","day":"2027-03-01","roles":[{"role":"150","accountId":"a7410000-0000-4000-8000-000000000152","accountCode":"150.02","basis":"product-rule","ruleId":"1d9519cc-f26f-4c93-ac63-4e72a6b3b6fa","ruleVersion":2,"accountVerified":false,"waitingReason":null},{"role":"151","accountId":null,"accountCode":null,"basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":"accounting_product_account_rule_missing"},{"role":"152","accountId":null,"accountCode":null,"basis":"product-rule","ruleId":"256a1874-5f21-4917-af7a-35805e675991","ruleVersion":2,"accountVerified":false,"waitingReason":"accounting_product_account_role_not_applicable"},{"role":"153","accountId":null,"accountCode":null,"basis":"group-template","ruleId":null,"ruleVersion":1,"accountVerified":false,"waitingReason":"accounting_product_account_rule_missing"}],"rules":[NOT_APPLICABLE_RULE, PRODUCT_RULE],"unverifiedAccountCount":3}

// 3) ENDED (accountVerified null) + SUPERSEDED (version 3); the roles fall back to the group as in 1, 152 stays not applicable.
const ENDED_RULE = {"id":"85737abf-709a-49ee-84b2-4e02f6cf541d","productId":"a7410000-0000-4000-8000-0000000000a1","role":"150","locationId":null,"branchId":null,"effect":"Ended","accountId":null,"accountCode":null,"validFrom":"2027-02-01","reason":"SENTETIK duzeltme","status":"Approved","version":2,"proposedByUserId":"20000000-0000-0000-0000-000000000001","proposedAtUtc":"2026-12-26T10:20:59.9631944+00:00","decidedByUserId":"20000000-0000-0000-0000-000000000004","decidedAtUtc":"2026-12-26T10:21:00.0495572+00:00","decisionNote":"SENTETIK karar","accountVerified":null}
const SUPERSEDED_RULE = {"id":"1d9519cc-f26f-4c93-ac63-4e72a6b3b6fa","productId":"a7410000-0000-4000-8000-0000000000a1","role":"150","locationId":null,"branchId":null,"effect":"Account","accountId":"a7410000-0000-4000-8000-000000000152","accountCode":"150.02","validFrom":"2027-02-01","reason":"SENTETIK grup onerisi","status":"Superseded","version":3,"proposedByUserId":"20000000-0000-0000-0000-000000000001","proposedAtUtc":"2026-12-26T10:20:59.2975629+00:00","decidedByUserId":"20000000-0000-0000-0000-000000000004","decidedAtUtc":"2026-12-26T10:20:59.6652236+00:00","decisionNote":"SENTETIK karar","accountVerified":false}
const notApplicable152 = SERVER_RULE.roles[2]
export const SERVER_ENDED = { ...SERVER_TEMPLATE, roles: [SERVER_TEMPLATE.roles[0], SERVER_TEMPLATE.roles[1], notApplicable152, SERVER_TEMPLATE.roles[3]],
  rules: [NOT_APPLICABLE_RULE, ENDED_RULE, SUPERSEDED_RULE], unverifiedAccountCount: 2 }

// 4) LOCATION RULE (&locationId=…b1): the rules as in 3; only the 150 row changes.
export const SERVER_LOCATION = { ...SERVER_ENDED, roles: [{"role":"150","accountId":"a7410000-0000-4000-8000-000000000152","accountCode":"150.02","basis":"product-rule","ruleId":"d1b4fce3-7aae-4c30-b6cc-c781c0b78f3d","ruleVersion":2,"accountVerified":false,"waitingReason":null},
  ...SERVER_ENDED.roles.slice(1)] }

// 5) PENDING (decision fields null) from GET …/product-accounts/pending
export const SERVER_PENDING = {"rules":[{"id":"9dcaf144-76ef-4681-824b-54f986f6f06c","productId":"a7410000-0000-4000-8000-0000000000a2","role":"153","locationId":null,"branchId":null,"effect":"Account","accountId":"a7410000-0000-4000-8000-000000000154","accountCode":"153.01","validFrom":"2027-02-01","reason":"SENTETIK grup onerisi","status":"Proposed","version":1,"proposedByUserId":"20000000-0000-0000-0000-000000000001","proposedAtUtc":"2026-12-26T10:20:59.2975629+00:00","decidedByUserId":null,"decidedAtUtc":null,"decisionNote":null,"accountVerified":false}]}

export const RULES = { NOT_APPLICABLE_RULE, PRODUCT_RULE, ENDED_RULE, SUPERSEDED_RULE }
export { templateMissing }
