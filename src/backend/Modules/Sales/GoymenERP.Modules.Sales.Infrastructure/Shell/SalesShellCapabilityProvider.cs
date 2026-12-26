using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Modules.Sales.Infrastructure.Shell;

/// <summary>
/// Publishes the three Sales draft screens of #260 (S-02 list, S-03 create, S-04 detail) — and, since shell contract 1.8,
/// the six S-01 request / quote pool screens of UI-20 with their controls, and since 1.9 the S-07 dispatch list and the S-08
/// invoice candidates (UI-60 / UI-61), since 1.11 the UI-80 Sales reports screen, since 1.12 the header-revision control
/// of the detail (API-04), since 1.13 the user-closure control of the detail (SAT-D32) and since 1.14 the over-delivery approval
/// control of the detail (SAT-D30), since 1.19 the UI-63 / S-09 sales invoice list (since 1.20 on the invoice read alone, SAT-D238)
/// and since 1.22 the source-plan control of the detail (S-2 API-11, SAT-D179 / SAT-D251–D255) — to the
/// shell. PUBLISHED (S03-c): every declaration is <c>ImplementationAvailable: true</c> since the
/// draft API (#321) landed; the registry never publishes a staged declaration, so the browser suite
/// <c>s03</c> is the acceptance of this flip, not its precondition (the Product #316 precedent; the
/// Sales documents carry no activation envelope rule). A declaration grants nothing: the screens open
/// only for an actor holding the permission, and the grant is a human gate. Company permissions,
/// the Counterparty way: the list and the detail share
/// <see cref="SalesPermissionManifestV1.DraftsRead"/>, the create screen needs
/// <see cref="SalesPermissionManifestV1.DraftsCreate"/>; selecting a product on it still needs the
/// Product owner's narrow selection read, measured by that owner. The ids and routes are the
/// frontend lane's (<c>src/sales/capabilities.ts</c>); a contract test pins them to that file.
/// The central registry requires registered names, so the host registers this provider only after
/// the central catalogue knows them, together with its own accepted revision (one module = one row
/// in the optional providers and one normal-host authority).
/// <para>1.21 (SAT-D250 / SAT-D266, S-05 marj; merged after the SAT-D238 1.20): registers <see cref="SalesPermissionManifestV1.OrdersMarginRead"/>
/// (manifest v26) — a disclosure name read by the line-pricing endpoint; no new screen, route or control.</para>
/// <para>1.22 (S-2 API-11, SAT-D179 / SAT-D251–D255; merged after the SAT-D250 1.21): adds the source-plan control of the detail
/// (<see cref="SourcePlanWriteCapabilityId"/>) and registers <see cref="SalesPermissionManifestV1.OrdersSourcePlanWrite"/> (manifest v27).</para>
/// <para>1.23 (S5 API-34, SAT-D236 / SAT-D244 / SAT-D248; merged after the S-2 API-11 1.22): registers
/// <see cref="SalesPermissionManifestV1.InvoicesExport"/> (manifest v28) — read by the invoice export endpoint; no new screen, route or
/// control (a screen control is the frontend lane's later slice).</para>
/// <para>1.24 (API-07, SAT-D153–SAT-D162 / EK21; merged after the S5 API-34 1.23): adds the two risk exception controls of the
/// detail (<see cref="RiskExceptionRequestCapabilityId"/>, <see cref="RiskExceptionApproveCapabilityId"/>) and registers
/// <see cref="SalesPermissionManifestV1.OrdersRiskExceptionRequest"/> and <see cref="SalesPermissionManifestV1.OrdersRiskExceptionApprove"/>
/// (manifest v29). The request API itself does not need the draft read (SAT-D162); the detail control does, because it lives on
/// the detail screen.</para>
/// <para>1.25 (API-40 / UI-70b, SAT-D288–SAT-D294 / EK57–EK58; merged after the API-07 1.24): adds the three customer return screens
/// (<see cref="CustomerReturnListCapabilityId"/>, <see cref="CustomerReturnCreateCapabilityId"/>,
/// <see cref="CustomerReturnDetailCapabilityId"/>) and three controls of the return detail (submission, approval, finalisation), and
/// registers <see cref="SalesPermissionManifestV1.ReturnsRead"/>, <see cref="SalesPermissionManifestV1.ReturnsWrite"/>,
/// <see cref="SalesPermissionManifestV1.ReturnsApprove"/> and <see cref="SalesPermissionManifestV1.ReturnsFinalize"/> (manifest v30).
/// Every API-40 read and command answers amounts, so every screen and control also needs
/// <see cref="SalesPermissionManifestV1.OrdersPriceRead"/>: a screen that opens never meets a 403 from its own read.</para>
/// <para>1.26 (SAT-SC34, Q3): standalone official cancellation recording on existing invoice finalize authority only; no price/read grant.</para>
/// <para>1.27 (API-33 / API-36, UI-64; SAT-D202, SAT-D204, SAT-D230, SAT-D249): publishes the four invoice CONTROLS of the S-09 invoice
/// list that the screens already render fail-closed: preparing / submitting / cancelling a draft (<see cref="InvoiceWriteCapabilityId"/>),
/// approving / rejecting it (<see cref="InvoiceApproveCapabilityId"/>), matching the official invoice
/// (<see cref="InvoiceMatchCapabilityId"/>) and finalizing / re-sending it to Finance (<see cref="InvoiceFinalizeCapabilityId"/>). Each
/// control needs the invoice read, the price read (every invoice command measures it and answers amounts) and its own existing name.
/// No new name is registered, nothing is granted and no name becomes Critical (SAT-D249: finalize is a normal permission).</para>
/// <para>1.28 (WP8): two purpose decision routes use only the native command permissions; no browse permission or grant is added.</para>
/// <para>1.29 (WP8): the subcontract invoice purpose preserves its native approval and price-read co-permission.</para>
/// <para>1.39 (AG-079 / AG-108 / AG-109, SAT-D28, SAT-D524, K-04; R6): publishes the S-11 sales contract screen
/// (<see cref="ContractListCapabilityId"/>, the contract read alone: without the price read the amounts come withheld, SAT-D361)
/// with three CONTROLS — recording a contract and its bağlantı (<see cref="ContractCreateCapabilityId"/>, the read plus the contract
/// write), the discount decision (<see cref="ContractDiscountApproveCapabilityId"/>) and the bağlantı increase decision
/// (<see cref="ContractIncreaseApproveCapabilityId"/>, the registered name nobody holds yet) — and the shipment request CONTROL of
/// the S-04 detail (<see cref="ShipmentRequestsCapabilityId"/>, the order read alone; requesting stays on the delivery-schedule
/// control). No new name is registered, nothing is granted and no name becomes Critical.</para>
/// </summary>
public sealed class SalesShellCapabilityProvider : IShellCapabilityProvider
{
    public const string OwnerId = "SALES";
    // 1.37: the contract discount purpose uses its existing approval only; optional prices remain owner-controlled.
    // 1.39: the S-11 contract screen with its three controls and the S-04 shipment request control (no new name, no grant).
    public const string OwnerContractVersion = "1.39";
    public const string ContractDiscountWorkDecisionCapabilityId = "sales.contract-discount.work-decision";
    public const string RiskExceptionWorkDecisionCapabilityId = "sales.risk-exception.work-decision";
    public const string CustomerReturnWorkDecisionCapabilityId = "sales.customer-return.work-decision";
    public const string RemainderChangeWorkDecisionCapabilityId = "sales.remainder-change.work-decision";
    public const string OverDeliveryRequestWorkDecisionCapabilityId = "sales.over-delivery-request.work-decision";
    public const string DiscountWorkDecisionCapabilityId = "sales.discount-exception.work-decision";
    public const string PriceFloorWorkDecisionCapabilityId = "sales.price-floor-exception.work-decision";
    public const string QuoteConversionWorkDecisionCapabilityId = "sales.quote-conversion-request.work-decision";
    public const string RequestWorkDecisionCapabilityId = "sales.request.work-decision";
    public const string OrderWorkDecisionCapabilityId = "sales.order-draft.work-decision";
    public const string SubcontractInvoiceWorkDecisionCapabilityId = "sales.subcontract-invoice.work-decision";
    public const string InvoiceWorkDecisionCapabilityId = "sales.invoice.work-decision";

    public const string ListCapabilityId = "sales.drafts.list";
    public const string ListRouteId = "sales.drafts.list";
    public const string ListRoutePath = "/satis/siparisler";
    public const string ListScreenId = "S-02";
    public const string CreateCapabilityId = "sales.drafts.create";
    public const string CreateRouteId = "sales.drafts.create";
    public const string CreateRoutePath = "/satis/siparisler/yeni";
    public const string CreateScreenId = "S-03";
    public const string DetailCapabilityId = "sales.drafts.detail";
    public const string DetailRouteId = "sales.drafts.detail";
    public const string DetailRoutePath = "/satis/siparisler/:draftId";
    public const string DetailScreenId = "S-04";

    /// <summary>
    /// SALES-A1: the approve / reject control on the S-04 detail (the Finance bank-account approval
    /// pattern): the detail's route and access plus <see cref="SalesPermissionManifestV1.OrdersApprove"/>.
    /// A control, not a route (<c>ParentCapabilityId</c> = the detail). The submit button needs no
    /// control of its own: it follows the create capability the shell already publishes.
    /// </summary>
    public const string ApproveCapabilityId = "sales.orders.approve";

    /// <summary>K3: the separate commercial-revision control on S-04; create and approve never confer it.</summary>
    public const string PriceWriteCapabilityId = "sales.orders.price.write";

    /// <summary>AT-021: reasoned below-floor approval control; price write and order approval never confer it.</summary>
    public const string PriceFloorExceptionApproveCapabilityId = "sales.orders.price-floor-exception.approve";

    /// <summary>DEC-SAL-003: the delivery-schedule update CONTROL of the S-04 detail (read + the schedule-write name).</summary>
    public const string DeliveryScheduleWriteCapabilityId = "sales.orders.delivery-schedule.write";

    /// <summary>
    /// DEC-SAL-005: the cancel CONTROL of the S-04 detail (read + the cancel name) — the impact preview and the cancellation of
    /// an approved order. Create, approve, price and schedule never confer it (shell contract 1.3).
    /// </summary>
    public const string CancelCapabilityId = "sales.orders.cancel";

    /// <summary>
    /// DEC-SAL-002: the quantity-revision CONTROL of the S-04 detail (read + the quantity-write name). Create, approve, price,
    /// schedule and cancel never confer it (shell contract 1.4).
    /// </summary>
    public const string QuantityWriteCapabilityId = "sales.orders.quantity.write";

    /// <summary>
    /// API-04 (DEC-SAL-002, DEC-SAL-008): the header-revision CONTROL of the S-04 detail (read + the header-write name) —
    /// customer account, currency, due terms, sales owner and delivery references. Create, approve, price, quantity, schedule
    /// and cancel never confer it (shell contract 1.12; merged after #865's 1.11 reports screen).
    /// </summary>
    public const string HeaderWriteCapabilityId = "sales.orders.header.write";

    /// <summary>Q9: records customer acceptance of the current approved revision; a child control of S-04.</summary>
    public const string CustomerAcceptanceRecordCapabilityId = "sales.orders.customer-acceptance.record";

    /// <summary>
    /// No 30 / SAT-D12: the force-close CONTROL of the S-04 detail (read + the force-close name) — the impact preview and the
    /// force-closure of an approved order. Create, approve, price, schedule, quantity and cancel never confer it (shell contract 1.7).
    /// </summary>
    public const string ForceCloseCapabilityId = "sales.orders.force-close";

    /// <summary>
    /// SAT-D32 / SAT-D168: the user-closure CONTROL of the S-04 detail (read + the close name) — "Siparişi kapat" for a
    /// "kapanmaya hazır" order. Create, approve, cancel and force-close never confer it (shell contract 1.13).
    /// </summary>
    public const string CloseCapabilityId = "sales.orders.close";

    /// <summary>
    /// SAT-D30 / SAT-D168: the over-delivery approval CONTROL of the S-04 detail (read + the over-delivery approval name) — the
    /// approval of a line's approval-band over-delivery at its shipped total. No other Sales name confers it (shell contract 1.14).
    /// </summary>
    public const string OverDeliveryApproveCapabilityId = "sales.orders.over-delivery.approve";

    /// <summary>
    /// SAT-D17 / SAT-D168: the line-closure CONTROL of the S-04 detail (read + the line-close name) — closing one order line with
    /// a shortfall. No other Sales name confers it (shell contract 1.18).
    /// </summary>
    public const string LineCloseCapabilityId = "sales.orders.lines.close";

    /// <summary>
    /// S-2 API-11 / SAT-D179 / SAT-D251–D255: the source-plan CONTROL of the S-04 detail (read + the source-plan write name) —
    /// saving the non-stock parts of a line's source plan. The plan READ is the detail's own draft read. No other Sales name
    /// confers it (shell contract 1.22).
    /// </summary>
    public const string SourcePlanWriteCapabilityId = "sales.orders.source-plan.write";

    /// <summary>
    /// API-07 / SAT-D159: the risk exception request CONTROL of the S-04 detail (read + the request name) — asking for a
    /// single-shipment exception. No other Sales name confers it (shell contract 1.24).
    /// </summary>
    public const string RiskExceptionRequestCapabilityId = "sales.orders.risk-exception.request";

    /// <summary>
    /// API-07 / SAT-D153: the risk exception decision CONTROL of the S-04 detail (read + the approve name) — approving or
    /// rejecting another user's request. No other Sales name confers it (shell contract 1.24).
    /// </summary>
    public const string RiskExceptionApproveCapabilityId = "sales.orders.risk-exception.approve";

    /// <summary>
    /// API-40 / UI-70b "Müşteri iade faturaları" (shell contract 1.25; SAT-D288–SAT-D294): the recorded customer return invoices —
    /// list, create, detail — each its own grant, and three controls of the detail: the submission (the read plus
    /// <see cref="SalesPermissionManifestV1.ReturnsWrite"/>), the approval (<see cref="SalesPermissionManifestV1.ReturnsApprove"/>;
    /// the service still refuses the preparer and the submitter, SAT-D290 (3)) and the finalisation
    /// (<see cref="SalesPermissionManifestV1.ReturnsFinalize"/>). Each also needs <see cref="SalesPermissionManifestV1.OrdersPriceRead"/>
    /// because the answer carries amounts. No order or invoice name confers any of them; no grant is made (human gate).
    /// </summary>
    public const string CustomerReturnListCapabilityId = "sales.customer-returns.list";
    public const string CustomerReturnListRouteId = "sales.customer-returns.list";
    public const string CustomerReturnListRoutePath = "/satis/iadeler";
    public const string CustomerReturnListScreenId = "S-10";
    public const string CustomerReturnCreateCapabilityId = "sales.customer-returns.create";
    public const string CustomerReturnCreateRouteId = "sales.customer-returns.create";
    public const string CustomerReturnCreateRoutePath = "/satis/iadeler/yeni";
    public const string CustomerReturnCreateScreenId = "S-10-NEW";
    public const string CustomerReturnDetailCapabilityId = "sales.customer-returns.detail";
    public const string CustomerReturnDetailRouteId = "sales.customer-returns.detail";
    public const string CustomerReturnDetailRoutePath = "/satis/iadeler/:returnId";
    public const string CustomerReturnDetailScreenId = "S-10-DETAIL";
    public const string CustomerReturnSubmitCapabilityId = "sales.customer-returns.submit";
    public const string CustomerReturnApproveCapabilityId = "sales.customer-returns.approve";
    public const string CustomerReturnFinalizeCapabilityId = "sales.customer-returns.finalize";

    /// <summary>
    /// AG-079 / AG-108 / SAT-D28 / SAT-D524 (shell contract 1.39): the S-11 "Satış bağlantıları" screen — the contracts of the
    /// company with their bağlantı — on <see cref="SalesPermissionManifestV1.ContractsRead"/> alone (the read withholds the amounts
    /// without the price read, SAT-D361), and three controls of it: recording a contract, its bağlantı and a product determination
    /// (the read plus <see cref="SalesPermissionManifestV1.ContractsWrite"/>; the increase proposal is the same write), the discount
    /// decision (the read plus <see cref="SalesPermissionManifestV1.ContractsDiscountApprove"/>) and the bağlantı increase decision
    /// (the read plus <see cref="SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove"/>). The service still refuses the
    /// creator's and the proposer's own decision. Single company: every write is recorded in one company.
    /// </summary>
    public const string ContractListCapabilityId = "sales.contracts.list";
    public const string ContractListRouteId = "sales.contracts.list";
    public const string ContractListRoutePath = "/satis/baglantilar";
    public const string ContractListScreenId = "S-11";
    public const string ContractCreateCapabilityId = "sales.contracts.create";
    public const string ContractDiscountApproveCapabilityId = "sales.contracts.discount-approve";
    public const string ContractIncreaseApproveCapabilityId = "sales.contracts.commitment.increase-approve";

    /// <summary>
    /// AG-109 / DEC-SAL-003 (shell contract 1.39): the shipment request CONTROL of the S-04 detail on the order read alone — the
    /// versioned requests of an approved order's lines. Requesting, revising and withdrawing stay on
    /// <see cref="DeliveryScheduleWriteCapabilityId"/>; a request never moves stock.
    /// </summary>
    public const string ShipmentRequestsCapabilityId = "sales.orders.shipment-requests";

    /// <summary>
    /// UI-20 / S-01 "Satış Talebi / Teklif Havuzu" (shell contract 1.8): the sales request screens — list, create, detail —
    /// and the single-approver decision control of the detail (SAT-D22). Each screen is its own grant, the Sales draft way:
    /// the list and the detail need <see cref="SalesPermissionManifestV1.RequestsRead"/>, the create screen
    /// <see cref="SalesPermissionManifestV1.RequestsWrite"/>, the decision the read plus
    /// <see cref="SalesPermissionManifestV1.RequestsApprove"/>. No draft or order name confers any of them.
    /// </summary>
    public const string RequestListCapabilityId = "sales.requests.list";
    public const string RequestListRouteId = "sales.requests.list";
    public const string RequestListRoutePath = "/satis/talepler";
    public const string RequestListScreenId = "S-01";
    public const string RequestCreateCapabilityId = "sales.requests.create";
    public const string RequestCreateRouteId = "sales.requests.create";
    public const string RequestCreateRoutePath = "/satis/talepler/yeni";
    public const string RequestCreateScreenId = "S-01-NEW";
    public const string RequestDetailCapabilityId = "sales.requests.detail";
    public const string RequestDetailRouteId = "sales.requests.detail";
    public const string RequestDetailRoutePath = "/satis/talepler/:requestId";
    public const string RequestDetailScreenId = "S-01-DETAIL";
    public const string RequestApproveCapabilityId = "sales.requests.approve";

    /// <summary>
    /// UI-20 / S-01 (shell contract 1.8): the sales quote screens — list, create, detail — and two controls of the detail:
    /// the revision and loss control (the read plus <see cref="SalesPermissionManifestV1.QuotesWrite"/>; SAT-D26: the quote
    /// write name alone writes its price) and the "Siparişe dönüştür" control (the read, the quote write name AND
    /// <see cref="SalesPermissionManifestV1.DraftsCreate"/>, exactly the two names the conversion command measures; a priced
    /// quote additionally meets the order's own price-write fence on the server, which the control does not stand in for).
    /// </summary>
    public const string QuoteListCapabilityId = "sales.quotes.list";
    public const string QuoteListRouteId = "sales.quotes.list";
    public const string QuoteListRoutePath = "/satis/teklifler";
    public const string QuoteListScreenId = "S-01-QUOTES";
    public const string QuoteCreateCapabilityId = "sales.quotes.create";
    public const string QuoteCreateRouteId = "sales.quotes.create";
    public const string QuoteCreateRoutePath = "/satis/teklifler/yeni";
    public const string QuoteCreateScreenId = "S-01-QUOTE-NEW";
    public const string QuoteDetailCapabilityId = "sales.quotes.detail";
    public const string QuoteDetailRouteId = "sales.quotes.detail";
    public const string QuoteDetailRoutePath = "/satis/teklifler/:quoteId";
    public const string QuoteDetailScreenId = "S-01-QUOTE-DETAIL";
    public const string QuoteWriteCapabilityId = "sales.quotes.write";
    public const string QuoteConvertCapabilityId = "sales.quotes.convert";

    /// <summary>
    /// SAT-D24 / SAT-D44: the expired-quote conversion approval, a control of the quote detail — the read plus
    /// <see cref="SalesPermissionManifestV1.QuotesExpiredConversionApprove"/>, exactly the name the command measures.
    /// </summary>
    public const string QuoteExpiredConversionApproveCapabilityId = "sales.quotes.expired-conversion.approve";

    /// <summary>
    /// UI-60 / S-07 "Sevkiyat / İrsaliyeler" and UI-61 / S-08 "Faturaya Hazır" (shell contract 1.9; plan §3.3 API-30 / API-31):
    /// two read-only list screens under the Sales menu, each its own grant. The dispatch list needs the order read
    /// <see cref="SalesPermissionManifestV1.DraftsRead"/> (plan §3.3); the invoice candidates need their own
    /// <see cref="SalesPermissionManifestV1.InvoicesRead"/>, which no other Sales name confers. Neither has a control: there is no
    /// invoice command in this version (SAT-D7: the official invoice is issued in the external program).
    /// </summary>
    public const string DispatchListCapabilityId = "sales.dispatches.list";
    public const string DispatchListRouteId = "sales.dispatches.list";
    public const string DispatchListRoutePath = "/satis/sevkiyatlar";
    public const string DispatchListScreenId = "S-07";
    public const string InvoiceCandidateListCapabilityId = "sales.invoice-candidates.list";
    public const string InvoiceCandidateListRouteId = "sales.invoice-candidates.list";
    public const string InvoiceCandidateListRoutePath = "/satis/faturaya-hazir";
    public const string InvoiceCandidateListScreenId = "S-08";

    /// <summary>
    /// UI-63 / S-09 "Faturalar" (shell contract 1.19; plan §3.3 API-32 <c>GET invoices</c>): the read-only sales invoice list. Since
    /// shell contract 1.20 (SAT-D238, EK48) it needs only <see cref="SalesPermissionManifestV1.InvoicesRead"/>: the list read asks —
    /// does not require — <see cref="SalesPermissionManifestV1.OrdersPriceRead"/> and withholds every amount of a row
    /// (<c>AmountDisclosure: Withheld</c>, amounts <c>null</c>, never zero) for an actor without it, so a screen that opens still never
    /// meets a 403 from its own read. No new name; no control (the invoice commands stay the API's own fences).
    /// </summary>
    public const string InvoiceListCapabilityId = "sales.invoices.list";
    public const string InvoiceListRouteId = "sales.invoices.list";
    public const string InvoiceListRoutePath = "/satis/faturalar";
    public const string InvoiceListScreenId = "S-09";

    // Q3/6957924089 (GOV-D16): a standalone price-free route uses only the existing finalize authority.
    public const string OfficialCancellationCapabilityId = "sales.invoices.official-cancellation";

    /// <summary>1.27 (API-33, SAT-D202): prepare, submit and cancel an invoice draft — a control of the S-09 invoice list.</summary>
    public const string InvoiceWriteCapabilityId = "sales.invoices.write";

    /// <summary>1.27 (API-33, SAT-D204): approve or reject a submitted invoice draft (never its preparer, enforced by the service).</summary>
    public const string InvoiceApproveCapabilityId = "sales.invoices.approve";

    /// <summary>1.27 (API-36): match the approved invoice to the official e-invoice (an excess also measures the approve name).</summary>
    public const string InvoiceMatchCapabilityId = "sales.invoices.match";

    /// <summary>1.27 (API-36, SAT-D230 / SAT-D249): finalize a matched invoice and re-send its Finance admission.</summary>
    public const string InvoiceFinalizeCapabilityId = "sales.invoices.finalize";
    public const string OfficialCancellationRoutePath = "/satis/fatura-resmi-iptal";

    /// <summary>
    /// UI-80 "Satış raporları" (shell contract 1.11; plan §3.4 API-41 / API-42): one read-only screen with three report tabs (open
    /// orders, lost opportunities, price variance) under its own <see cref="SalesPermissionManifestV1.ReportsRead"/>, which no other
    /// Sales name confers. Master v3 R-02 "Alan raporları" for the Sales area. No control: a report writes nothing; its amounts are
    /// decided on the server by the price read, never by a screen grant.
    /// </summary>
    public const string ReportsCapabilityId = "sales.reports.view";
    public const string ReportsRouteId = "sales.reports.view";
    public const string ReportsRoutePath = "/satis/raporlar";
    public const string ReportsScreenId = "R-02-SALES";

    public string Owner => OwnerId;

    public string ContractVersion => OwnerContractVersion;

    public IReadOnlyCollection<ShellCapabilityDeclaration> GetDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            DetailCapabilityId,
            DetailRouteId,
            DetailRoutePath,
            DetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.DraftsRead],
            ImplementationAvailable: true);
        return
        [
        // WP8: purpose decision routes require the native command names, with no browse/read grant added.
        new ShellCapabilityDeclaration(ContractDiscountWorkDecisionCapabilityId,"sales-contract-discount-work-decision",
            "/onaylarim/sales.contract-discount.v1/:approvalId","W-SALES-CONTRACT-DISCOUNT-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.ContractsDiscountApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(CustomerReturnWorkDecisionCapabilityId,"sales-customer-return-work-decision",
            "/onaylarim/sales.customer-return.v1/:approvalId","W-SALES-CUSTOMER-RETURN-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.ReturnsApprove,SalesPermissionManifestV1.OrdersPriceRead],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(RemainderChangeWorkDecisionCapabilityId,"sales-remainder-change-work-decision",
            "/onaylarim/sales.remainder-change.v1/:approvalId","W-SALES-REMAINDER-CHANGE-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(RiskExceptionWorkDecisionCapabilityId,"sales-risk-exception-work-decision",
            "/onaylarim/sales.risk-exception.v1/:approvalId","W-SALES-RISK-EXCEPTION-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersRiskExceptionApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(OverDeliveryRequestWorkDecisionCapabilityId,"sales-over-delivery-request-work-decision",
            "/onaylarim/sales.over-delivery-request.v1/:approvalId","W-SALES-OVER-DELIVERY-REQUEST-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersOverDeliveryApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(DiscountWorkDecisionCapabilityId,"sales-discount-exception-work-decision",
            "/onaylarim/sales.discount-exception.v1/:approvalId","W-SALES-DISCOUNT-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersDiscountExceptionApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(PriceFloorWorkDecisionCapabilityId,"sales-price-floor-exception-work-decision",
            "/onaylarim/sales.price-floor-exception.v1/:approvalId","W-SALES-PRICE-FLOOR-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(QuoteConversionWorkDecisionCapabilityId,"sales-quote-conversion-request-work-decision",
            "/onaylarim/sales.quote-conversion-request.v1/:approvalId","W-SALES-QUOTE-CONVERSION-REQUEST-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.QuotesExpiredConversionApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(RequestWorkDecisionCapabilityId,"sales-request-work-decision",
            "/onaylarim/sales.request.v1/:approvalId","W-SALES-REQUEST-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.RequestsApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(OrderWorkDecisionCapabilityId,"sales-order-draft-work-decision",
            "/onaylarim/sales.order-draft.v1/:approvalId","W-SALES-ORDER-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.OrdersApprove],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(SubcontractInvoiceWorkDecisionCapabilityId,"sales-subcontract-invoice-work-decision",
            "/onaylarim/sales.subcontract-invoice.v1/:approvalId","W-SALES-SUBCONTRACT-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.InvoicesApprove,SalesPermissionManifestV1.OrdersPriceRead],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(InvoiceWorkDecisionCapabilityId,"sales-invoice-work-decision",
            "/onaylarim/sales.invoice.v1/:approvalId","W-SALES-INVOICE-01",ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.InvoicesApprove,SalesPermissionManifestV1.OrdersPriceRead],ImplementationAvailable:true),
        new ShellCapabilityDeclaration(
            ListCapabilityId,
            ListRouteId,
            ListRoutePath,
            ListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.DraftsRead],
            ImplementationAvailable: true),
        new ShellCapabilityDeclaration(
            CreateCapabilityId,
            CreateRouteId,
            CreateRoutePath,
            CreateScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.DraftsCreate],
            ImplementationAvailable: true),
        detail,
        // SALES-A1: the decision is a control of the detail: exactly the detail's route, screen, precedence,
        // context and scope (the registry requires a control to keep its parent's), plus the approve name.
        // The command re-authorizes the company on the server on every send.
        detail with
        {
            CapabilityId = ApproveCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersApprove],
        },
        detail with
        {
            CapabilityId = PriceWriteCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersPriceWrite],
        },
        detail with
        {
            CapabilityId = PriceFloorExceptionApproveCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove],
        },
        // DEC-SAL-003: the planner's delivery-schedule update is a control of the detail, like the price revision.
        detail with
        {
            CapabilityId = DeliveryScheduleWriteCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite],
        },
        // DEC-SAL-005: the impact preview and the cancellation are a control of the detail, like the schedule update.
        detail with
        {
            CapabilityId = CancelCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCancel],
        },
        // DEC-SAL-002: the quantity revision is a control of the detail, like the price revision.
        detail with
        {
            CapabilityId = QuantityWriteCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersQuantityWrite],
        },
        // API-04: the header revision is a control of the detail, like the quantity revision.
        detail with
        {
            CapabilityId = HeaderWriteCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersHeaderWrite],
        },
        detail with
        {
            CapabilityId = CustomerAcceptanceRecordCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord],
        },
        // No 30: the force-close preview and command are a control of the detail, exactly like the cancellation.
        detail with
        {
            CapabilityId = ForceCloseCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose],
        },
        // SAT-D32: the user closure is a control of the detail, like the force-closure.
        detail with
        {
            CapabilityId = CloseCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersClose],
        },
        // SAT-D30: the over-delivery approval is a control of the detail, like the force-close.
        detail with
        {
            CapabilityId = OverDeliveryApproveCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersOverDeliveryApprove],
        },
        // SAT-D17: closing a line with a shortfall is a control of the detail, like the over-delivery approval.
        detail with
        {
            CapabilityId = LineCloseCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersLineClose],
        },
        // S-2 API-11: saving a line's source plan is a control of the detail, like the line closure.
        detail with
        {
            CapabilityId = SourcePlanWriteCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersSourcePlanWrite],
        },
        // API-07: requesting and deciding a single-shipment risk exception are controls of the detail, like the source plan.
        detail with
        {
            CapabilityId = RiskExceptionRequestCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersRiskExceptionRequest],
        },
        detail with
        {
            CapabilityId = RiskExceptionApproveCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersRiskExceptionApprove],
        },
        // AG-109: the shipment requests of an approved order are a read section of the detail; the commands stay on the schedule control.
        detail with
        {
            CapabilityId = ShipmentRequestsCapabilityId,
            ParentCapabilityId = DetailCapabilityId,
            RequiredPermissions = [SalesPermissionManifestV1.DraftsRead],
        },
        .. RequestDeclarations(),
        .. QuoteDeclarations(),
        .. DispatchDeclarations(),
        .. CustomerReturnDeclarations(),
        .. ContractDeclarations(),
        ];
    }

    private static ShellCapabilityDeclaration[] ContractDeclarations()
    {
        var list = new ShellCapabilityDeclaration(
            ContractListCapabilityId,
            ContractListRouteId,
            ContractListRoutePath,
            ContractListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.ContractsRead],
            ImplementationAvailable: true);
        return
        [
            list,
            // SAT-D28 / SAT-D524: the create form, the bağlantı record, the product determination and the increase proposal.
            list with
            {
                CapabilityId = ContractCreateCapabilityId,
                ParentCapabilityId = ContractListCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.ContractsWrite],
            },
            // NS-13 / SAT-D346: the discount decision; the creator's own decision is the service's refusal.
            list with
            {
                CapabilityId = ContractDiscountApproveCapabilityId,
                ParentCapabilityId = ContractListCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.ContractsDiscountApprove],
            },
            // R6: the bağlantı increase decision on the registered name (granted to no role); the proposer's own is refused.
            list with
            {
                CapabilityId = ContractIncreaseApproveCapabilityId,
                ParentCapabilityId = ContractListCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.ContractsRead, SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove],
            },
        ];
    }

    private static ShellCapabilityDeclaration[] CustomerReturnDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            CustomerReturnDetailCapabilityId,
            CustomerReturnDetailRouteId,
            CustomerReturnDetailRoutePath,
            CustomerReturnDetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead],
            ImplementationAvailable: true);
        return
        [
            new ShellCapabilityDeclaration(
                CustomerReturnListCapabilityId,
                CustomerReturnListRouteId,
                CustomerReturnListRoutePath,
                CustomerReturnListScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead],
                ImplementationAvailable: true),
            new ShellCapabilityDeclaration(
                CustomerReturnCreateCapabilityId,
                CustomerReturnCreateRouteId,
                CustomerReturnCreateRoutePath,
                CustomerReturnCreateScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.ReturnsWrite, SalesPermissionManifestV1.OrdersPriceRead],
                ImplementationAvailable: true),
            detail,
            // SAT-D290 / SAT-D291: submission, approval and finalisation are controls of the return detail, the request approve way.
            detail with
            {
                CapabilityId = CustomerReturnSubmitCapabilityId,
                ParentCapabilityId = CustomerReturnDetailCapabilityId,
                RequiredPermissions =
                [
                    SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.ReturnsWrite,
                ],
            },
            detail with
            {
                CapabilityId = CustomerReturnApproveCapabilityId,
                ParentCapabilityId = CustomerReturnDetailCapabilityId,
                RequiredPermissions =
                [
                    SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.ReturnsApprove,
                ],
            },
            detail with
            {
                CapabilityId = CustomerReturnFinalizeCapabilityId,
                ParentCapabilityId = CustomerReturnDetailCapabilityId,
                RequiredPermissions =
                [
                    SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.ReturnsFinalize,
                ],
            },
        ];
    }

    private static readonly ShellCapabilityDeclaration InvoiceList = new(
        InvoiceListCapabilityId,
        InvoiceListRouteId,
        InvoiceListRoutePath,
        InvoiceListScreenId,
        ShellCapabilityRoutePrecedence.Static,
        ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
        ShellCapabilityScopeRequirement.CompanyWide,
        [SalesPermissionManifestV1.InvoicesRead],
        ImplementationAvailable: true);

    private static ShellCapabilityDeclaration[] DispatchDeclarations() =>
    [
        new ShellCapabilityDeclaration(
            DispatchListCapabilityId,
            DispatchListRouteId,
            DispatchListRoutePath,
            DispatchListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.DraftsRead],
            ImplementationAvailable: true),
        new ShellCapabilityDeclaration(
            InvoiceCandidateListCapabilityId,
            InvoiceCandidateListRouteId,
            InvoiceCandidateListRoutePath,
            InvoiceCandidateListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.InvoicesRead],
            ImplementationAvailable: true),
        InvoiceList,
        // 1.27 (API-33 / API-36): the invoice commands are controls of the S-09 list, each on the invoice read, the price read
        // (every invoice command measures it) and its own existing name.
        InvoiceList with
        {
            CapabilityId = InvoiceWriteCapabilityId,
            ParentCapabilityId = InvoiceListCapabilityId,
            RequiredPermissions =
            [
                SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.InvoicesWrite,
            ],
        },
        InvoiceList with
        {
            CapabilityId = InvoiceApproveCapabilityId,
            ParentCapabilityId = InvoiceListCapabilityId,
            RequiredPermissions =
            [
                SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.InvoicesApprove,
            ],
        },
        InvoiceList with
        {
            CapabilityId = InvoiceMatchCapabilityId,
            ParentCapabilityId = InvoiceListCapabilityId,
            RequiredPermissions =
            [
                SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.InvoicesMatch,
            ],
        },
        InvoiceList with
        {
            CapabilityId = InvoiceFinalizeCapabilityId,
            ParentCapabilityId = InvoiceListCapabilityId,
            RequiredPermissions =
            [
                SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.InvoicesFinalize,
            ],
        },
        new ShellCapabilityDeclaration(
            OfficialCancellationCapabilityId,
            OfficialCancellationCapabilityId,
            OfficialCancellationRoutePath,
            "S-INVOICE-OFFICIAL-CANCELLATION",
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.InvoicesFinalize],
            ImplementationAvailable: true),
        new ShellCapabilityDeclaration(
            ReportsCapabilityId,
            ReportsRouteId,
            ReportsRoutePath,
            ReportsScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.ReportsRead],
            ImplementationAvailable: true),
    ];

    private static ShellCapabilityDeclaration[] RequestDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            RequestDetailCapabilityId,
            RequestDetailRouteId,
            RequestDetailRoutePath,
            RequestDetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.RequestsRead],
            ImplementationAvailable: true);
        return
        [
            new ShellCapabilityDeclaration(
                RequestListCapabilityId,
                RequestListRouteId,
                RequestListRoutePath,
                RequestListScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.RequestsRead],
                ImplementationAvailable: true),
            new ShellCapabilityDeclaration(
                RequestCreateCapabilityId,
                RequestCreateRouteId,
                RequestCreateRoutePath,
                RequestCreateScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.RequestsWrite],
                ImplementationAvailable: true),
            detail,
            // SAT-D22: the single-approver decision (approve / reject) is a control of the request detail, the order approve way.
            detail with
            {
                CapabilityId = RequestApproveCapabilityId,
                ParentCapabilityId = RequestDetailCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.RequestsRead, SalesPermissionManifestV1.RequestsApprove],
            },
        ];
    }

    private static ShellCapabilityDeclaration[] QuoteDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            QuoteDetailCapabilityId,
            QuoteDetailRouteId,
            QuoteDetailRoutePath,
            QuoteDetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
            ShellCapabilityScopeRequirement.CompanyWide,
            [SalesPermissionManifestV1.QuotesRead],
            ImplementationAvailable: true);
        return
        [
            new ShellCapabilityDeclaration(
                QuoteListCapabilityId,
                QuoteListRouteId,
                QuoteListRoutePath,
                QuoteListScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.QuotesRead],
                ImplementationAvailable: true),
            new ShellCapabilityDeclaration(
                QuoteCreateCapabilityId,
                QuoteCreateRouteId,
                QuoteCreateRoutePath,
                QuoteCreateScreenId,
                ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide,
                [SalesPermissionManifestV1.QuotesWrite],
                ImplementationAvailable: true),
            detail,
            // Revision and loss: the read plus the quote's own write name.
            detail with
            {
                CapabilityId = QuoteWriteCapabilityId,
                ParentCapabilityId = QuoteDetailCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesWrite],
            },
            // Conversion to one order: the read plus the two names the command measures — neither confers the other.
            detail with
            {
                CapabilityId = QuoteConvertCapabilityId,
                ParentCapabilityId = QuoteDetailCapabilityId,
                RequiredPermissions =
                [
                    SalesPermissionManifestV1.QuotesRead,
                    SalesPermissionManifestV1.QuotesWrite,
                    SalesPermissionManifestV1.DraftsCreate,
                ],
            },
            // SAT-D24 / SAT-D44: the expired-quote approval — the read plus its own approval name (granted to no role).
            detail with
            {
                CapabilityId = QuoteExpiredConversionApproveCapabilityId,
                ParentCapabilityId = QuoteDetailCapabilityId,
                RequiredPermissions = [SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesExpiredConversionApprove],
            },
        ];
    }
}
