namespace GoymenERP.Api.Shell;

/// <summary>
/// Accepted registry revisions, one per provider set the host or a test builds.
///
/// ORG-03 moved Organization's contract version 1.0 → 1.1, which changes every revision containing
/// it: EIGHT constants were re-derived and renamed <c>OrganizationV10</c> → <c>OrganizationV11</c>.
/// The name states which provider versions the value is for, so leaving a 1.1 hash under a
/// <c>…V10</c> name would make the identifier lie — and the rename has a compiler for a verifier,
/// where a prose change would not.
///
/// FIVE constants deliberately keep <c>OrganizationV10</c> in both name and value, and they are
/// named here so nobody reads them as overlooked:
/// <c>CounterpartyV15OrganizationV10ProductV10AndSalesV10</c>,
/// <c>…ProductV10SalesV10AndFinanceV10</c>,
/// <c>…PublishedSalesV10AndFinanceV10</c>,
/// <c>…PublishedSalesV10FinanceV10AndManufacturingV10</c> and
/// <c>…PublishedSalesV10PublishedFinanceV10AndManufacturingV10</c>. Nothing constructs those
/// provider sets today — no host row, no test — so each remains internally consistent: a 1.0 value
/// under a 1.0 name, describing a composition that no longer exists. That is a true statement about
/// a dead set, which is a better thing to leave behind than a fresh value under a stale name.
/// Deleting them is a separate claim and is not made here.
///
/// CARI-NORMAL publishes THREE of Counterparty's four declarations — C-01 list, C-02 create and
/// C-03 detail — so all NINE host rows move, Counterparty being in every composition. Their names
/// carry <c>PublishedListCreateAndDetail</c>, and the form needs a word because it differs from the
/// <c>Published…</c> prefix Sales, Finance, Manufacturing and Accounting carry:
/// <list type="bullet">
/// <item>A bare <c>Published</c> prefix asserts WHOLENESS, which is false at two of four. That is
/// the defect caught in <c>…AndAccountingV10</c>, where the identifier said "staged" while six of
/// seven were live — there the name could not carry the partiality and a comment had to. Here it
/// can, and a name is checked by a compiler while a comment ages.</item>
/// <item>The DECLARATION set is already pinned by <c>V15</c>: the contract version IS the statement
/// "these four exist", and if that set changes the version moves. So the old
/// <c>ListCreateLinkAndDetail</c> restated an invariant the version already carried. The PUBLISHED
/// subset is the only part that varies, so it is the only part the name should carry — a name whose
/// content never changes is noise.</item>
/// <item>The convention closes on itself: at full publication these become
/// <c>PublishedListCreateLinkAndDetail</c>, the enumerative form Counterparty already used, rather
/// than leaving a prefix that needs reinterpreting.</item>
/// </list>
/// The values come from ORG's independent derivation, produced before CARİ's local PowerShell
/// execution-policy refusal was reported. It calibrated the same model against main (9/9) and the
/// obsolete create+detail-only set (9/9). The three disposable envelope constants do NOT move, all
/// nine normal-host values DO move, and none reuses its obsolete two-flag counterpart.
/// </summary>
// W8: ten live rows re-derived in place by ComputeCandidateRevision over integrated providers.
// Purchasing 1.15 and Settings 1.18 repair route/control declarations; grants and staging are unchanged.
// Integrated train runtime gate: the three Settings/paint/Work tuples below were re-derived by exact-provider tests; no declarations or grants changed.
// Completion train: seven active provider tuple pins re-derived by the native registry producer; no grants or activation.
// B3: Purchasing 1.27 supplier-confirmation control; affected normal-host revisions measured from native providers.
// P2-b (YOL-D51): Inventory 1.23 adds the opening batch approval route; the six host rows containing it re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
// P2-c (YOL-D51): Counterparty 1.10 adds the Cari opening batch prepare and approve routes; every live row carrying Counterparty,
// including the two disposable C-01 envelopes (both screens stay closed there), re-derived in place by
// ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
// P2-c2 (KIM-D72): Counterparty 1.11 adds the integration code control of the C-03 detail; every live row carrying
// Counterparty, including the two disposable C-01 envelopes (the control stays closed there), re-derived in place by
// ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
internal static class ShellCapabilityRegistryAuthorities
{
    // Produced by the exact actual-host tuple test, including STK-S13's separate provider.
    // Tren-1 K3 fix F5 (ROL-D12): Accounting 1.11 adds the accounting.periods.reopen control; every row containing the
    // Accounting provider re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // Tren-1 W8 (UI-64, API-33 / API-36): Sales 1.27 publishes the four invoice controls of the S-09 list; every row that
    // contains the Sales provider re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision; names unchanged.
    // W1-A: Settings 1.19 adds the approval duration screen; re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // WP-A1: Settings 1.20 declares the AI gateway policy screen (not yet implemented); re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // WP-A5: Settings 1.21 implements the AI management screen and adds its read-only event list control; this row and the
    // Work row below re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // WP15: Settings 1.22 (merged after WP-A5 1.21) adds the legal deadline calendar and upcoming legal deadlines screens;
    // re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string FullNormalHostWithSettingsAndPaintMemberships = "sha256:l28Qh7pU8Sp12NNl-EVHNdNyESTjPhm9QbtIvqTWtLc";
    // WP9: the actual host adds Work 1.0 (work.tasks.mine route + work.tasks.assign control); produced by
    // ShellCapabilityRegistry.ComputeCandidateRevision over the actual providers.
    // WP2: Work 1.1 adds the work.approvals.follow-up route; re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string FullNormalHostWithSettingsPaintMembershipsAndWork = "sha256:oghkdEVJjqfOsBnt3GD3tTSrQChUOCryo6TrzhsLxfY";
    // Tren-1 wave 7: Settings 1.11 and Inventory 1.9; active authority rows re-derived in place
    // by ShellCapabilityRegistry.ComputeCandidateRevision over actual providers; historical rows preserved.
    // Tren-1 wave 6: Manufacturing 1.11, Inventory 1.8, Identity 1.2 and Settings 1.9; active authority rows
    // re-derived in place by the real ShellCapabilityRegistry.ComputeCandidateRevision producer, without running tests.

    // ORG-04: Organization 1.2 adds the read-only work-center card route (organization.work-centers.read, no
    // new permission). Every live normal-host row carries Organization, so all nine were renamed V11 -> V12
    // and re-derived by ShellCapabilityRegistry.ComputeCandidateRevision over main f72978ef's real providers with
    // this change's Organization 1.2 provider; the historical ProductV10 row keeps its V11 name and value.
    // ORG master edit: Organization 1.3 adds five create/edit controls (organization.sites/locations/work-centers.write).
    // Every live normal-host row carries Organization, so all nine were renamed V12 -> V13 and re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over main 00a87981's providers with this change's Organization 1.3.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // IP-27 PR6: Counterparty 1.12 publishes the account link workspace (the C01 envelopes read the owner contract version); re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string CounterpartyV15PublishedListCreateAndDetailAndOrganizationV13 =
        "sha256:IuUL2dCkx92DH3Tdi3nWcZmfh_e_LYVbUIuQ2kiLt-E";

    // Counterparty 1.5 + Organization 1.1 + Product 1.1 (U-01-360): the normal host's set once Product
    // publishes its four screens.
    // Product 1.2 (DEC-CAR-003 / PRD-PERM-001) adds the deactivate and reactivate controls under the card. Every live
    // normal-host row carries Product, so all eight were renamed ProductV11 -> V12 and re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over main 514eb1fd's providers with this change's Product 1.2.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // W8 SAT-D419/D422: Counterparty 1.5 + Organization 1.5 + Product 1.3 (COGS control); the missed reduced-host row
    // is re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision's real provider test. No grant or flag changes.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13AndProductV12 =
        "sha256:mAu6cGHZ6lvXqrT6FMZl2qvc7KX2VdQVT6SoU9pk3u4";

    // Counterparty 1.5 + Organization 1.0 + Product 1.0 + Sales 1.0 (#321): the normal host while Sales'
    // draft screens were staged. Superseded by the published set below (#328); no host serves it now.
    internal const string CounterpartyV15OrganizationV10ProductV10AndSalesV10 =
        "sha256:b6YPCP_FsrRvvQ-V6nM8bH6q96qEvqHghZEu40Ihsps";

    // Counterparty 1.5 + Organization 1.0 + Product 1.0 + Sales 1.0 PUBLISHED (#328, S03-c): the three Sales
    // draft screens available. Computed by the ComputeRevision reproduction (which re-derives every accepted
    // constant) and, independently, by ORG (5735275571) and SİPARİŞ; pinned by test.
    // Re-measured for SALES-A1 (the Sales approve control on S-04): ComputeRevision reproduction, and
    // independently re-checked (ORG DATA ONLY); the control keeps its parent's context; pinned by test.
    // DEC-SAL-003: Sales 1.2 adds the delivery-schedule control of the S-04 detail; this row was re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over main aaea20d0's providers with this change's Sales 1.2.
    // DEC-SAL-005: Sales 1.3 adds the cancel control of the S-04 detail; this row and every later live row carrying
    // PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision over main 533de013's providers
    // with this change's Sales 1.3 (SalesV12 -> SalesV13).
    // DEC-SAL-002: Sales 1.4 adds the quantity-revision control of the S-04 detail; this row and the seven later live rows
    // carrying PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:")
    // over main 27591d0d's providers with this change's Sales 1.4 (SalesV13 -> SalesV14).
    // No 30 / SAT-D12: Sales 1.7 (the force-close control) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-20 / SAT-D27: Sales 1.8 (the six S-01 request/quote screens and their three controls) re-derived this long-lived row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-60 / UI-61: Sales 1.9 (the S-07 dispatch list and S-08 invoice candidates) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // SAT-D24 / SAT-D44 merged over UI-60 / UI-61: Sales 1.10 (the expired-quote approval control beside S-07 / S-08) re-derived
    // this long-lived row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical
    // name suffix is kept.
    // UI-80: Sales 1.11 (the Sales reports screen, API-41 / API-42) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-36 PR4 (merged after SAT-D17): Sales 1.18 (sales.invoices.finalize registered, ungranted; manifest v25) re-derived every live row carrying Sales
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12AndPublishedSalesV15 =
        "sha256:suQAZYzlI86cN9wwxSB9balfXnputxYOZeTqGBXUi60";

    // ... + Finance 1.0 (#325, FIN-UI-1a) beside the STAGED Sales screens. Superseded when Sales was published
    // (#328, below); no host serves it now. Computed by the ComputeRevision reproduction and,
    // independently, by ORG (#325 5735351391, row C+O(1.0)+P+S(staged)+F); pinned by test.
    internal const string CounterpartyV15OrganizationV10ProductV10SalesV10AndFinanceV10 =
        "sha256:lF5_r5EE4pCtayLb0jU4EpudtyzrbgqoRmuQP0KPsbM";

    // Counterparty 1.5 + Organization 1.0 + Product 1.0 + Sales 1.0 PUBLISHED + Finance 1.0 staged (#328 on #325):
    // the normal host once both had landed. Superseded when Finance was published (FIN-UI-1c, below); no host
    // serves it now. Computed by the ComputeRevision reproduction and, independently,
    // by SİPARİŞ and ORG (#325 5735351391, row C+O(1.0)+P+S(available)+F); pinned by test.
    // Re-measured for SALES-A1 (the Sales approve control on S-04): ComputeRevision reproduction, and
    // independently re-checked (ORG DATA ONLY); the control keeps its parent's context; pinned by test.
    internal const string CounterpartyV15OrganizationV10ProductV10PublishedSalesV10AndFinanceV10 =
        "sha256:k4ntHKfePXRG0zXAOwmnOhmIhz5vH9-nkPl-SAERoUo";

    // ... + Manufacturing 1.0 staged (#323, MFG-UI) on top of #328/#325: the normal host once Manufacturing
    // registered its (staged) order detail and facts control beside published Sales and staged Finance.
    // Superseded when Finance was published (FIN-UI-1c, below); no host serves it now.
    // Computed by the ComputeRevision reproduction and, independently, by SİPARİŞ and ORG; pinned by test.
    // Re-measured for SALES-A1 (the Sales approve control on S-04): ComputeRevision reproduction, and
    // independently re-checked (ORG DATA ONLY); the control keeps its parent's context; pinned by test.
    internal const string CounterpartyV15OrganizationV10ProductV10PublishedSalesV10FinanceV10AndManufacturingV10 =
        "sha256:4t0WLHeESBuAWHskrXQbOGmYsGTjY_hmkTu3D55qBSE";

    // FIN-T05/FIN-T06: Counterparty 1.5 + Organization 1.1 + Product 1.0 + Sales 1.0 PUBLISHED + Finance 1.1
    // PUBLISHED. Finance 1.2 adds the R47 payment routes and controls after the 1.1 record/reversal declarations while preserving
    // their exact context, scope and parent relations. Derived from the integrated provider tuple and pinned by test.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // Finance 1.3 adds the dedicated customer-instrument list route under the existing read permission. This row and
    // every later live normal-host row were re-derived from the integrated provider tuple; disposable envelopes do not move.
    // F-03 allocation reads: Finance 1.5 adds the allocation list route and write child control under separate read/write permissions.
    // FI04: Finance 1.6 adds metadata-read list/detail routes; amount-read remains endpoint disclosure only.
    // The long-lived constant identifiers retain their historical V15 suffix so references outside this central file do not
    // churn; their reviewed values below are re-derived from the provider that reports ContractVersion 1.6.
    // No 30 / SAT-D12: Sales 1.7 (the force-close control) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-20 / SAT-D27: Sales 1.8 (the six S-01 request/quote screens and their three controls) re-derived this long-lived row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-60 / UI-61: Sales 1.9 (the S-07 dispatch list and S-08 invoice candidates) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // SAT-D24 / SAT-D44 merged over UI-60 / UI-61: Sales 1.10 (the expired-quote approval control beside S-07 / S-08) re-derived
    // this long-lived row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical
    // name suffix is kept.
    // UI-80: Sales 1.11 (the Sales reports screen, API-41 / API-42) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15AndPublishedFinanceV15 =
        "sha256:hpeAiJa_UzpMjTbKLqWpSV_-W2M5PTRGJ4MlFIeOAeA";

    // FIN-UI-1c: ... + Manufacturing 1.0 staged: the normal host (C+O+P+S(published)+F(published)+M(staged)).
    // Computed by the ComputeRevision reproduction and, independently, by ORG (DATA ONLY); pinned by test.
    // Superseded when Manufacturing was published (MFG-UI-F, below); no host serves it now.
    internal const string CounterpartyV15OrganizationV10ProductV10PublishedSalesV10PublishedFinanceV10AndManufacturingV10 =
        "sha256:90oJBLWkzXFLflvbeE_AAOrVoe9ZowFEqClCaq_tel4";

    // MFG-UI-F / MFG-ORD / MFG plan controls: ... + Manufacturing 1.2 PUBLISHED. Version 1.2 keeps the
    // four route declarations and the two order-detail controls, then adds approve and order-create as
    // child controls of the existing plan-detail route. Publication grants nothing; every control keeps
    // its parent's route, screen, context and company-wide scope and adds only existing permissions.
    // Derived from the integrated provider tuple through ComputeCandidateRevision and pinned by test.
    // MFG-PLAN-LIST: Manufacturing 1.3 adds the saved-plan list route /uretim/planlar (manufacturing.plans.list,
    // existing manufacturing.plans.read, no sidebar entry). This row and every later normal-host row that carries
    // Manufacturing were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision over main b0b3b744's real
    // providers with this change's Manufacturing 1.3 provider (the pinning tests' own computation); the
    // ManufacturingV12 values are superseded.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // MFG-PLAN-EDIT: Manufacturing 1.4 adds the plan-detail control manufacturing.plans.edit (plans.read + plans.write).
    // This row and every later normal-host row that carries Manufacturing were re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over main 0b6a68cd's providers (ManufacturingV13 -> V14).
    // No 30 / SAT-D12: Sales 1.7 (the force-close control) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-20 / SAT-D27: Sales 1.8 (the six S-01 request/quote screens and their three controls) re-derived this long-lived row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // UI-60 / UI-61: Sales 1.9 (the S-07 dispatch list and S-08 invoice candidates) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // SAT-D24 / SAT-D44 merged over UI-60 / UI-61: Sales 1.10 (the expired-quote approval control beside S-07 / S-08) re-derived
    // this long-lived row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical
    // name suffix is kept.
    // UI-80: Sales 1.11 (the Sales reports screen, API-41 / API-42) re-derived this long-lived row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); the historical name suffix is kept.
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15AndPublishedManufacturingV15 =
        "sha256:Lq_dvxtIwzaJr-QfrHfAMoCK6bBkYYc5LIcA-wMXdZo";

    // LOG-PUBLISH: ... + Logistics 1.1 PUBLISHED (the loading-instruction routes plus shipment/delivery actions,
    // master v3 §27.8): the normal host (C+O+P+S(published)+F(published)+M(published)+L(published)). Computed by
    // the ComputeRevision reproduction and, independently, by ORG (DATA ONLY); pinned by test.
    // Re-measured for Manufacturing 1.2's two plan-detail controls; pinned by the integrated provider test.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // MFG-PLAN-EDIT: re-derived over main 0b6a68cd's providers with Manufacturing 1.4 (ManufacturingV13 -> V14).
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV12 =
        "sha256:15160RxIBP7VxpGM5tdEC7fa-pS_dr8-sNH1acQRPYY";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:81Fyf0AWZg0ZgaXbMoaw77U_GTLsBrtoQOfUDH-jd8g";
    // AT-021 + LOG-HOST: Sales 1.6's floor-approval child is present before Logistics 1.3 joins.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:oMY56y2eYA6rqpGdQfz3TTlu7q90opjJugfZzwL-eWo";

    // PUR-HOST: ... + Purchasing 1.4, with the goods-receipt child control published beside the
    // request list/create/detail/submit and order list/create/detail/approve declarations. Every declaration remains
    // single-company; each child keeps its detail parent's route, context and scope. Derived from the
    // integrated provider tuple through ShellCapabilityRegistry.ComputeCandidateRevision and pinned by test.
    // RE-MEASURED AT THE #478 FORWARD onto main c287128f: #478 carried Logistics 1.0 + Purchasing 1.4
    // (sha256:YNbQJaOz…) and main carried Logistics 1.1 + Purchasing 1.3 (sha256:qLOHlF5W…); the merged host
    // serves Logistics 1.1 + Purchasing 1.4, a third value in neither parent. Both earlier values are SUPERSEDED.
    // Derived from the MERGE TREE's eight real providers by ComputeCandidateRevision (the pinning test's own
    // computation), not chosen from either side. The Accounting and Inventory rows below follow the same rule.
    // RE-MEASURED AT THE #466 FORWARD onto main 55bf0517: #466 carried Product 1.1 with Logistics 1.0 + Purchasing
    // 1.3 and main carried Product 1.0 with Logistics 1.1 + Purchasing 1.4; the merged host serves Product 1.1 +
    // Logistics 1.1 + Purchasing 1.4. The Logistics, Purchasing, Accounting and Inventory rows were derived by the
    // same rule from the merge tree's real providers; the Product 1.1 rows before Logistics are #466's unchanged.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // MFG-PLAN-EDIT: re-derived over main 0b6a68cd's providers with Manufacturing 1.4 (ManufacturingV13 -> V14).
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV12AndPublishedPurchasingV14 =
        "sha256:FH9nrN1OMJ-ni71NME3Txj98icm41IYT3NUbART40iU";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:Z_-hXm4Ro9t8EZ5elBZP78KnlWU2SU8NmlJkOfg0cBQ";
    // AT-021 + PUR-HOST: the same Sales 1.6 tuple continues through Purchasing 1.4.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:BVViiJhL6DRpAVeJ5JKwfDwubByWu3_XXRJAEV3LYOE";

    // ACC-V0b: ... + Accounting 1.0 STAGED (the period list M-07 and its propose screen, the approve and
    // close controls of that list, the journal list M-04 and its detail, the posting queues M-01): the normal
    // host (C+O+P+S(pub)+F(pub)+M(pub)+L(published)+Pu(staged)+Acc(staged)). Computed by the ComputeRevision
    // reproduction, independently re-checked (DATA ONLY); pinned by test.
    // RE-MEASURED for ACC-V0c: six of Accounting's seven declarations become available (the period
    // list and its propose screen, the journal list, the posting queues — and the approve and close
    // CONTROLS, which are `periods with { … }` and therefore inherit the list's availability, so the
    // count is six even though nothing says available: true on their own lines). M-04-DETAIL stays
    // staged: acc01 never opened a journal, so that route has no acceptance to stand on. The earlier
    // value (sha256:oQPU6TLY…) is SUPERSEDED — it describes a host that no longer exists.
    // RE-MEASURED after MFG-ORD (#360) landed: Manufacturing now declares FOUR capabilities, not two, so the
    // earlier value of this row (sha256:kxDfAaAN…) is SUPERSEDED and describes a host that no longer exists.
    // Its earlier independent check is superseded with it — a match against the old value is not evidence.
    //
    // RE-MEASURED AT THE MERGE, and this row is why the merge could not be resolved by choosing a side.
    // Two branches changed this one constant for unrelated reasons: main renamed it OrganizationV10 →
    // V11 and re-derived it (ORG-03 changed Organization's declarations), while this branch kept the
    // name and re-derived it (ACC-V0c published six of Accounting's seven). The merged host carries
    // BOTH, so its revision is a THIRD value that exists in neither parent: sha256:Ea6VIFmw… describes a
    // host with Accounting still staged, sha256:OOlEtnDx… one with Organization still at 1.0, and both
    // are now SUPERSEDED. Taking either side would have compiled and then failed in the registry
    // constructor during the build (the OpenAPI document is generated by starting the host) — loud, but
    // far from its cause: the message names a revision mismatch, not which module's declarations moved.
    // The NAME carries BOTH changes, and getting there took a correction worth recording. Organization
    // becomes V11 from main. Accounting keeps V10 — availability does not bump an owner's contract
    // version, and the provider really still reports "1.0". But that argument is about the VERSION
    // NUMBER and says nothing about the `Published` prefix, which is this file's separate AVAILABILITY
    // axis: `…AndSalesV10` became `…AndPublishedSalesV10` at Sales's flip, Finance and Manufacturing
    // likewise. Logistics gains `Published` at its availability flip; Purchasing carries `Published`
    // because P01 publishes all eight of its 1.3 declarations. Accounting
    // gains `Published` at the flip this row performs. Applying the version rule to the prefix question
    // would have left the name asserting "Accounting staged" about a host serving six live screens.
    // The prefix marks the FLIP, not wholeness: the journal detail is still staged here, which the
    // registration test pins as an exact set rather than a count.
    // Derived from the MERGE TREE's providers, not from either branch, and calibrated on BOTH halves
    // before the value was trusted: all eight of main's Organization 1.1 rows reproduce byte-for-byte
    // with Accounting staged (the old half), and the same ACC-V0c model placed back at Organization 1.0
    // reproduces this branch's own sha256:OOlEtnDx… (the new half, which no accepted constant covered).
    // ACC-V1: Accounting 1.1 adds the published normal-draft create, own-detail and approval routes.
    // ACC-REV-UI phase 1: Accounting 1.3 publishes the M-04 journal detail and M-06 trial balance and declares the
    // staged reversal propose control and approval route. This row and the Inventory row after it were re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over main c1837a44's providers with this change's Accounting 1.3.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // MFG-PLAN-EDIT: re-derived over main 0b6a68cd's providers with Manufacturing 1.4 (ManufacturingV13 -> V14).
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV12PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:FXO3HWwrMUr6_FUEStu6vPlh8Jaid57r5SRDyBE6Poc";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:ogZHB2SN1LdJDjhsVrFBRZtrtVwNlhn9hXvHgWBwD4Y";
    // AT-021 + ACC-V0b: the same Sales 1.6 tuple continues through Accounting 1.3.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:K3AagNIf5Z28WplRw51gW_7Sf1auVcpPa9L0TcuxBpo";

    // R14: Inventory 1.0 publishes one opening-stock workspace after the existing normal tuple.
    // The capability reuses the accepted company-wide permission; publication grants nothing.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV11ProductV10PublishedSalesV11PublishedFinanceV12PublishedManufacturingV12PublishedLogisticsV10PublishedPurchasingV13PublishedAccountingV10AndPublishedInventoryV10 =
        "sha256:F_6PIbW9hd2rjxL51mSza2t_1V1p8ibbjj7PoN2LQUU";

    // ST-01 / S04 allocation: Inventory 1.2 publishes the stock-position read and its physical-allocation
    // child control beside the opening-stock workspace. The control preserves the parent's route/context/scope
    // and adds only the existing write permission; publication grants nothing.
    // R19: Inventory 1.3 adds the label split/merge control (inventory.label-transformation.record) under the stock
    // positions route. Re-derived by ShellCapabilityRegistry.ComputeCandidateRevision over main b3c45bf7's providers
    // with this change's Inventory 1.3 provider.
    // DEC-SAL-003: re-derived the same way over main aaea20d0's providers with Sales 1.2 (SalesV11 -> SalesV12).
    // AT-037: re-derived over main 9ebb9916's providers (Organization 1.3) with Inventory 1.4 (two stock-count
    // controls; InventoryV13 -> V14).
    // MFG-PLAN-EDIT: re-derived over main 0b6a68cd's providers with Manufacturing 1.4 (ManufacturingV13 -> V14).
    // Stock scrap: re-derived over main 4ea83fa4's providers with Inventory 1.5 (two ST-01 scrap controls;
    // InventoryV14 -> V15).
    // Label classification: independently re-derived over 5caae87f's providers with Inventory 1.6 (one ST-01
    // child control; InventoryV15 -> V16). Both derivations first reproduced the reviewed V15 value exactly.
    // AT-021: re-derived with the price-floor control in Sales 1.6 while retaining Inventory 1.6.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV12PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV16 =
        "sha256:NiwMBdtHa3SyUDQJAzI_ZDg8h3WIj7KeF_1piiD2ON8";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV16 =
        "sha256:k_hMHg7I4fVXYCl3RnpA1AG6iYVCmEp29nFswYuN9vw";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV16 =
        "sha256:odPyp9bzgEhmKfm1TE5y2A9YdrWrpabftJv85dQn7OY";
    // ST-01 Product display: Inventory 1.7 requires the existing Product operational-selection read on the route
    // and every child control. Re-derived from the same full normal-host provider tuple; publication grants nothing.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:6jIKHcT_j8TNssKCsREdwCdvObtw5Oltak98wYDyrlo";

    // SY-01/SY-02 (read-only users-and-permissions view): Identity 1.0 joins the normal host with two screens on
    // identity.assignments.read. Only this new full-host row is added; every earlier row keeps its provider set and value.
    // Derived by ShellCapabilityRegistry.ComputeCandidateRevision over main fec92de9's providers plus Identity 1.0.
    // Stock scrap: re-derived over main 4ea83fa4's providers with Inventory 1.5 (InventoryV14 -> V15).
    // Label classification: independently re-derived over 5caae87f's providers with Inventory 1.6, preserving
    // Identity 1.0 and every disposable authority unchanged.
    // AT-021: re-derived with the price-floor control in Sales 1.6 while retaining Inventory 1.6 and Identity 1.0.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV12PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV16AndPublishedIdentityV10 =
        "sha256:PoQhy7tk9sQ6GernEV-AdBlBwNx1nIrBG0CDHJMYOYQ";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV15PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV16AndPublishedIdentityV10 =
        "sha256:pBfEusbEirf3XEsRBzPKYpcv35kt3TAFRZyMv9v2mY8";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV16AndPublishedIdentityV10 =
        "sha256:vDQf2otcUHTdIPiUgtAVmPDZo7LJUXMvIsrJeIZCGec";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV16PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:kQWb6_AwhtDuHVnUCrx9ZOpvBlN0rJ7NlD8RqtB7038";

    // AT-018 / AT-021: final normal host adds PRODUCT-PRICE-LISTS 1.0 and Sales 1.6 beside Inventory 1.6.
    internal const string FullNormalHostWithProductPriceListsAndSalesFloorApproval =
        "sha256:pApB0lTOmnsZu6O0W1ZRqwmNC2neEZzSLVQ5pl94fgc";

    // No 30 / SAT-D12: Sales 1.7 adds the force-close control of the S-04 detail (read + sales.orders.force-close). The six
    // live rows carrying PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test
    // "Actual:") over main 5b3e45d's providers with this change's Sales 1.7 (SalesV16 -> SalesV17). The SalesV16 rows above
    // keep their names and values: they describe provider sets no host composes any more. The three long-lived rows with the
    // historical "...SalesV15..." suffix (Sales alone, + Finance, + Manufacturing) were re-derived in place, as FI04 did.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV17PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:aJr-gWrW6kba25g1qGh3-lHbvI8h5tYR4dyGKpx7ado";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV17PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:6uQzl7vPUAQEid66KBsfdt838oIv9mN-cKxN_r6T-9c";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV17PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:XiRN-0uuMAb8LcjNv9IJQZOBvWinV-CJy-RDrqOqeHY";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV17PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:ul3jolejRHCGzu0HKdmwsrzSFHGSQXe-C1mfT061Oys";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV17PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:kYA5IjqNhDPoB_c_z9iMqN3iX2MEop2tLXvO7z5b3z0";
    internal const string FullNormalHostWithProductPriceListsAndSalesForceClose =
        "sha256:QpaMA_hmSE39kC1U1WxcTJn6PhFdUbAa5id6OalruyE";

    // UI-20 / SAT-D27: Sales 1.8 publishes the six S-01 request/quote screens with the request decision, quote write and quote
    // conversion controls. The six live rows carrying PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision
    // (drift-test "Actual:") over main 861e5238's providers with this change's Sales 1.8 (SalesV17 -> SalesV18). The SalesV17
    // rows above keep their names and values: they describe provider sets no host composes any more. The three long-lived
    // "...SalesV15..." rows were re-derived in place, as No 30 did.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV18PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:UJZwCSJxd-VkAqyoA73e4a-7-KVoot79Q_Dsr4gXnEQ";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV18PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:AjdQNRK0JnYwJQ7LuOD6J0_XiUSGn0tXWJ9ua2Yf9Xg";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV18PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:GyFUw8Vrf4pCcKSlGsreElOmpTejlX_DjDlrBDhp8gE";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV18PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:_ji_upgapDKGx5uFdbB_HeywPtEGNFOcOXsDrcmQAv4";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV18PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:v0ELCjc-Nohvay-axqDxXrzOmBOkoTwHSnPjElKIRCk";
    internal const string FullNormalHostWithProductPriceListsAndSalesPool =
        "sha256:XHaEBdDtqTscK_cY9_67ok-KgR2eGs_ukDxm3GTnb20";

    // UI-60 / UI-61 (plan §3.3 API-30 / API-31): Sales 1.9 publishes the S-07 dispatch list and the S-08 invoice candidates. The
    // six live rows carrying PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test
    // "Actual:") over main 517bfc57's providers with this change's Sales 1.9 (SalesV18 -> SalesV19). The SalesV18 rows above keep
    // their names and values: they describe provider sets no host composes any more. The three long-lived "...SalesV15..." rows
    // were re-derived in place, as UI-20 did.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV19PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:Zjn_vFaCFh30exzd174LXiOVy0m3HpZFPueYfprLnqM";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV19PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:70PW7NPIWU9Hhqt9nThcl5PFhWSW1pH5REyD_HmL4v0";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV19PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:XkAIO4OzwhVyJNV9fyWu2e0f0iXr7uSfF8CQ7w8fTWM";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV19PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:giUwLJsZciXOMy2LmTcbYcc8ir5-21-giUFV4aZOp10";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV19PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:SSqaxGHhk6E44Li2L54i7RyhfK17ERsay3drD_Q11mg";
    internal const string FullNormalHostWithProductPriceListsAndSalesDispatch =
        "sha256:aMOFdc7jJguD5s39zLtbijSUh8sj2OmpvL_CZxaYIP8";
    // SAT-D61…D70 (merged over #849 Sales 1.10): the full normal host with the Settings 1.0 provider (the discount limit
    // screen) as its last module, derived by ShellCapabilityRegistry.ComputeCandidateRevision over the real providers.
    // Every earlier row keeps its name and value: no host composes those sets any more once Settings joins.
    internal const string FullNormalHostWithProductPriceListsSalesQuoteExpiryApprovalAndSettingsV10 =
        "sha256:h2kW12R83z17--xEbOIzI3un0g_z6T9MmkLC9J3WiBU";
    // MOD-03 (SAT-D83): the same full normal host with Settings 1.1 (the tax master screen beside the discount limit screen),
    // derived by ShellCapabilityRegistry.ComputeCandidateRevision over the real providers (drift-test "Actual:"). The 1.0 row
    // above keeps its name and value; no host composes it any more.
    internal const string FullNormalHostWithProductPriceListsSalesQuoteExpiryApprovalAndSettingsV11 =
        "sha256:8-BkJ1YMFENn9LSV-IsMi0aDQ_X5UnqU_E_I9ixpQPU";

    // SAT-D24 / SAT-D44 merged over UI-60 / UI-61: Sales 1.10 adds the expired-quote conversion approval control of the quote
    // detail beside the S-07 / S-08 screens. The six live rows carrying PublishedSales were re-derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:") over main be7fce86's providers with this change's
    // Sales 1.10 (SalesV19 -> SalesV20). The SalesV19 rows above keep their names and values: they describe provider sets no host
    // composes any more. The three long-lived "...SalesV15..." rows were re-derived in place.
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV20PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:KmUk_lCiopaX7DMHDcpYObA_cqRblD8oPHYmetBPmE8";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV20PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:DPqxHgGluN4s6wbXqSmE56ue9sQRH3MdTPXqLznyfws";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV20PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:F8SB9NVOqQKOW91W3EaSWpl36JO-UbHSoGdTx0BB090";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV20PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:cKJV9l-KebLnsFzOaxXtr1zz9Dyo9wURIM9BWdNOu2c";
    internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV20PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:uEBaocMLwdKyVapfH9wnBu5dY9_nL9oft5jvouDqiKg";
    internal const string FullNormalHostWithProductPriceListsAndSalesQuoteExpiryApproval =
        "sha256:iV9yyfVzb9_f8rToJkaPVkYkgbF939T-TUhlY5xfegI";

    // NOTE (SAT-D238, EK48): Sales 1.20 drops sales.orders.price.read from the S-09 invoice list (sales.invoices.list now on
    // sales.invoices.read alone; the list read withholds the amounts). No new name, no grant, no control. The ten live rows carrying
    // Sales were re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // NOTE (UI-63): Sales 1.19 adds the S-09 invoice list screen (sales.invoices.list -> /satis/faturalar, on the existing
    // sales.invoices.read + sales.orders.price.read; no new name, no grant, no control). The ten live rows carrying Sales were
    // re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // NOTE (UI-63 merged over #958 Finance B-05): the nine live rows carrying both Sales 1.19 and Finance were re-derived IN PLACE
    // by ShellCapabilityRegistry.ComputeCandidateRevision over the merged providers (drift-test "Actual:").
    // NOTE (UI-63 merged over #961 UI-K02 Identity 1.1): the three live rows carrying both Sales 1.19 and Identity 1.1 were
    // re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision over the merged providers (drift-test "Actual:").
    // NOTE (SAT-D32): Sales 1.13 adds the user-closure control of the S-04 detail (sales.orders.close). The ten live rows that
    // compose the Sales provider were re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision over the real
    // providers (each drift test's "Actual:"); names stay historical.
    // NOTE (A1-3, plan API-10/UI-05; No.161 §2): Purchasing 1.7 adds the order remainder cancellation control
    // (purchasing.orders.cancel, a child of the P-03 order detail). The same six live Purchasing rows were re-derived IN PLACE
    // again by ShellCapabilityRegistry.ComputeCandidateRevision over the real providers (drift-test "Actual:"); names stay historical.
    // NOTE (A1-1b, plan API-01b; ALS-D46): Purchasing 1.6 adds the request withdrawal control (purchasing.requests.withdraw, a
    // child of the P-01 request detail). The same six live Purchasing rows were re-derived IN PLACE again by
    // ShellCapabilityRegistry.ComputeCandidateRevision over the real providers (drift-test "Actual:"); names stay historical.
    // NOTE (A1-1, plan API-01): Purchasing 1.5 adds the request decision control (purchasing.requests.approve, a child of the
    // P-01 request detail). Every live row whose provider set holds Purchasing — the six rows from "...PublishedPurchasingV14"
    // through FullNormalHostWithProductPriceListsSalesReportsAndSettingsV11 — was re-derived IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision over the real providers; their "PurchasingV14" names are historical.
    // NOTE (API-04 merged over UI-80): the live "...SalesV15..." / "...SalesV21..." names below are historical; their values carry
    // Sales 1.12 (the 1.11 reports screen + the header-revision control).
    // UI-80 (plan §3.4 API-41 / API-42): Sales 1.11 publishes the Sales reports screen beside S-07 / S-08 and the expired-quote
    // approval. The live rows carrying PublishedSales were re-derived by ShellCapabilityRegistry.ComputeCandidateRevision
    // (drift-test "Actual:") over main 4a87b8fc's providers with this change's Sales 1.11 (SalesV20 -> SalesV21). The SalesV20 rows
    // above keep their names and values: they describe provider sets no host composes any more. The three long-lived
    // "...SalesV15..." rows were re-derived in place.
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15AndPublishedLogisticsV13 =
        "sha256:zhZTCrnlxzPb9D8ns2uUfIkV4NJaaYHgXubf1acoIWw";
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14 =
        "sha256:JWjPd5gabiHBlsSJu-bx9qhgFtsy3pcbq4jbAVSEOu8";
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14AndPublishedAccountingV13 =
        "sha256:AKmtPSNPd6KhXQmieobru63FOyGeXigsfTK4NxrGxBI";
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13AndPublishedInventoryV17 =
        "sha256:fWDHjRevrrDZ4MWxOKiL9Tpiy8Z4IJ47Cvg7HaOngGA";
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // NOTE (UI-K02, KLN-D2): Identity 1.1 adds the read-only audit log screen (identity.audit.list, SY-07, on
    // identity.audit.read); this live row was re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision
    // (drift-test "Actual:"); its "IdentityV10" / historical name stays.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13PublishedPurchasingV14PublishedAccountingV13PublishedInventoryV17AndPublishedIdentityV10 =
        "sha256:JoPAWN8QlnqXotL5zdwwYF7XxJ28kOu4TQ7ZZ2VZHS8";
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; this row re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision.
    // NOTE (UI-K02, KLN-D2): Identity 1.1 adds the read-only audit log screen (identity.audit.list, SY-07, on
    // identity.audit.read); this live row was re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision
    // (drift-test "Actual:"); its "IdentityV10" / historical name stays.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string FullNormalHostWithProductPriceListsAndSalesReports =
        "sha256:h2_wCToPlLWSDnLQVUU_Z0wf5OiFoAKtte87q2OPeGs";
    internal const string FullNormalHostWithProductPriceListsSalesReportsAndSettingsV10 =
        "sha256:CosLQ4Vlzw2OXN6VA89loeIwQJUX0gJR2KITZaVuNMs";
    // Merged over MOD-03 (#866, Settings 1.1): the full normal host with Sales 1.11 and the Settings 1.1 provider, derived by
    // ShellCapabilityRegistry.ComputeCandidateRevision over the real providers (drift-test "Actual:"). The V10 row above keeps its
    // name and value; no host composes it any more.
    // API-04 merged over UI-80: Sales 1.12 (the header-revision control of the S-04 detail beside the 1.11 reports screen)
    // re-derived this live row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D30: Sales 1.14 (the over-delivery approval control of the S-04 detail, beside 1.13 user closure) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-33 PR2: Sales 1.15 (sales.invoices.approve registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
        // API-35 PR3: Sales 1.16 (sales.invoices.match registered, ungranted) re-derived this row IN PLACE by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // SAT-D17/SAT-D168: Sales 1.17 (sales.orders.lines.close registered, ungranted; the line-closure control of the S-04 detail) re-derived this row
    // IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // TAKIP-URT-02: Manufacturing 1.6 adds manufacturing.plans.cancel; rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // NOTE (UI-K02, KLN-D2): Identity 1.1 adds the read-only audit log screen (identity.audit.list, SY-07, on
    // identity.audit.read); this live row was re-derived IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision
    // (drift-test "Actual:"); its "IdentityV10" / historical name stays.
    // SAT-D250 / SAT-D266 (merged after SAT-D238): Sales 1.21 (sales.orders.margin.read registered, ungranted; manifest v26) re-derived every live row carrying Sales IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S-2 API-11 (merged after SAT-D250 1.21): Sales 1.22 (the source-plan control of the S-04 detail; sales.orders.source-plan.write registered, ungranted; manifest v27) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // S5 API-34 (merged after S-2 API-11 1.22): Sales 1.23 (sales.invoices.export registered, ungranted, no screen control; manifest v28) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // API-07 (SAT-D153–SAT-D162, merged after S5 API-34 1.23): Sales 1.24 (the risk exception request and decision controls of the S-04 detail; sales.orders.risk-exception.request / .approve registered, ungranted; manifest v29) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:").
    // UI-70b / API-40 (SAT-D288–SAT-D294, merged after API-07 1.24): Sales 1.25 (the S-10 customer return screens list/create/detail and the submit/approve/finalize controls; sales.returns.read / .write / .approve / .finalize registered, ungranted; manifest v30) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // API-23 (FNS payment reversal, maker-checker): Finance 1.8 (the reverse.propose / reverse.approve controls of the F-02 payment detail; finance.manual-bank-payment.reverse.propose / .approve registered, ungranted) re-derived this row IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 (GOV-D9) integration: Organization 1.4 (B-15 work-centre calendar edit control), Finance 1.9 (FNS-D25 expense
    // payment workspace and controls) and Settings 1.2 (F-025 exchange rate screen and controls); rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 2 trial integration: Finance 1.11, Manufacturing 1.8, Purchasing 1.8, Accounting 1.4, Settings 1.3
    // and Organization 1.5 provider bumps combined; rows re-derived in place by
    // ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 3 integration: Finance 1.12, Manufacturing 1.9 and Settings 1.4 (KIM-F1) provider bumps combined;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // Tren-1 wave 5 integration: Settings 1.6 provider bump and the merged team branches' provider/permission changes;
    // rows re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
// W1-A: Settings 1.19 re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
// WP-A1: Settings 1.20 re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
// WP-A5: Settings 1.21 (AI management screen implemented + event list control) re-derived in place likewise.
// WP12 (FNS-D13/D113): Finance 1.18 (the bank statement workspace and its import/match controls) re-derived every live
// row carrying Finance IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
// WP12 (FNS-D121): Counterparty 1.6 (the C-03 IBAN read/manage controls) re-derived every live row carrying Counterparty,
// including the two disposable C-01 envelopes (their contract version follows the owner; the IBAN controls stay closed there),
// IN PLACE by ShellCapabilityRegistry.ComputeCandidateRevision (drift-test "Actual:"); names stay historical.
    // P2-f1b (FNS-D134): Finance 1.34 adds the given-instrument list route (finance.given-instrument.read, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-18 (API-30): Finance 1.35 adds the cash account master route and its three proposal controls (existing finance.cash-account.read / .propose / .passivation.propose / .reactivation.propose, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // H-2 (FNS-D204): Finance 1.36 adds the treasury desk route (existing finance.treasury-balance.read, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // E-35 (FNS-D210, FNS-D214): Finance 1.37 adds the cash receipt Onaylarım purpose (finance.cash-receipt.work-decision, finance.manual-receipt.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // FNS-D208/D210: Finance 1.38 adds the recorded expense payment Onaylarım purpose (finance.recorded-expense-payment.work-decision, finance.expense-payment.approve, registered, ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.39 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR1: Finance 1.38 publishes its nine staged declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR2: Purchasing 1.28 publishes its seven incoming invoice declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR3: Accounting 1.24 publishes its ten stock cost routes (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR4: Logistics 1.18 publishes its subcontract delivery and plan excess declarations and Manufacturing 1.16 the order reopen control (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR5: Accounting 1.25 publishes its account plan, fiscal classification, posting mapping, source voucher and journal reversal declarations (ids, routes, permissions unchanged; ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    // IP-27 PR6: Settings 1.23 publishes its staged screens with separate document template prepare/publish pages and Counterparty 1.12 the account link workspace (ungranted); row re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
internal const string FullNormalHostWithProductPriceListsSalesReportsAndSettingsV11 =
        "sha256:KhjtCDtsWj33NXaerI1sfJXyiNhEknVXWbLQSZjvcjY"; // WP15: Settings 1.22, re-derived in place.

    // IP-27 PR6: Counterparty 1.12 publishes the account link workspace (the C01 envelopes read the owner contract version); re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string CounterpartyV15PublishedListCreateAndDetail =
        "sha256:W6gegZ_Ud5ha87K_in5zgdUlViVocOjrh6GBUPdiTg8";

    // IP-27 PR6: Counterparty 1.12 publishes the account link workspace (the C01 envelopes read the owner contract version); re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string C01DisposableListOnlyV1 =
        "sha256:rkhM9NzN9-5TgyCXNx02GvLA-I4O7w6wFiieHzuUxag";

    // The disposable "cari-list-detail" profile (BROWSER-CI stage 2, C-03): Counterparty 1.5 with
    // list (as C-01) and detail available. Computed by reproducing ComputeRevision (which yields the
    // three accepted constants exactly) and pinned by a test against ComputeCandidateRevision.
    // IP-27 PR6: Counterparty 1.12 publishes the account link workspace (the C01 envelopes read the owner contract version); re-derived in place by ShellCapabilityRegistry.ComputeCandidateRevision.
    internal const string C01DisposableCariListDetailV1 =
        "sha256:PmGmsp7XWiCeHkgmjMLOh70p3eCdONOPy-3_auc4P8E";

    // The disposable "logistics-instructions" profile (log-staged, LOG-4b, sha256:G6ic5Cbh...) is
    // retired: Logistics is published on the normal host and l04 runs there.

    // The disposable "manufacturing-order-detail" profile (mfg-staged, MFG-UI D4 #323, sha256:eZi6K5tQ…) is
    // retired: Manufacturing is published on the normal host (MFG-UI-F) and the mfg suite runs there.

    // The disposable "finance-bank-accounts-and-drafts" profile (fin-staged, FIN-UI-1b #332,
    // sha256:EsjgjVRX…) is retired: Finance is published on the normal host (FIN-UI-1c) and fin01 runs there.

    // The disposable "accounting-periods-and-journals" profile (acc-staged, ACC-V0b, sha256:meLXKsKx…) is
    // retired: Accounting is published on the normal host (ACC-V0c) and acc01 runs there. Note what the
    // two hosts do NOT share — the envelope opened all SEVEN declarations, while the normal host publishes
    // six and leaves the journal detail staged, so this value was never the published host's and could not
    // have been reused for it.
}
