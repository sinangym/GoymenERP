/**
 * DOM test harness for the Product screens.
 *
 * Mounts the REAL shell (`AppShell`, `ShellProvider`, `CapabilityRoute`) around the
 * Product routes, so every test goes through the same bootstrap, capability
 * resolution and entry gate the running app does. It does NOT build a second shell
 * or a second router — the Product lane reuses the shared ones and supplies only
 * its own route table.
 *
 * The fixtures below mirror the PUBLISHED wire shapes (`ProductPage`,
 * `ProductCardView`, `ProductMutationResponse`, `ProductCodeGroup`). They are
 * component evidence, not API evidence: no Product service, host mapping or SQL
 * exists, so nothing here proves a live endpoint.
 */

import { render, type RenderResult } from '@testing-library/react'
import { RouterProvider, createMemoryRouter } from 'react-router'
import { QueryClient } from '@tanstack/react-query'
import { vi } from 'vitest'
import { ShellProvider } from '../shell/ShellProvider'
import { AppShell } from '../shell/AppShell'
import { SHELL_CAPABILITY_CONTRACT_VERSION } from '../shell/api'
import { productRoutes } from './productRoutes'
import { PRODUCT_CAPABILITY } from './capabilities'
import { COGS_SOURCE } from './cogsClassification/contract'
import { PURPOSE_SOURCE } from './purposeProfile/contract'

export const COMPANY_A = 'aaaaaaaa-0000-0000-0000-000000000001'
export const COMPANY_B = 'bbbbbbbb-0000-0000-0000-000000000002'
export const PRODUCT_1 = '11111111-1111-1111-1111-111111111111'
export const PRODUCT_2 = '22222222-2222-2222-2222-222222222222'
export const GROUP_SAC = 'aaaaaaa1-0000-0000-0000-000000000001'
export const CLASS_FLAT = 'cccccccc-0000-0000-0000-000000000001'
export const FAMILY_FLAT = 'bbbbbbb1-0000-0000-0000-000000000001'

/** `ProductReferenceOptions` — classes/families plus the unavailable-catalogue list. */
export function referenceOptions(over: Record<string, unknown> = {}) {
  return {
    groupId: GROUP_SAC,
    classId: null,
    classes: [{ id: CLASS_FLAT, displayName: 'Yassı ürün' }],
    families: [{ id: FAMILY_FLAT, displayName: 'Soğuk hadde' }],
    units: [],
    trackingPolicies: [],
    templates: [],
    unavailableCatalogs: [],
    ...over,
  }
}

const IDENTITY = {
  userId: '99999999-9999-9999-9999-999999999999',
  displayName: 'Kullanıcı A',
  email: null,
  allowedCompanyIds: [COMPANY_A, COMPANY_B],
  mustChangePassword: false, localCredentialVersion: null, authenticationSessionBinding: null,
}

const DIRECTORY = [
  { id: COMPANY_A, code: 'GDC', legalName: 'Göymen A', isPlaceholder: true },
  { id: COMPANY_B, code: 'GSP', legalName: 'Göymen B', isPlaceholder: true },
]

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  })
}

/** `ProductCodeGroup[]` — the only reference read the contract publishes. */
export function codeGroups() {
  return [{ id: GROUP_SAC, name: 'Sac', prefix: 'SAC' }]
}

/** `ProductRolesView`: every key present, each a tagged `{value, provenance}`. */
export function roles(over: Record<string, unknown> = {}) {
  return {
    purchasable: { value: true, provenance: 'manual' },
    sellable: { value: false, provenance: 'manual' },
    productionInput: { value: null, provenance: 'not-evaluated' },
    productionOutput: { value: true, provenance: 'derived' },
    ...over,
  }
}

/** `ProductDraftView` — the product core, shared by list items and the card. */
export function productCore(over: Record<string, unknown> = {}) {
  return {
    id: PRODUCT_1,
    code: 'SAC-42',
    name: 'Siyah sac',
    groupId: GROUP_SAC,
    classId: null,
    familyId: null,
    roles: roles(),
    lifecycle: 'Draft',
    version: '7',
    createdAtUtc: '2026-01-01T00:00:00+00:00',
    updatedAtUtc: '2026-09-12T07:00:00+00:00',
    labels: { group: 'Sac', class: null, family: null, primaryStockUnit: 'kg' },
    completeness: { evaluation: 'Incomplete', missingFields: ['references.units.stock'] },
    ...over,
  }
}

/** `ProductPage`. */
export function productPage(over: Record<string, unknown> = {}) {
  return { items: [productCore()], nextCursor: null, ...over }
}

/** `ProductReferences`. */
export function references(over: Record<string, unknown> = {}) {
  return {
    templateId: null,
    templateVersion: null,
    attributes: null,
    units: { stock: null, purchase: null, sales: null, price: null, production: null, package: null },
    trackingPolicyId: null,
    ...over,
  }
}

/**
 * `ProductCardView`. The card-level `completeness` is a compatibility projection of
 * `product.completeness` in the source, so the fixture emits it too — and the
 * decoder deliberately reads only the product one.
 */
export function productCard(over: Record<string, unknown> = {}) {
  const product = (over.product ?? productCore()) as Record<string, unknown>
  return {
    product,
    references: references(),
    completeness: product.completeness,
    ...over,
  }
}

/** `ProductMutationResponse`. */
export function mutation(over: Record<string, unknown> = {}) {
  return { card: productCard(), isReplay: false, ...over }
}

/** `ProductHistoryEntryView`, a creation by default. */
export function historyEntry(over: Record<string, unknown> = {}) {
  return {
    eventId: 'eeeeeeee-0000-0000-0000-000000000001',
    operation: 'DraftCreate',
    occurredAtUtc: '2026-09-10T08:00:00Z',
    versionBefore: null,
    versionAfter: '1',
    reason: 'Ürün taslağı oluşturma',
    changedFields: [],
    ...over,
  }
}

/** `ProductHistoryView` for PRODUCT_1: one creation. */
export function productHistory(over: Record<string, unknown> = {}) {
  return { productId: PRODUCT_1, entries: [historyEntry()], truncated: false, ...over }
}

/** `ProductDuplicateCandidates`: the exact-name rule, no other card by default. */
export function duplicateCandidates(over: Record<string, unknown> = {}) {
  return { rule: 'exactName', name: 'Sac', exactName: [], hasMore: false, sameTechnical: [], sameTechnicalHasMore: false, ...over }
}

export interface RecordedCall {
  readonly url: string
  readonly method: string
  readonly companyId: string | null
  readonly idempotencyKey: string | null
  readonly body: string | null
  readonly formData: FormData | null
}

export interface HarnessConfig {
  readonly capabilities?: readonly string[]
  /**
   * The capability generation the server answers with. A re-entry after a real
   * 403 legitimately receives a NEW one; a test that wants to prove recovery
   * across that change re-installs the mock with a different value mid-test.
   */
  readonly capabilityGeneration?: string
  /** The shell's company-directory read; failing it removes the whole outlet. */
  readonly onDirectory?: () => Response
  readonly onList?: (url: string) => Response | Promise<Response>
  readonly onCard?: (url: string) => Response | Promise<Response>
  readonly onHistory?: (url: string) => Response | Promise<Response>
  /** `GET /products/duplicate-candidates`; defaults to no other card with the name. */
  readonly onDuplicates?: (url: string) => Response | Promise<Response>
  readonly onGroups?: () => Response | Promise<Response>
  /** May be deferred, so a test can resolve it in the same batch as a command's answer. */
  readonly onOptions?: (url: string) => Response | Promise<Response>
  readonly onCreate?: (attempt: number, body: string | null) => Response | Promise<Response>
  readonly onEdit?: (attempt: number, body: string | null) => Response | Promise<Response>
  readonly onActivate?: (attempt: number, body: string | null) => Response | Promise<Response>
  /** `POST /products/{id}/deactivation`; defaults to an Inactive v8 card. */
  readonly onDeactivate?: (attempt: number, body: string | null) => Response | Promise<Response>
  /** `POST /products/{id}/reactivation`; defaults to an Active v8 card. */
  readonly onReactivate?: (attempt: number, body: string | null) => Response | Promise<Response>
  readonly onImportPreview?: (body: FormData) => Response | Promise<Response>
  readonly onImportApply?: (attempt: number, body: FormData) => Response | Promise<Response>
  /** `GET/PUT /product-item-types/{id}` (SAT-D134); defaults to 403 — `product.item-type.manage` is granted to no role. */
  readonly onItemType?: (method: string, body: string | null) => Response | Promise<Response>
  /** `GET/PUT /product-dimensions/{id}` (BS-9); defaults to 403 — `product.dimension.manage` is granted to no role. */
  readonly onDimension?: (method: string, body: string | null) => Response | Promise<Response>
  /** `GET/POST /product-profile-weight-tables` (URN-D13…D16); defaults to 403 — the import name is granted to no role. */
  readonly onProfileWeights?: (method: string, body: string | null) => Response | Promise<Response>
  /** `GET/POST/PUT /product-package-standards` (B-08/BS-10); defaults to 403 — the manage name is granted to no role. */
  readonly onPackageStandards?: (method: string, body: string | null) => Response | Promise<Response>
  /** Synthetic owner DTO only. GET is the existing global read; no COGS write grant is inferred. */
  readonly onCogsClassification?: (method: string, body: string | null) => Response | Promise<Response>
}

/**
 * Installs a fetch mock covering the shell bootstrap plus the Product endpoints.
 * Returns the recorded calls so a test can assert what actually left the client —
 * notably that every Product request carries the committed company as its
 * validated origin (`X-Company-Id`) and that no `companyId` ever enters a payload.
 */
export function installFetch(config: HarnessConfig = {}) {
  const calls: RecordedCall[] = []
  let createAttempts = 0
  let editAttempts = 0
  let activationAttempts = 0
  let deactivationAttempts = 0
  let reactivationAttempts = 0
  let importAttempts = 0

  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input.toString()
    const headers = (init?.headers ?? {}) as Record<string, string>
    const method = (init?.method ?? 'GET').toUpperCase()
    const body = typeof init?.body === 'string' ? init.body : null
    const formData = init?.body instanceof FormData ? init.body : null
    calls.push({
      url,
      method,
      companyId: headers['X-Company-Id'] ?? null,
      idempotencyKey: headers['Idempotency-Key'] ?? null,
      body,
      formData,
    })

    if (url.includes('/identity/me')) return json(IDENTITY)
    if (url.includes('/organization/companies')) return config.onDirectory?.() ?? json(DIRECTORY)
    if (url.includes('/shell/capabilities')) {
      return json({
        contractVersion: SHELL_CAPABILITY_CONTRACT_VERSION,
        generation: config.capabilityGeneration ?? 'gen-1',
        capabilities:
          config.capabilities ?? [
            PRODUCT_CAPABILITY.productsList,
            PRODUCT_CAPABILITY.productsDetail,
          ],
      })
    }
    // Before `/products`: the edit route `/product-package-standards/products/{id}` contains that segment.
    if (url.includes('/product-package-standards')) {
      return (await config.onPackageStandards?.(method, body)) ?? json({}, 403)
    }
    if (url.includes('/product-cogs-classifications/')) {
      const custom = await config.onCogsClassification?.(method, body)
      if (custom !== undefined) return custom
      if (method !== 'GET') return json({}, 403)
      const productId = decodeURIComponent(url.split('/product-cogs-classifications/')[1].split(/[?#]/)[0])
      return json({ companyId: headers['X-Company-Id'] ?? null, productId, productVersion: '7', classificationVersion: '0',
        classification: null, changedInCompanyId: null, updatedAtUtc: null, sourceVersion: COGS_SOURCE })
    }
    // Z-01: the card purpose profile reads as "never set" unless a test answers it.
    if (url.includes('/product-purpose-profiles/')) {
      if (method !== 'GET') return json({}, 403)
      const productId = decodeURIComponent(url.split('/product-purpose-profiles/')[1].split(/[?#/]/)[0])
      return json({ companyId: headers['X-Company-Id'] ?? null, productId, productVersion: '7', isDraft: false,
        roles: { purchasable: null, sellable: null, productionInput: null, productionOutput: null }, derivedRoles: [], profileVersion: '0',
        boughtForResale: null, customerGoodsProcessing: null, defaultPurchasePurpose: null, workCenters: [], allowedClasses: [], updatedAtUtc: null, pending: null,
        sourceVersion: PURPOSE_SOURCE })
    }
    if (url.includes('/products/code-groups')) {
      return (await config.onGroups?.()) ?? json(codeGroups())
    }
    if (url.includes('/products/reference-options')) {
      return (await config.onOptions?.(url)) ?? json(referenceOptions())
    }
    if (url.includes('/products')) {
      if (url.includes('/products/imports/preview') && method === 'POST' && formData !== null) {
        return (await config.onImportPreview?.(formData)) ?? json({}, 501)
      }
      if (url.endsWith('/products/imports') && method === 'POST' && formData !== null) {
        importAttempts += 1
        return (await config.onImportApply?.(importAttempts, formData)) ?? json({}, 501)
      }
      if (method === 'PATCH') {
        editAttempts += 1
        return (
          (await config.onEdit?.(editAttempts, body)) ??
          json(mutation({ card: productCard({ product: productCore({ version: '8' }) }) }))
        )
      }
      if (method === 'POST') {
        if (/\/products\/[^/?]+\/activation/.test(url)) {
          activationAttempts += 1
          return (
            (await config.onActivate?.(activationAttempts, body)) ??
            json(
              mutation({
                card: productCard({ product: productCore({ lifecycle: 'Active', version: '8' }) }),
              }),
            )
          )
        }
        if (/\/products\/[^/?]+\/deactivation/.test(url)) {
          deactivationAttempts += 1
          return (
            (await config.onDeactivate?.(deactivationAttempts, body)) ??
            json(
              mutation({
                card: productCard({ product: productCore({ lifecycle: 'Inactive', version: '8' }) }),
              }),
            )
          )
        }
        if (/\/products\/[^/?]+\/reactivation/.test(url)) {
          reactivationAttempts += 1
          return (
            (await config.onReactivate?.(reactivationAttempts, body)) ??
            json(
              mutation({
                card: productCard({ product: productCore({ lifecycle: 'Active', version: '8' }) }),
              }),
            )
          )
        }
        createAttempts += 1
        return (await config.onCreate?.(createAttempts, body)) ?? json(mutation(), 201)
      }
      if (url.includes('/products/duplicate-candidates')) {
        return (await config.onDuplicates?.(url)) ?? json(duplicateCandidates())
      }
      if (/\/products\/[^/?]+\/history/.test(url)) {
        return (await config.onHistory?.(url)) ?? json(productHistory())
      }
      // `/products/{id}` (and `/products/{id}/draft`) have a segment after
      // `products`; `/products?x` does not.
      if (/\/products\/[^?]+/.test(url)) return (await config.onCard?.(url)) ?? json(productCard())
      return (await config.onList?.(url)) ?? json(productPage())
    }
    if (url.includes('/product-item-types/')) {
      return (await config.onItemType?.(method, body)) ?? json({}, 403)
    }
    if (url.includes('/product-dimensions/')) {
      return (await config.onDimension?.(method, body)) ?? json({}, 403)
    }
    if (url.includes('/product-profile-weight-tables')) {
      return (await config.onProfileWeights?.(method, body)) ?? json({}, 403)
    }
    throw new Error(`unexpected fetch: ${url}`)
  })

  vi.stubGlobal('fetch', fetchMock)
  return { calls }
}

/**
 * Renders the shell with the Product routes mounted, at `initialPath`.
 *
 * The router is returned so a test can drive a navigation the SCREEN did not
 * initiate — browser Back, a sidebar link — which is the class of exit the local
 * Cancel handler never saw. The shell's own nav has no Product entry here because
 * mounting it is the shell owner's delta, so the router is the honest stand-in.
 */
export function renderProductApp(
  initialPath: string,
): RenderResult & {
  readonly router: ReturnType<typeof createMemoryRouter>
  readonly queryClient: QueryClient
} {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false, staleTime: 0, refetchOnWindowFocus: false } },
  })
  const router = createMemoryRouter(
    [{ path: '/', element: <AppShell />, children: productRoutes }],
    { initialEntries: [initialPath] },
  )
  return {
    ...render(
      <ShellProvider queryClient={queryClient}>
        <RouterProvider router={router} />
      </ShellProvider>,
    ),
    router,
    queryClient,
  }
}
