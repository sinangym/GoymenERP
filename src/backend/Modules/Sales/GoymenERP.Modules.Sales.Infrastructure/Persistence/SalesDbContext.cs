using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.ApprovalRequests;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Domain.Quotes;
using GoymenERP.Modules.Sales.Domain.Requests;
using GoymenERP.Modules.Sales.Domain.RiskExceptions;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.SignedApprovals;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// Sales's own tables in the <c>sales</c> schema (T03 / SALES-P2, ADR-002, ADR-009).
/// <list type="bullet">
/// <item>Every row is a tenant row of the company that owns the draft: a global query filter on the
/// server-resolved company, and a write guard that refuses any row of another company, any company
/// change and any write without a resolved company.</item>
/// <item>ADR-011 / R3 identities: the attempt key (company, command name, uppercase SHA-256 of the
/// trimmed idempotency key) is a primary key under a binary collation — the raw key is never stored,
/// the same key of another company or another command is another attempt; the document number is
/// unique per company; a client line / slice id is unique per draft.</item>
/// <item>A draft, its lines, its slices and its attempt record are append-only in this slice; only
/// the draft's version may move (approval / revision are T33). The number counter changes its
/// counter only. Nothing is deleted.</item>
/// </list>
/// The audit sidecar is Audit's table, written in the same save and filtered the same way.
/// </summary>
public sealed partial class SalesDbContext(DbContextOptions<SalesDbContext> options, ICompanyContext companyContext)
    : DbContext(options)
{
    public const string Schema = "sales";

    /// <summary>Binary collation: equality is exact, as the domain's ordinal identity comparison.</summary>
    public const string IdentityCollation = "Latin1_General_100_BIN2";

    /// <summary>
    /// SALES-A1 (CK_Drafts_Approval): Preparing (1) carries no fact; PendingApproval (2) the submission
    /// only; Approved (3) the submission and the decision, no reason; Rejected (4) the submission and the
    /// decision, the reason optional. D2 (Sinan 5749046401): Withdrawn (5) the decision — the withdrawer and
    /// the time — with the submission either whole or absent (withdrawn from Preparing), the reason optional.
    /// The same rule the domain restores by (<c>RestoreApproval</c>).
    /// </summary>
    internal const string ApprovalConstraint =
        "([ApprovalState] = 1 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) "
        + "OR ([ApprovalState] = 2 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) "
        + "OR ([ApprovalState] = 3 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL) "
        + "OR ([ApprovalState] = 4 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0)) "
        + "OR ([ApprovalState] = 5 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND (([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL)) AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0))";

    internal const string CustomerAcceptanceConstraint =
        "([CustomerAcceptanceRequired] = 0 AND [CustomerAcceptedRevision] IS NULL AND [CustomerAcceptedBy] IS NULL AND [CustomerAcceptedAtUtc] IS NULL) "
        + "OR ([CustomerAcceptanceRequired] = 1 AND (([CustomerAcceptedRevision] IS NULL AND [CustomerAcceptedBy] IS NULL AND [CustomerAcceptedAtUtc] IS NULL) "
        + "OR ([CustomerAcceptedRevision] IS NOT NULL AND [CustomerAcceptedRevision] >= 0 AND [CustomerAcceptedRevision] <= [Revision] "
        + "AND ([CustomerAcceptedRevision] < [Revision] OR [ApprovalState] = 3) "
        + "AND [CustomerAcceptedBy] IS NOT NULL AND LEN([CustomerAcceptedBy]) > 0 AND [CustomerAcceptedAtUtc] IS NOT NULL)))";

    /// <summary>
    /// UX_DraftAttempts_DraftId: a stored draft is born from exactly one create attempt. Since SALES-A1 the
    /// state commands (submit / approve / reject) record their own attempts against the same draft, one per
    /// key and as many as the axis allows (a rejected draft is submitted again), so the uniqueness is
    /// filtered to the create command; the attempt key (CompanyId, CommandName, IdempotencyKeyHash) stays the
    /// primary key for every command.
    /// </summary>
    internal const string CreateAttemptFilter = "[DraftId] IS NOT NULL AND [CommandName] = N'" + SalesDraftCommands.CreateV1 + "'";

    /// <summary>
    /// A successful attempt always identifies its draft and has no refusal. New create-time terminal
    /// refusals have no draft and new mutation refusals identify the existing draft; null remains valid
    /// for legacy mutation refusals written before that identity was retained, so upgrades preserve replay.
    /// </summary>
    internal const string AttemptOutcomeConstraint =
        "([Outcome] = 1 AND [DraftId] IS NOT NULL AND [DraftId] <> '00000000-0000-0000-0000-000000000000' AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND ([DraftId] IS NULL OR [DraftId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>
    /// ADR-SAL-001 §2 (API-22 / API-24): the quote is its own aggregate, so its create / revise / lose commands record their
    /// attempts in their OWN table, the draft attempt's shape (CK_QuoteAttempts_Outcome). The conversion (No 162, ADR-SAL-001
    /// §3) is NOT a quote attempt: it creates the ORDER, so its one attempt is the order's, in <c>sales.DraftAttempts</c>.
    /// </summary>
    internal const string QuoteAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [QuoteId] IS NOT NULL AND [QuoteId] <> '00000000-0000-0000-0000-000000000000' AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND ([QuoteId] IS NULL OR [QuoteId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>
    /// CK_QuoteAttempts_Command: only the quote's own versioned commands record here (never the conversion). The retired
    /// <c>sales.quote.lose.v1</c> stays admitted: its recorded attempts are history and are never rewritten (SAT-D25 added v2).
    /// </summary>
    internal const string QuoteAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesQuoteCommands.CreateV1 + "', N'" + SalesQuoteCommands.ReviseV1 + "', N'"
        + SalesQuoteCommands.LoseV1 + "', N'" + SalesQuoteCommands.LoseV2 + "', N'" + SalesQuoteCommands.ApproveExpiredConversionV1 + "')";

    /// <summary>CK_QuoteAttempts_Result (ADR-SAL-001 §2/§4): no quote command stores a response snapshot.</summary>
    internal const string QuoteAttemptResultConstraint = "[ResultJson] IS NULL";

    /// <summary>UX_QuoteAttempts_QuoteId: a stored quote is born from exactly one create attempt.</summary>
    internal const string QuoteCreateAttemptFilter = "[QuoteId] IS NOT NULL AND [CommandName] = N'" + SalesQuoteCommands.CreateV1 + "'";

    /// <summary>
    /// ADR-SAL-001 §6: the SQL trigger that refuses any UPDATE or DELETE of a quote attempt (THROW 51068, used by no other
    /// migration), beside the EF write guard.
    /// </summary>
    internal const string QuoteAttemptImmutabilityTrigger = "TR_QuoteAttempts_RejectMutation";

    /// <summary>UX_Drafts_SourceQuoteId (No 162): one order per quote — the database itself refuses a second.</summary>
    internal const string SourceQuoteFilter = "[SourceQuoteId] IS NOT NULL";

    /// <summary>UX_QuoteRequests_ActiveRequest (No 163, talep → teklif N:1): a request is covered by at most one open or converted quote.</summary>
    internal const string ActiveQuoteRequestFilter = "[IsActive] = 1";

    /// <summary>
    /// CK_Quotes_Lifecycle: Open (1) carries neither a loss nor a conversion; Lost (3) the loss only — either a SAT-D25 list
    /// entry with its complete snapshot (the explanation optional, never blank) or, recorded before SAT-D25, a non-blank
    /// free-text reason without an entry; Converted (2) the conversion only. The rule the domain restores by.
    /// </summary>
    internal const string QuoteLifecycleConstraint =
        "([State] = 1 AND [LossReason] IS NULL AND " + NoLossReasonEntry + " AND [LostBy] IS NULL AND [LostAtUtc] IS NULL AND [ConvertedDraftId] IS NULL AND [ConvertedBy] IS NULL AND [ConvertedAtUtc] IS NULL) "
        + "OR ([State] = 3 AND [LostBy] IS NOT NULL AND LEN([LostBy]) > 0 AND [LostAtUtc] IS NOT NULL "
        + "AND (([LossReasonId] IS NULL AND [LossReason] IS NOT NULL AND LEN([LossReason]) > 0 AND " + NoLossReasonEntry + ") "
        + "OR ([LossReasonId] IS NOT NULL AND [LossReasonId] <> '00000000-0000-0000-0000-000000000000' AND [LossReasonCode] IS NOT NULL AND LEN([LossReasonCode]) > 0 "
        + "AND [LossReasonLabel] IS NOT NULL AND LEN([LossReasonLabel]) > 0 AND [LossReasonProfileId] IS NOT NULL "
        + "AND [LossReasonProfileId] <> '00000000-0000-0000-0000-000000000000' AND [LossReasonProfileVersion] IS NOT NULL AND [LossReasonProfileVersion] > 0 "
        + "AND ([LossReason] IS NULL OR LEN([LossReason]) > 0))) "
        + "AND [ConvertedDraftId] IS NULL AND [ConvertedBy] IS NULL AND [ConvertedAtUtc] IS NULL) "
        + "OR ([State] = 2 AND [ConvertedDraftId] IS NOT NULL AND [ConvertedDraftId] <> '00000000-0000-0000-0000-000000000000' AND [ConvertedBy] IS NOT NULL "
        + "AND LEN([ConvertedBy]) > 0 AND [ConvertedAtUtc] IS NOT NULL AND [LossReason] IS NULL AND " + NoLossReasonEntry + " AND [LostBy] IS NULL AND [LostAtUtc] IS NULL)";

    private const string NoLossReasonEntry =
        "[LossReasonId] IS NULL AND [LossReasonCode] IS NULL AND [LossReasonLabel] IS NULL AND [LossReasonProfileId] IS NULL AND [LossReasonProfileVersion] IS NULL";


    /// <summary>
    /// ADR-SAL-001 §2 (API-20 / API-21): the sales request is its own aggregate, so its commands record their attempts in their
    /// OWN table, the draft attempt's shape: a stored outcome names its request and carries no refusal; a recorded terminal
    /// refusal carries its JSON and, when the request is known, its request (CK_RequestAttempts_Outcome).
    /// </summary>
    internal const string RequestAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [RequestId] IS NOT NULL AND [RequestId] <> '00000000-0000-0000-0000-000000000000' AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND ([RequestId] IS NULL OR [RequestId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>CK_RequestAttempts_Command: only the sales request's own versioned commands record here.</summary>
    internal const string RequestAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesRequestCommands.CreateV1 + "', N'" + SalesRequestCommands.ApproveV1 + "', N'"
        + SalesRequestCommands.RejectV1 + "')";

    /// <summary>
    /// CK_RequestAttempts_Result (ADR-SAL-001 §2/§4): the column keeps the attempt shape, but no request command stores a
    /// response snapshot — every request answer is reproduced from the stored request.
    /// </summary>
    internal const string RequestAttemptResultConstraint = "[ResultJson] IS NULL";

    /// <summary>UX_RequestAttempts_RequestId: a stored request is born from exactly one create attempt (the draft's rule).</summary>
    internal const string RequestCreateAttemptFilter = "[RequestId] IS NOT NULL AND [CommandName] = N'" + SalesRequestCommands.CreateV1 + "'";

    /// <summary>
    /// ADR-SAL-001 §6: the SQL trigger that refuses any UPDATE or DELETE of a request attempt (THROW 51067, used by no other
    /// migration), beside the EF write guard. Declared on the model so EF writes the table without an OUTPUT clause.
    /// </summary>
    internal const string RequestAttemptImmutabilityTrigger = "TR_RequestAttempts_RejectMutation";

    /// <summary>
    /// CK_Requests_Decision (API-21): Submitted (1) carries no decision; Approved (2) a decision without a reason; Rejected (3)
    /// a decision with a non-blank reason (No 161: "Ret … gerekçe ile"). The rule the domain restores by.
    /// </summary>
    internal const string RequestDecisionConstraint =
        "([State] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL) "
        + "OR ([State] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL) "
        + "OR ([State] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0)";
    /// <summary>
    /// CK_DraftAttempts_Result: a recorded success of the price-floor (PL04) or discount (SAT-D2 / API-12) exception approval
    /// keeps its first complete answer as JSON; every other attempt keeps none.
    /// </summary>
    internal const string AttemptResultConstraint =
        "([CommandName] IN (N'sales.order-draft.approve-price-floor-exceptions.v1', N'sales.order-draft.approve-discount-exceptions.v1') AND [Outcome] = 1 "
        + "AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson]) = 1) OR "
        + "(([CommandName] NOT IN (N'sales.order-draft.approve-price-floor-exceptions.v1', N'sales.order-draft.approve-discount-exceptions.v1') OR [Outcome] <> 1) AND [ResultJson] IS NULL)";

    /// <summary>The CK_DraftAttempts_Result before API-12 (price-floor approval only); the discount-exception migration's Down restores it.</summary>
    internal const string AttemptResultConstraintBeforeDiscountExceptions =
        "([CommandName] = N'sales.order-draft.approve-price-floor-exceptions.v1' AND [Outcome] = 1 "
        + "AND [ResultJson] IS NOT NULL AND ISJSON([ResultJson]) = 1) OR "
        + "(([CommandName] <> N'sales.order-draft.approve-price-floor-exceptions.v1' OR [Outcome] <> 1) AND [ResultJson] IS NULL)";

    internal DbSet<DraftNumberRow> DraftNumbers => Set<DraftNumberRow>();

    internal DbSet<DraftRow> Drafts => Set<DraftRow>();

    internal DbSet<DraftLineRow> DraftLines => Set<DraftLineRow>();

    internal DbSet<DraftDeliverySliceRow> DraftDeliverySlices => Set<DraftDeliverySliceRow>();

    internal DbSet<DraftAttemptRow> DraftAttempts => Set<DraftAttemptRow>();

    internal DbSet<DraftRevisionRow> DraftRevisions => Set<DraftRevisionRow>();

    internal DbSet<DraftRevisionLineRow> DraftRevisionLines => Set<DraftRevisionLineRow>();

    /// <summary>API-04: the header of each archived approved revision (append-only, one per archive).</summary>
    internal DbSet<DraftRevisionHeaderRow> DraftRevisionHeaders => Set<DraftRevisionHeaderRow>();

    /// <summary>DEC-SAL-003: the recorded delivery-schedule changes (append-only).</summary>
    internal DbSet<DraftDeliveryScheduleRow> DraftDeliverySchedules => Set<DraftDeliveryScheduleRow>();

    /// <summary>DEC-SAL-003: the complete dates of each recorded schedule (append-only).</summary>
    internal DbSet<DraftDeliveryScheduleDateRow> DraftDeliveryScheduleDates => Set<DraftDeliveryScheduleDateRow>();

    /// <summary>DEC-SAL-005 / AT-007: the recorded cancellation of an approved order (append-only, at most one per draft).</summary>
    internal DbSet<DraftCancellationRow> DraftCancellations => Set<DraftCancellationRow>();

    internal DbSet<DraftCustomerRejectionRow> DraftCustomerRejections => Set<DraftCustomerRejectionRow>();
    internal DbSet<DraftRiskWarningRow> DraftRiskWarnings => Set<DraftRiskWarningRow>();

    /// <summary>No 30 / SAT-D12: the recorded force-closures (append-only, at most one per draft).</summary>
    internal DbSet<DraftForceClosureRow> DraftForceClosures => Set<DraftForceClosureRow>();

    /// <summary>SAT-D32: the recorded user closures of "kapanmaya hazır" orders (append-only, at most one per draft).</summary>
    internal DbSet<DraftUserClosureRow> DraftUserClosures => Set<DraftUserClosureRow>();
    internal DbSet<DraftCashConversionRow> DraftCashConversions => Set<DraftCashConversionRow>();
    internal DbSet<DraftLegacyLineClaimRow> DraftLegacyLineClaims => Set<DraftLegacyLineClaimRow>();
    /// <summary>SAT-D30 / SAT-D213: the recorded over-delivery approvals (append-only, numbered per line).</summary>
    internal DbSet<DraftOverDeliveryApprovalRow> DraftOverDeliveryApprovals => Set<DraftOverDeliveryApprovalRow>();
    internal DbSet<DraftLineClosureRow> DraftLineClosures => Set<DraftLineClosureRow>();

    /// <summary>SAT-D252..SAT-D255 / API-11: the recorded order source plans (append-only, one row per planned line and save).</summary>
    internal DbSet<DraftSourcePlanLineRow> DraftSourcePlanLines => Set<DraftSourcePlanLineRow>();

    /// <summary>Partial delivery (user decision 2026-09-30): the requested remainder changes (append-only).</summary>
    internal DbSet<DraftRemainderChangeRow> DraftRemainderChanges => Set<DraftRemainderChangeRow>();

    /// <summary>Partial delivery: the decision on each remainder change (append-only, at most one per change).</summary>
    internal DbSet<DraftRemainderDecisionRow> DraftRemainderDecisions => Set<DraftRemainderDecisionRow>();

    /// <summary>API-20: the display-number counters of the non-draft Sales records, one row per company and series.</summary>
    internal DbSet<DocumentCounterRow> DocumentCounters => Set<DocumentCounterRow>();

    /// <summary>API-20 / API-21: the sales requests (header; the decision is the only change).</summary>
    internal DbSet<RequestRow> Requests => Set<RequestRow>();

    /// <summary>API-20: the requests' lines with the owners' snapshots (append-only).</summary>
    internal DbSet<RequestLineRow> RequestLines => Set<RequestLineRow>();

    /// <summary>API-22…24: the sales quotes (header; the lifecycle is the only change).</summary>
    internal DbSet<QuoteRow> Quotes => Set<QuoteRow>();

    /// <summary>API-22: every recorded quote revision's terms (append-only).</summary>
    internal DbSet<QuoteRevisionRow> QuoteRevisions => Set<QuoteRevisionRow>();

    /// <summary>API-22: every quote revision's lines (append-only).</summary>
    internal DbSet<QuoteLineRow> QuoteLines => Set<QuoteLineRow>();

    /// <summary>
    /// SAT-D556: a stored certificate request is one of the four shared codes, exactly (MaterialCertificateRequestsV1.All; the
    /// persistence test pins the list to it).
    /// </summary>
    internal static readonly string CertificateRequestConstraint =
        "[CertificateRequest] IN (" + string.Join(", ", MaterialCertificateRequestsV1.All.Select(code => "N'" + code + "'")) + ")";

    /// <summary>No 163: the requests a quote covers (active while the quote is open or converted).</summary>
    internal DbSet<QuoteRequestRow> QuoteRequests => Set<QuoteRequestRow>();

    /// <summary>API-22 / API-24 (ADR-SAL-001 §2): the quote commands' own attempt records (append-only).</summary>
    internal DbSet<QuoteAttemptRow> QuoteAttempts => Set<QuoteAttemptRow>();

    /// <summary>SAT-D24 / SAT-D44: the expired-quote approvals, one per quote revision, append-only.</summary>
    internal DbSet<QuoteExpiryApprovalRow> QuoteExpiryApprovals => Set<QuoteExpiryApprovalRow>();

    /// <summary>API-20 / API-21 (ADR-SAL-001 §2): the request commands' own attempt records (append-only).</summary>
    internal DbSet<RequestAttemptRow> RequestAttempts => Set<RequestAttemptRow>();

    /// <summary>S5 API-32 (Fatura çekirdeği 1): the invoice drafts, their share lines and the invoice commands' attempts.</summary>
    internal DbSet<InvoiceRow> Invoices => Set<InvoiceRow>();

    internal DbSet<InvoiceLineRow> InvoiceLines => Set<InvoiceLineRow>();

    internal DbSet<InvoiceAttemptRow> InvoiceAttempts => Set<InvoiceAttemptRow>();

    /// <summary>API-35: the append-only official match of an approved invoice.</summary>
    internal DbSet<InvoiceMatchRow> InvoiceMatches => Set<InvoiceMatchRow>();

    /// <summary>API-36: the finalisation and Finance hand-off ledger (one row per finalised invoice).</summary>
    internal DbSet<InvoiceFinalizationRow> InvoiceFinalizations => Set<InvoiceFinalizationRow>();

    /// <summary>API-36: the Sales transactional outbox (append-only).</summary>
    internal DbSet<SalesOutboxRow> OutboxMessages => Set<SalesOutboxRow>();

    /// <summary>API-07 (SAT-D153…D162): the single-shipment risk exceptions (the decision is the only change).</summary>
    internal DbSet<ShipmentRiskExceptionRow> ShipmentRiskExceptions => Set<ShipmentRiskExceptionRow>();

    /// <summary>API-07 (ADR-011 §2): the risk exception commands' own attempt records (append-only).</summary>
    internal DbSet<ShipmentRiskExceptionAttemptRow> ShipmentRiskExceptionAttempts => Set<ShipmentRiskExceptionAttemptRow>();

    /// <summary>LOJ-D19, SAT-D285: the append-only mirror of the Logistics usages of the single-shipment risk exceptions.</summary>
    internal DbSet<ShipmentRiskExceptionUsageRow> ShipmentRiskExceptionUsages => Set<ShipmentRiskExceptionUsageRow>();

    /// <summary>API-40 (SAT-D288…SAT-D294): the recorded customer return invoices (the approval axis is the only change).</summary>
    internal DbSet<CustomerReturnRow> CustomerReturns => Set<CustomerReturnRow>();

    /// <summary>API-40 (ADR-011 §2): the customer return commands' own attempt records (append-only).</summary>
    internal DbSet<CustomerReturnAttemptRow> CustomerReturnAttempts => Set<CustomerReturnAttemptRow>();

    /// <summary>S-11 (SAT-D28, NS-13): the sales contracts (the discount decision is the only change).</summary>
    internal DbSet<ContractRow> Contracts => Set<ContractRow>();

    /// <summary>S-11 (ADR-011 §2): the contract commands' own attempt records (append-only).</summary>
    internal DbSet<ContractAttemptRow> ContractAttempts => Set<ContractAttemptRow>();

    /// <summary>WP13 (YOL-D11): the customers' signed approval records of sales orders (the file stays in the Document Vault).</summary>
    internal DbSet<OrderSignedApprovalRow> OrderSignedApprovals => Set<OrderSignedApprovalRow>();

    /// <summary>WP13 (ADR-011 §2–§8): the signed approval commands' attempt records.</summary>
    internal DbSet<OrderSignedApprovalAttemptRow> OrderSignedApprovalAttempts => Set<OrderSignedApprovalAttemptRow>();

    /// <summary>F2 (SAT-D309/D312, LOJ-D9/D12): the subcontract service invoice drafts keyed by the delivery weighing.</summary>
    internal DbSet<SubcontractServiceInvoiceRow> SubcontractServiceInvoices => Set<SubcontractServiceInvoiceRow>();

    internal DbSet<SubcontractServiceInvoiceLineRow> SubcontractServiceInvoiceLines => Set<SubcontractServiceInvoiceLineRow>();

    /// <summary>F2 (ADR-011 §2): the subcontract service invoice command's own attempt records (append-only).</summary>
    internal DbSet<SubcontractServiceInvoiceAttemptRow> SubcontractServiceInvoiceAttempts => Set<SubcontractServiceInvoiceAttemptRow>();

    /// <summary>
    /// CK_DraftRiskWarnings_Facts (F-018 / plan S1, ASSUMPTION-SAT-RISK-1/-4): a warning is recorded by a submit or an approve
    /// only; its outcome is Over (1) with the category OverLimit (1), or Unavailable (2) with CreditLimitNotSet (2) or
    /// SourceUnavailable (3); the smallest version a submit can produce is 2 (a draft created with its lines, then submitted).
    /// </summary>
    internal const string DraftRiskWarningFactsConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [DraftVersion] >= 2 AND [Revision] >= 0 "
        + "AND [Command] IN (N'" + SalesDraftCommands.SubmitV1 + "', N'" + SalesDraftCommands.ApproveV1 + "') "
        + "AND (([Outcome] = 1 AND [Category] = 1) OR ([Outcome] = 2 AND [Category] IN (2, 3))) "
        + "AND LEN([RecordedBy]) > 0 AND LEN([RiskSourceContract]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_ShipmentRiskExceptions_Decision (SAT-D153/D160): Requested (1) carries no decision and no validity date; Approved (2) a
    /// decision without a reason and with its business date; Rejected (3) a decision with a non-blank reason and no validity date;
    /// Withdrawn (4, EK56 SAT-D286) no decision and no validity date, after one transition.
    /// </summary>
    internal const string ShipmentRiskExceptionDecisionConstraint =
        "([State] = 1 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ValidOn] IS NULL AND [Version] >= 1) "
        + "OR ([State] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL "
        + "AND [ValidOn] IS NOT NULL AND [Version] >= 2) "
        + "OR ([State] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL "
        + "AND LEN([RejectionReason]) > 0 AND [ValidOn] IS NULL AND [Version] >= 2) "
        + "OR ([State] = 4 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL AND [ValidOn] IS NULL AND [Version] >= 2)";

    /// <summary>CK_ShipmentRiskExceptions_State: the stored axis (Requested, Approved, Rejected, Withdrawn).</summary>
    internal const string ShipmentRiskExceptionStateConstraint = "[State] IN (1, 2, 3, 4)";

    /// <summary>CK_ShipmentRiskExceptions_MakerChecker (SAT-D153/D159): the decider is never the requester, compared ordinally.</summary>
    internal const string ShipmentRiskExceptionMakerCheckerConstraint =
        "[DecidedBy] IS NULL OR [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2";

    /// <summary>
    /// TR_ShipmentRiskExceptions_Guard (API-07): a decided exception and the request facts are immutable, the version moves by
    /// exactly one and no row is deleted (THROW 51252). Declared so EF Core does not use OUTPUT without INTO on this table.
    /// </summary>
    internal const string ShipmentRiskExceptionGuardTrigger = "TR_ShipmentRiskExceptions_Guard";

    /// <summary>TR_ShipmentRiskExceptionAttempts_Guard (API-07): an attempt row is append-only (THROW 51253).</summary>
    internal const string ShipmentRiskExceptionAttemptGuardTrigger = "TR_ShipmentRiskExceptionAttempts_Guard";

    /// <summary>TR_ShipmentRiskExceptionUsages_Guard (LOJ-D19): a mirrored usage row is append-only (THROW 51487; Down guard 51488).</summary>
    internal const string ShipmentRiskExceptionUsageGuardTrigger = "TR_ShipmentRiskExceptionUsages_Guard";

    /// <summary>CK_ShipmentRiskExceptionUsages_Kind (SAT-D285): consumed (1) or dropped by the shipment's cancellation (2).</summary>
    internal const string ShipmentRiskExceptionUsageKindConstraint = "[Kind] IN (1, 2)";

    /// <summary>The longest Work outbox source name a mirrored usage keeps (the inbox source name's bound).</summary>
    internal const int ShipmentRiskExceptionUsageSourceNameLength = 64;

    /// <summary>UX_ShipmentRiskExceptions_PendingShipment (SAT-D154): at most one pending exception per shipment of an order.</summary>
    internal const string PendingShipmentRiskExceptionFilter = "[State] = 1";

    /// <summary>CK_ShipmentRiskExceptionAttempts_Command: only the risk exception's own versioned commands record here.</summary>
    internal const string ShipmentRiskExceptionAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesRiskExceptionCommands.RequestV1 + "', N'" + SalesRiskExceptionCommands.ApproveV1 + "', N'"
        + SalesRiskExceptionCommands.RejectV1 + "', N'" + SalesRiskExceptionCommands.WithdrawV1 + "')";

    /// <summary>CK_ShipmentRiskExceptionAttempts_Outcome: a recorded attempt names its exception; a refusal carries its JSON.</summary>
    internal const string ShipmentRiskExceptionAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [ExceptionId] IS NOT NULL AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND [ExceptionId] IS NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>
    /// CK_CustomerReturns_Facts (API-40, SAT-D290): the facts follow the state exactly — Draft (1) none; PendingApproval (2) the
    /// submission; Approved (3) and the approval; Finalized (4) and the finalisation with its place among the invoice's finalised
    /// returns; Rejected (5) the submission and the rejection, never an approval; Cancelled (6) the cancellation, with or without a
    /// submission, never an approval (SAT-D290 (2, 3)). A reason, when present, is not blank. The version is at least the state's
    /// lowest reachable version (<see cref="SalesCustomerReturn.MinimumVersion"/>).
    /// </summary>
    internal const string CustomerReturnFactsConstraint =
        "(" + CustomerReturnNoRejection + " AND " + CustomerReturnNoCancellation + " AND " + CustomerReturnNoFinanceClosure
        + " AND (([State] = 1 AND [SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL "
        + "AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 1) "
        + "OR ([State] = 2 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL "
        + "AND [FinalizationSequence] IS NULL AND [Version] >= 2) "
        + "OR ([State] = 3 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NULL "
        + "AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND [Version] >= 3) "
        + "OR ([State] = 4 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NOT NULL "
        + "AND LEN([FinalizedBy]) > 0 AND [FinalizedAtUtc] IS NOT NULL AND [FinalizationSequence] >= 1 AND [Version] >= 4))) "
        + "OR ([State] = 5 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL "
        + "AND [FinalizationSequence] IS NULL AND [RejectedBy] IS NOT NULL AND LEN([RejectedBy]) > 0 AND [RejectedAtUtc] IS NOT NULL "
        + "AND ([RejectionReason] IS NULL OR LEN([RejectionReason]) > 0) AND " + CustomerReturnNoCancellation + " AND "
        + CustomerReturnNoFinanceClosure + " AND [Version] >= 3) "
        + "OR ([State] = 6 AND (([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) "
        + "OR ([SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL)) "
        + "AND [ApprovedBy] IS NULL AND [ApprovedAtUtc] IS NULL AND [FinalizedBy] IS NULL AND [FinalizedAtUtc] IS NULL "
        + "AND [FinalizationSequence] IS NULL AND " + CustomerReturnNoRejection + " AND [CancelledBy] IS NOT NULL "
        + "AND LEN([CancelledBy]) > 0 AND [CancelledAtUtc] IS NOT NULL "
        + "AND ([CancellationReason] IS NULL OR LEN([CancellationReason]) > 0) AND " + CustomerReturnNoFinanceClosure + " AND [Version] >= 2) "
        // KT-16: Approved's facts plus the Finance refusal closure (closer, time, non-blank reason, Finance refusal id and code).
        + "OR ([State] = 7 AND [SubmittedBy] IS NOT NULL AND LEN([SubmittedBy]) > 0 AND [SubmittedAtUtc] IS NOT NULL "
        + "AND [ApprovedBy] IS NOT NULL AND LEN([ApprovedBy]) > 0 AND [ApprovedAtUtc] IS NOT NULL AND [FinalizedBy] IS NULL "
        + "AND [FinalizedAtUtc] IS NULL AND [FinalizationSequence] IS NULL AND " + CustomerReturnNoRejection + " AND "
        + CustomerReturnNoCancellation + " AND [FinanceClosedBy] IS NOT NULL AND LEN([FinanceClosedBy]) > 0 "
        + "AND [FinanceClosedAtUtc] IS NOT NULL AND [FinanceClosureReason] IS NOT NULL AND LEN([FinanceClosureReason]) > 0 "
        + "AND [FinanceRefusalId] IS NOT NULL AND [FinanceRefusalId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [FinanceRefusalCode] IS NOT NULL AND LEN([FinanceRefusalCode]) > 0 AND [Version] >= 4)";

    private const string CustomerReturnNoFinanceClosure =
        "[FinanceClosedBy] IS NULL AND [FinanceClosedAtUtc] IS NULL AND [FinanceClosureReason] IS NULL "
        + "AND [FinanceRefusalId] IS NULL AND [FinanceRefusalCode] IS NULL";

    private const string CustomerReturnNoRejection =
        "[RejectedBy] IS NULL AND [RejectedAtUtc] IS NULL AND [RejectionReason] IS NULL";

    private const string CustomerReturnNoCancellation =
        "[CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL";

    /// <summary>
    /// CK_CustomerReturns_MakerChecker (SAT-D290): neither the approver nor the rejecter is the preparer or the submitter, compared
    /// ordinally.
    /// </summary>
    internal const string CustomerReturnMakerCheckerConstraint =
        "([ApprovedBy] IS NULL OR ([ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [ApprovedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) "
        + "AND ([RejectedBy] IS NULL OR ([RejectedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [RejectedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)) "
        // KT-16: the Finance refusal closer is none of the preparer, the submitter and the approver.
        + "AND ([FinanceClosedBy] IS NULL OR ([FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [FinanceClosedBy] COLLATE Latin1_General_100_BIN2 <> [ApprovedBy] COLLATE Latin1_General_100_BIN2))";

    /// <summary>CK_CustomerReturns_Rate (SAT-D289 (1)): a TL return carries no rate; a foreign-currency return all three facts and TL totals.</summary>
    internal const string CustomerReturnRateConstraint =
        "([ExchangeRate] IS NULL AND [FunctionalCurrencyId] IS NULL AND [FunctionalScale] IS NULL AND [FunctionalNetAmount] IS NULL "
        + "AND [FunctionalVatAmount] IS NULL AND [FunctionalWithholdingAmount] IS NULL AND [FunctionalLineTotalAmount] IS NULL) "
        + "OR ([ExchangeRate] > 0 AND [FunctionalCurrencyId] IS NOT NULL AND [FunctionalCurrencyId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [FunctionalScale] >= 0 AND [FunctionalScale] <= 8 AND [FunctionalNetAmount] IS NOT NULL AND [FunctionalVatAmount] IS NOT NULL "
        + "AND [FunctionalWithholdingAmount] IS NOT NULL AND [FunctionalLineTotalAmount] IS NOT NULL)";

    /// <summary>UX_CustomerReturns_FinalizationSequence (SAT-D292 (6)): a finalised return's place among its invoice's finalised returns.</summary>
    internal const string CustomerReturnFinalizationSequenceFilter = "[FinalizationSequence] IS NOT NULL";

    /// <summary>
    /// TR_CustomerReturns_Guard (API-40, SAT-D290): the header, the customer's document and the lines are immutable, the state takes
    /// one allowed step (<see cref="SalesCustomerReturnRows.IsStep"/>), the version moves by exactly one, and no row is deleted (THROW 51255). Declared so EF Core does not use OUTPUT without INTO.
    /// </summary>
    internal const string CustomerReturnGuardTrigger = "TR_CustomerReturns_Guard";

    /// <summary>TR_CustomerReturnAttempts_Guard (API-40): an attempt row is append-only (THROW 51256).</summary>
    internal const string CustomerReturnAttemptGuardTrigger = "TR_CustomerReturnAttempts_Guard";

    /// <summary>CK_CustomerReturnAttempts_Command: only the customer return's own versioned commands record here.</summary>
    internal const string CustomerReturnAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesCustomerReturnCommands.CreateV1 + "', N'" + SalesCustomerReturnCommands.SubmitV1 + "', N'"
        + SalesCustomerReturnCommands.ApproveV1 + "', N'" + SalesCustomerReturnCommands.FinalizeV1 + "', N'"
        + SalesCustomerReturnCommands.RejectV1 + "', N'" + SalesCustomerReturnCommands.CancelV1 + "', N'"
        + SalesCustomerReturnCommands.CloseAfterFinanceRefusalV1 + "')";

    /// <summary>CK_CustomerReturnAttempts_Outcome: a recorded attempt names its return; a refusal carries its JSON.</summary>
    internal const string CustomerReturnAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [CustomerReturnId] IS NOT NULL AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND [CustomerReturnId] IS NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>
    /// CK_Contracts_State (S-11, NS-13, SAT-D346): a contract whose discount needed no approval is Active (1 → no decision); one
    /// that needed approval is PendingDiscountApproval (1) with no decision, Active (2) with a decision without a reason, or
    /// DiscountRejected (3) with a decision and a non-blank reason. A decided contract is at least version 2.
    /// </summary>
    internal const string ContractStateConstraint =
        "([DiscountApprovalRequired] = 0 AND [State] = 2 AND " + ContractNoDecision + " AND [Version] >= 1) "
        + "OR ([DiscountApprovalRequired] = 1 AND [State] = 1 AND " + ContractNoDecision + " AND [Version] >= 1) "
        + "OR ([DiscountApprovalRequired] = 1 AND [State] = 2 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NULL AND [Version] >= 2) "
        + "OR ([DiscountApprovalRequired] = 1 AND [State] = 3 AND [DecidedBy] IS NOT NULL AND LEN([DecidedBy]) > 0 "
        + "AND [DecidedAtUtc] IS NOT NULL AND [RejectionReason] IS NOT NULL AND LEN([RejectionReason]) > 0 AND [Version] >= 2)";

    private const string ContractNoDecision = "[DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [RejectionReason] IS NULL";

    /// <summary>CK_Contracts_MakerChecker (NS-13): the discount approver or rejecter is never the creator, compared ordinally.</summary>
    internal const string ContractMakerCheckerConstraint =
        "[DecidedBy] IS NULL OR [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2";

    /// <summary>
    /// CK_Contracts_DiscountLimit (SAT-D346): the limit snapshot is null (not configured) or a percent between 0 and 100.
    /// </summary>
    internal const string ContractDiscountLimitConstraint =
        "[DiscountLimitPercent] IS NULL OR ([DiscountLimitPercent] >= 0 AND [DiscountLimitPercent] <= 100)";

    /// <summary>
    /// CK_Contracts_Validity (SAT-D362): the end date is optional — null is an open-ended contract — and never before the start.
    /// </summary>
    internal const string ContractValidityConstraint = "[ValidThrough] IS NULL OR [ValidThrough] >= [ValidFrom]";

    /// <summary>
    /// TR_Contracts_Guard (S-11): the contract facts are immutable, the state takes the one discount decision (1 → 2 | 3), the
    /// version moves by exactly one and no row is deleted (THROW 51474). Declared so EF Core does not use OUTPUT without INTO.
    /// </summary>
    internal const string ContractGuardTrigger = "TR_Contracts_Guard";

    /// <summary>TR_ContractAttempts_Guard (S-11): an attempt row is append-only (THROW 51472).</summary>
    internal const string ContractAttemptGuardTrigger = "TR_ContractAttempts_Guard";

    /// <summary>CK_ContractAttempts_Command: only the contract's own versioned commands record here.</summary>
    internal const string ContractAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesContractCommands.CreateV1 + "', N'" + SalesContractCommands.ApproveDiscountV1 + "', N'"
        + SalesContractCommands.RejectDiscountV1 + "')";

    /// <summary>
    /// CK_ContractAttempts_Outcome: a recorded attempt names its contract; a refusal carries its JSON and names the contract whose
    /// discount decision it refused (only a decision records a terminal refusal; a refused create records nothing).
    /// </summary>
    internal const string ContractAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [ContractId] IS NOT NULL AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND [ContractId] IS NOT NULL AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1 "
        + "AND [CommandName] <> N'" + SalesContractCommands.CreateV1 + "')";

    /// <summary>
    /// TR_OrderSignedApprovals_Guard (WP13): the record's facts never change; the only change is Active (1) → Passive (2) once, with the
    /// version moving 1 → 2 and the deactivation facts set; no row is deleted (THROW 52261). Declared so EF Core does not use OUTPUT
    /// without INTO.
    /// </summary>
    internal const string OrderSignedApprovalGuardTrigger = "TR_OrderSignedApprovals_Guard";

    /// <summary>TR_OrderSignedApprovalAttempts_Guard (WP13): an attempt row is append-only (THROW 52262).</summary>
    internal const string OrderSignedApprovalAttemptGuardTrigger = "TR_OrderSignedApprovalAttempts_Guard";

    /// <summary>
    /// CK_OrderSignedApprovals_State (WP13): an active record carries no deactivation facts (version 1); a passive one carries them
    /// (version 2) — a withdrawal with its reason and no successor, a supersession with its successor and no reason.
    /// </summary>
    internal const string OrderSignedApprovalStateConstraint =
        "([State] = 1 AND [Version] = 1 AND [DeactivationKind] IS NULL AND [DeactivatedBy] IS NULL AND [DeactivatedAtUtc] IS NULL "
        + "AND [DeactivationReason] IS NULL AND [SupersededById] IS NULL) "
        + "OR ([State] = 2 AND [Version] = 2 AND [DeactivationKind] IS NOT NULL AND [DeactivatedBy] IS NOT NULL AND LEN([DeactivatedBy]) > 0 AND [DeactivatedAtUtc] IS NOT NULL "
        + "AND (([DeactivationKind] = 1 AND [DeactivationReason] IS NOT NULL AND LEN([DeactivationReason]) > 0 AND [SupersededById] IS NULL) "
        + "OR ([DeactivationKind] = 2 AND [DeactivationReason] IS NULL AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id])))";

    /// <summary>CK_OrderSignedApprovals_Document (WP13): a pinned vault version (≥ 1) and a lowercase SHA-256 hex digest.</summary>
    internal const string OrderSignedApprovalDocumentConstraint =
        "[DocumentId] <> '00000000-0000-0000-0000-000000000000' AND [DocumentVersionNo] >= 1 AND LEN([DocumentSha256]) = 64 "
        + "AND [DocumentSha256] NOT LIKE '%[^0-9a-f]%' COLLATE Latin1_General_100_BIN2";

    /// <summary>UX_OrderSignedApprovals_Active (WP13): at most one active signed approval per order.</summary>
    internal const string OrderSignedApprovalActiveFilter = "[State] = 1";

    /// <summary>CK_OrderSignedApprovalAttempts_Command (WP13): only the signed approval's own versioned commands record here.</summary>
    internal const string OrderSignedApprovalAttemptCommandConstraint =
        "[CommandName] IN (N'" + SalesOrderSignedApprovalCommands.RecordV1 + "', N'" + SalesOrderSignedApprovalCommands.DeactivateV1 + "')";

    /// <summary>CK_OrderSignedApprovalAttempts_Outcome (WP13): a recorded attempt has no refusal; a refusal carries its JSON.</summary>
    internal const string OrderSignedApprovalAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [RefusalJson] IS NULL) OR ([Outcome] = 2 AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>UX_InvoiceLines_ActiveShipment (AT-055, SAT-D94): a shipment is on at most one active invoice line.</summary>
    internal const string ActiveInvoiceShipmentFilter = "[ReleasedAtUtc] IS NULL AND [ShipmentId] IS NOT NULL";

    /// <summary>
    /// B2c-3: an invoice line has exactly one source — a shipment share (all four dispatch facts, no service unit flag) or a service
    /// (HZM) order line (no dispatch fact, no kg information, the service unit flag set).
    /// </summary>
    internal const string InvoiceLineSourceConstraint =
        "([ShipmentId] IS NOT NULL AND [DispatchNoteId] IS NOT NULL AND [DispatchNoteNumber] IS NOT NULL AND [NoteLineNo] IS NOT NULL "
        + "AND [ServiceUnitIsKilogram] IS NULL) OR ([ShipmentId] IS NULL AND [DispatchNoteId] IS NULL AND [DispatchNoteNumber] IS NULL "
        + "AND [NoteLineNo] IS NULL AND [TheoreticalKg] IS NULL AND [ActualKg] IS NULL AND [ServiceUnitIsKilogram] IS NOT NULL)";

    /// <summary>CK_Invoices_Rate (SAT-D172): a TL invoice carries no rate; a foreign-currency invoice all five rate facts.</summary>
    internal const string InvoiceRateConstraint =
        "([ExchangeRate] IS NULL AND [RateDay] IS NULL AND [RateBulletinDate] IS NULL AND [FunctionalCurrencyId] IS NULL "
        + "AND [FunctionalScale] IS NULL) OR ([ExchangeRate] > 0 AND [RateDay] IS NOT NULL AND [RateBulletinDate] IS NOT NULL "
        + "AND [FunctionalCurrencyId] IS NOT NULL AND [FunctionalCurrencyId] <> [CurrencyId] AND [FunctionalScale] >= 0 "
        + "AND [FunctionalScale] <= 8)";

    /// <summary>CK_InvoiceLines_Functional (EK42): the three TL amounts are present together or not at all.</summary>
    internal const string InvoiceLineFunctionalConstraint =
        "([FunctionalNetAmount] IS NULL AND [FunctionalVatAmount] IS NULL AND [FunctionalWithholdingAmount] IS NULL "
        + "AND [FunctionalAdjusted] IS NULL AND [FunctionalNeedsReview] = 0) OR ([FunctionalNetAmount] IS NOT NULL "
        + "AND [FunctionalVatAmount] IS NOT NULL AND [FunctionalWithholdingAmount] IS NOT NULL)";

    /// <summary>CK_InvoiceAttempts_Outcome: the request attempt's outcome rule for invoices.</summary>
    internal const string InvoiceAttemptOutcomeConstraint =
        "([Outcome] = 1 AND [InvoiceId] IS NOT NULL AND [RefusalJson] IS NULL) "
        + "OR ([Outcome] = 2 AND [RefusalJson] IS NOT NULL AND ISJSON([RefusalJson]) = 1)";

    /// <summary>CK_InvoiceAttempts_Command: only the invoice's own versioned commands record here.</summary>
    internal const string InvoiceAttemptCommandConstraint = "[CommandName] IN (N'" + SalesInvoiceCommands.CreateV1 + "', N'"
        + SalesInvoiceCommands.SubmitV1 + "', N'" + SalesInvoiceCommands.ApproveV1 + "', N'" + SalesInvoiceCommands.RejectV1 + "', N'"
        + SalesInvoiceCommands.CancelV1 + "', N'" + SalesInvoiceCommands.MatchV1 + "', N'" + SalesInvoiceCommands.FinalizeV1 + "', N'"
        + SalesInvoiceCommands.ResendFinanceV1 + "')";

    /// <summary>CK_Invoices_State (API-33/36): Draft 1, PendingApproval 2, Approved 3, Rejected 4, Cancelled 5, Finalized 6.</summary>
    internal const string InvoiceStateConstraint = "[State] IN (1, 2, 3, 4, 5, 6, 7)";

    /// <summary>F2: a subcontract service invoice is recorded as a Draft (1) only in this slice; a later state is a declared widening.</summary>
    internal const string SubcontractServiceInvoiceStateConstraint = "[State] IN (1,2,3,4,5,6,7)";

    /// <summary>F2 (LOJ-D9): the billed weighing carries a positive revision and instruction version and its verbatim net kg text.</summary>
    internal const string SubcontractServiceInvoiceSourceConstraint =
        "[WeighingRevision] >= 1 AND [InstructionVersion] >= 1 AND LEN([NetKgText]) > 0";

    /// <summary>F2: the attempt names the one create command it records.</summary>
    internal const string SubcontractServiceInvoiceAttemptCommandConstraint =
        "[CommandName] = N'" + SalesSubcontractServiceInvoiceCommands.CreateV1 + "'";

    /// <summary>
    /// CK_Invoices_Decision (API-33): the decision facts match the state — a draft carries none; a pending invoice its submission; an
    /// approved invoice the submission and the approver (no reason); a rejected one the submission and the rejecter; a cancelled one
    /// its cancellation (and the submission only when it had been submitted) and no decision. The submission pair is all or none.
    /// </summary>
    internal const string InvoiceDecisionConstraint =
        "(([SubmittedBy] IS NULL AND [SubmittedAtUtc] IS NULL) OR ([SubmittedBy] IS NOT NULL AND [SubmittedAtUtc] IS NOT NULL)) AND ("
        + "([State] = 1 AND [SubmittedBy] IS NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL "
        + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) "
        + "OR ([State] = 2 AND [SubmittedBy] IS NOT NULL AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL "
        + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) "
        + "OR ([State] IN (3, 6) AND [SubmittedBy] IS NOT NULL AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL "
        + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) "
        + "OR ([State] = 4 AND [SubmittedBy] IS NOT NULL AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL "
        + "AND [CancelledBy] IS NULL AND [CancelledAtUtc] IS NULL AND [CancellationReason] IS NULL) "
        + "OR ([State] = 5 AND [DecidedBy] IS NULL AND [DecidedAtUtc] IS NULL AND [DecisionReason] IS NULL "
        + "AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL) "
        + "OR ([State] = 7 AND [SubmittedBy] IS NOT NULL AND [DecidedBy] IS NOT NULL AND [DecidedAtUtc] IS NOT NULL AND [DecisionReason] IS NULL "
        + "AND [CancelledBy] IS NOT NULL AND [CancelledAtUtc] IS NOT NULL AND [CancellationReason] IS NOT NULL AND LEN([CancellationReason]) > 0))";

    /// <summary>
    /// CK_Invoices_MakerChecker (SAT-D88/D204): the approver or rejecter is neither the preparer nor the submitter — compared on
    /// the binary collation, like every actor-id maker-checker rule.
    /// </summary>
    internal const string InvoiceMakerCheckerConstraint =
        "[DecidedBy] IS NULL OR ([DecidedBy] COLLATE Latin1_General_100_BIN2 <> [CreatedBy] COLLATE Latin1_General_100_BIN2 "
        + "AND [DecidedBy] COLLATE Latin1_General_100_BIN2 <> [SubmittedBy] COLLATE Latin1_General_100_BIN2)";

    /// <summary>CK_Invoices_Reasons: free-text reasons are never blank text.</summary>
    internal const string InvoiceReasonsConstraint =
        "([DecisionReason] IS NULL OR LEN([DecisionReason]) > 0) AND ([CancellationReason] IS NULL OR LEN([CancellationReason]) > 0) "
        + "AND ([SubmittedBy] IS NULL OR LEN([SubmittedBy]) > 0) AND ([DecidedBy] IS NULL OR LEN([DecidedBy]) > 0) "
        + "AND ([CancelledBy] IS NULL OR LEN([CancelledBy]) > 0)";

    /// <summary>TR_InvoiceFinalizations_Guard (API-36): the finalisation facts are immutable; the ledger only moves forward (THROW 51232).</summary>
    internal const string InvoiceFinalizationGuardTrigger = "TR_InvoiceFinalizations_Guard";

    /// <summary>TR_OutboxMessages_Guard (API-36): an outbox message is append-only (THROW 51233).</summary>
    internal const string SalesOutboxGuardTrigger = "TR_OutboxMessages_Guard";

    /// <summary>CK_InvoiceFinalizations_Ledger (API-36): Waiting has no admission time; Admitted has one and at least one attempt.</summary>
    internal const string InvoiceFinalizationLedgerConstraint =
        "[AttemptCount] >= 0 AND (([AttemptCount] = 0 AND [LastAttemptAtUtc] IS NULL) OR ([AttemptCount] > 0 AND [LastAttemptAtUtc] IS NOT NULL)) "
        + "AND (([FinanceStatus] = 1 AND [AdmittedAtUtc] IS NULL) OR ([FinanceStatus] = 2 AND [AdmittedAtUtc] IS NOT NULL AND [AttemptCount] >= 1))";

    /// <summary>TR_Invoices_Guard: a decided or cancelled invoice and the header facts are immutable (THROW 51223).</summary>
    internal const string InvoiceGuardTrigger = "TR_Invoices_Guard";

    /// <summary>TR_InvoiceLines_Guard: the lines of a non-draft invoice are immutable but for their release stamp (THROW 51224).</summary>
    internal const string InvoiceLineGuardTrigger = "TR_InvoiceLines_Guard";

    /// <summary>
    /// AK-4 / SAT-D473: a kg invoice line carries no kg information; a piece line always carries its positive scale (actual) kg and
    /// its positive theoretical kg only when the order line had a kg/unit pinned at approval (none: theoretical stays NULL).
    /// Every branch is IS NOT NULL-guarded so no half fact passes as UNKNOWN.
    /// </summary>
    internal const string InvoiceLineKilogramInformationConstraint =
        "([TheoreticalKg] IS NULL AND [ActualKg] IS NULL) OR ([ActualKg] IS NOT NULL AND [ActualKg] > 0 AND ([TheoreticalKg] IS NULL OR [TheoreticalKg] > 0))";

    /// <summary>API-35: the match row is append-only; the trigger refuses every UPDATE and DELETE (THROW 51226).</summary>
    internal const string InvoiceMatchGuardTrigger = "TR_InvoiceMatches_Guard";
    // Legacy matches remain readable; a new match must carry the approved owner's complete proof in application/domain code.
    internal const string InvoiceMatchSourceProofConstraint = "([OfficialInvoiceDate] IS NULL AND [OfficialSourceProofJson] IS NULL) OR "
        + "(CASE WHEN [OfficialInvoiceDate] > '0001-01-01' AND [OfficialSourceProofJson] IS NOT NULL "
        + "AND ISJSON([OfficialSourceProofJson]) = 1 "
        + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([OfficialSourceProofJson], '$.companyId')) = [CompanyId] "
        + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([OfficialSourceProofJson], '$.invoiceId')) <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN(JSON_VALUE([OfficialSourceProofJson], '$.version')) BETWEEN 1 AND 128 "
        + "AND TRY_CONVERT(datetimeoffset, JSON_VALUE([OfficialSourceProofJson], '$.approvedAtUtc')) > '0001-01-01' "
        + "AND ((JSON_VALUE([OfficialSourceProofJson], '$.sourceKind') = 'manual' "
        + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([OfficialSourceProofJson], '$.pdfDocumentId')) <> '00000000-0000-0000-0000-000000000000' "
        + "AND TRY_CONVERT(int, JSON_VALUE([OfficialSourceProofJson], '$.pdfDocumentVersionNo')) > 0 "
        + "AND LEN(JSON_VALUE([OfficialSourceProofJson], '$.pdfSha256')) = 64 "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.pdfSha256') COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-fA-F]%' "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.sourceBatchId') IS NULL "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.sourceChecksum') IS NULL "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.hasPendingManual') = 'false') "
        + "OR (JSON_VALUE([OfficialSourceProofJson], '$.sourceKind') = 'approved-import' "
        + "AND TRY_CONVERT(uniqueidentifier, JSON_VALUE([OfficialSourceProofJson], '$.sourceBatchId')) <> '00000000-0000-0000-0000-000000000000' "
        + "AND LEN(JSON_VALUE([OfficialSourceProofJson], '$.sourceChecksum')) = 64 "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.sourceChecksum') COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9a-fA-F]%' "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.pdfDocumentId') IS NULL "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.pdfDocumentVersionNo') IS NULL "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.pdfSha256') IS NULL "
        + "AND JSON_VALUE([OfficialSourceProofJson], '$.hasPendingManual') IN ('true', 'false'))) THEN 1 ELSE 0 END = 1)";

    /// <summary>
    /// CK_InvoiceMatches_Amounts (SAT-D229, SAT-D106; SAT-D241): the payable, VAT and withholding differences all within the tolerance —
    /// no approver; any one beyond it — an approver and a reason. A match recorded before SAT-D241 has no VAT/withholding columns (NULL)
    /// and is measured on the payable difference alone, as it was.
    /// </summary>
    internal const string InvoiceMatchAmountsConstraint =
        "[Difference] >= 0 AND [Tolerance] >= 0 AND [InvoiceAmount] >= 0 AND [OfficialAmount] >= 0 AND ([Difference] = ABS([InvoiceAmount] - [OfficialAmount])) "
        + "AND (([Difference] <= [Tolerance] AND ISNULL([VatDifference], 0) <= [Tolerance] AND ISNULL([WithholdingDifference], 0) <= [Tolerance] "
        + "AND [DifferenceApprovedBy] IS NULL AND [DifferenceReason] IS NULL) "
        + "OR (([Difference] > [Tolerance] OR ISNULL([VatDifference], 0) > [Tolerance] OR ISNULL([WithholdingDifference], 0) > [Tolerance]) "
        + "AND [DifferenceApprovedBy] IS NOT NULL AND [DifferenceReason] IS NOT NULL))";

    /// <summary>
    /// CK_InvoiceMatches_TaxAmounts (SAT-D241): the VAT and withholding comparison is all-or-nothing — six NULLs (a match recorded before
    /// SAT-D241) or six non-negative amounts whose differences are the exact absolute differences. The second branch names every column
    /// IS NOT NULL because a CHECK accepts UNKNOWN: without it a partly filled row would pass.
    /// </summary>
    internal const string InvoiceMatchTaxAmountsConstraint =
        "([InvoiceVatAmount] IS NULL AND [OfficialVatAmount] IS NULL AND [VatDifference] IS NULL AND [InvoiceWithholdingAmount] IS NULL "
        + "AND [OfficialWithholdingAmount] IS NULL AND [WithholdingDifference] IS NULL) "
        + "OR ([InvoiceVatAmount] IS NOT NULL AND [OfficialVatAmount] IS NOT NULL AND [VatDifference] IS NOT NULL "
        + "AND [InvoiceWithholdingAmount] IS NOT NULL AND [OfficialWithholdingAmount] IS NOT NULL AND [WithholdingDifference] IS NOT NULL "
        + "AND [InvoiceVatAmount] >= 0 AND [OfficialVatAmount] >= 0 AND [InvoiceWithholdingAmount] >= 0 AND [OfficialWithholdingAmount] >= 0 "
        + "AND [VatDifference] = ABS([InvoiceVatAmount] - [OfficialVatAmount]) "
        + "AND [WithholdingDifference] = ABS([InvoiceWithholdingAmount] - [OfficialWithholdingAmount]))";

    /// <summary>UX_InvoiceAttempts_InvoiceId: a stored invoice is born from exactly one create attempt.</summary>
    internal const string InvoiceCreateAttemptFilter = "[InvoiceId] IS NOT NULL AND [CommandName] = N'" + SalesInvoiceCommands.CreateV1 + "'";

    /// <summary>CK_DraftRemainderChanges_Kind: a cancel carries no quantity; a revise carries a positive quantity and its text.</summary>
    internal const string RemainderKindConstraint =
        "([Kind] = 1 AND [RequestedQuantity] IS NULL AND [RequestedQuantityText] IS NULL) "
        + "OR ([Kind] = 2 AND [RequestedQuantity] > 0 AND [RequestedQuantityText] IS NOT NULL AND LEN([RequestedQuantityText]) > 0)";

    /// <summary>CK_DraftRemainderChanges_Floor: the owner's totals in their own order, a recorded shipment (a partly delivered line).</summary>
    internal const string RemainderFloorConstraint =
        "[DeliveredQuantity] >= 0 AND [DeliveredQuantity] <= [ShippedQuantity] AND [ShippedQuantity] <= [LoadedQuantity] AND [ShippedQuantity] > 0";

    /// <summary>
    /// CK_DraftRemainderDecisions_Outcome: an approval (2) carries the resulting quantity and the owner's totals read at the
    /// approval, no reason; a rejection (3) carries none of those and an optional non-blank reason.
    /// </summary>
    internal const string RemainderOutcomeConstraint =
        "([Outcome] = 2 AND [ResultQuantity] > 0 AND [ResultQuantityText] IS NOT NULL AND LEN([ResultQuantityText]) > 0 AND [Reason] IS NULL "
        + "AND [LoadedQuantity] IS NOT NULL AND [ShippedQuantity] IS NOT NULL AND [DeliveredQuantity] IS NOT NULL "
        + "AND [DeliveredQuantity] >= 0 AND [DeliveredQuantity] <= [ShippedQuantity] AND [ShippedQuantity] <= [LoadedQuantity] AND [ResultQuantity] >= [LoadedQuantity]) "
        + "OR ([Outcome] = 3 AND [ResultQuantity] IS NULL AND [ResultQuantityText] IS NULL AND [LoadedQuantity] IS NULL AND [ShippedQuantity] IS NULL "
        + "AND [DeliveredQuantity] IS NULL AND ([Reason] IS NULL OR LEN([Reason]) > 0))";

    /// <summary>
    /// CK_Drafts_State: the kind is Order; the lifecycle is Draft (1) or, since DEC-SAL-005, Cancelled (2) or, since No 30 /
    /// SAT-D12, Closed (3) — and only an APPROVED order (approval state 3) is ever cancelled or closed; the revision is a counter.
    /// </summary>
    internal const string StateConstraint = "[Kind] = 1 AND [State] IN (1, 2, 3) AND [Revision] >= 0 AND ([State] = 1 OR [ApprovalState] = 3)";

    /// <summary>The CK_Drafts_State before No 30 (Draft or Cancelled); the force-closure migration's Down restores it.</summary>
    internal const string StateConstraintBeforeForceClose =
        "[Kind] = 1 AND [State] IN (1, 2) AND [Revision] >= 0 AND ([State] = 1 OR [ApprovalState] = 3)";

    /// <summary>
    /// CK_DraftForceClosures_Identity: identities, the revision counter, the smallest version a closure can produce (create 1,
    /// one line 2, submit 3, approve 4, close 5) and non-blank texts.
    /// </summary>
    internal const string ForceClosureIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Revision] >= 0 AND [DraftVersion] >= 5 AND LEN([ClosedBy]) > 0 AND LEN([Reason]) > 0 "
        + "AND LEN([ImpactToken]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_DraftUserClosures_Identity: identities, the revision counter, the smallest version a user closure can produce (create
    /// 1, one line 2, submit 3, approve 4, close 5) and non-blank texts.
    /// </summary>
    internal const string UserClosureIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Revision] >= 0 AND [DraftVersion] >= 5 AND LEN([ClosedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_DraftCashConversions_Identity (SAT-D538): identities, the revision counter, the smallest version a conversion can produce
    /// (create 1, one line 2, submit 3, approve 4, convert 5) and non-blank texts.
    /// </summary>
    internal const string CashConversionIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [Revision] >= 0 AND [DraftVersion] >= 5 AND LEN([ConvertedBy]) > 0 AND LEN([Reason]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_DraftOverDeliveryApprovals_Identity: identities, the line position, the approval number, the basis revision, the smallest
    /// version an approval can produce (create 1, one line 2, submit 3, approve 4, approve the over-delivery 5) and non-blank texts.
    /// </summary>
    internal const string OverDeliveryApprovalIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [LineNo] >= 1 AND [ApprovalNo] >= 1 AND [BasisRevision] >= 0 "
        + "AND [DraftVersion] >= 5 AND LEN([Ordered]) > 0 AND LEN([ApprovedShipped]) > 0 AND LEN([ApprovedBy]) > 0 "
        + "AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_DraftLineClosures_Identity: identities, the line position, the basis revision, the band (SAT-D15 numbers Within 1 ... Block 4;
    /// a closure is never the block band), the smallest version a closure can produce (create 1, one line 2, submit 3, approve 4,
    /// close the line 5) and non-blank texts.
    /// </summary>
    internal const string LineClosureIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [LineNo] >= 1 AND [BasisRevision] >= 0 "
        + "AND [Band] BETWEEN 1 AND 3 AND [DraftVersion] >= 5 AND LEN([Ordered]) > 0 AND LEN([ShippedAtClosure]) > 0 "
        + "AND LEN([CancelledRemainder]) > 0 AND LEN([ClosedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// CK_DraftSourcePlanLines_Identity: identities, the line position, the smallest version a plan save can produce (create 1, one
    /// line 2, plan 3), non-negative parts, a locked (delivered) part below the line quantity (SAT-D253 (3)), the ONE equality of
    /// SAT-D252 (locked + stock + production + purchasing + subcontract = line quantity) and non-blank texts.
    /// </summary>
    internal const string SourcePlanLineIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [LineNo] >= 1 AND [DraftVersion] >= 3 "
        + "AND [LineQuantity] > 0 AND [LockedQuantity] >= 0 AND [StockQuantity] >= 0 AND [ProductionQuantity] >= 0 "
        + "AND [PurchasingQuantity] >= 0 AND [SubcontractQuantity] >= 0 AND [LockedQuantity] < [LineQuantity] "
        + "AND [LockedQuantity] + [StockQuantity] + [ProductionQuantity] + [PurchasingQuantity] + [SubcontractQuantity] = [LineQuantity] "
        + "AND LEN([SavedBy]) > 0 AND LEN([CorrelationId]) > 0";

    /// <summary>
    /// AK_DraftLines_LineIdentity: (company, draft, line position, line identity) of a draft line - the principal key of the
    /// line-identity foreign keys of the line-bound history rows.
    /// </summary>
    internal const string DraftLineIdentityKey = "AK_DraftLines_LineIdentity";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var company = modelBuilder.Entity<OrganizationCompanyReference>();
        company.ToTable("Companies", "organization", table => table.ExcludeFromMigrations());
        company.HasKey(x => x.Id);

        ConfigureDraftNumbers(modelBuilder);
        ConfigureDrafts(modelBuilder);
        ConfigureDraftLines(modelBuilder);
        ConfigureMarginCosts(modelBuilder);
        ConfigureKilogramsPerUnit(modelBuilder);
        ConfigureDraftDeliverySlices(modelBuilder);
        ConfigureDraftAttempts(modelBuilder);
        ConfigureDraftRevisions(modelBuilder);
        ConfigureDraftDeliverySchedules(modelBuilder);
        ConfigureDraftCancellations(modelBuilder);
        ConfigureDraftCustomerRejections(modelBuilder);
        ConfigureDraftRiskWarnings(modelBuilder);
        ConfigureDraftForceClosures(modelBuilder);
        ConfigureDraftUserClosures(modelBuilder);
        ConfigureDraftOverDeliveryApprovals(modelBuilder);
        ConfigureDraftCashConversions(modelBuilder);
        ConfigureDraftLegacyLineClaims(modelBuilder);
        ConfigureDraftLineClosures(modelBuilder);
        ConfigureDraftSourcePlanLines(modelBuilder);
        ConfigureDraftRemainderChanges(modelBuilder);
        ConfigureRequests(modelBuilder);
        ConfigureQuotes(modelBuilder);
        ConfigureInvoices(modelBuilder);
        ConfigureInvoiceFinalizations(modelBuilder);
        ConfigureShipmentRiskExceptions(modelBuilder);
        ConfigureApprovalRequests(modelBuilder);
        ConfigureCustomerReturns(modelBuilder);
        ConfigureContracts(modelBuilder);
        ConfigureContractCommitments(modelBuilder);
        ConfigureShipmentRequests(modelBuilder);
        ConfigureOrderSignedApprovals(modelBuilder);
        ConfigureSubcontractServiceInvoices(modelBuilder);
        ConfigureSubcontractLifecycle(modelBuilder);
        ConfigureOfficialInvoiceCancellations(modelBuilder);
        ConfigureShipmentCashUses(modelBuilder);
        ConfigureOfficialCancellationDeclarations(modelBuilder);
        modelBuilder.ConfigureAuditEvent(excludeFromMigrations: true);
        modelBuilder.Entity<AuditEvent>()
            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyWriteGuards();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ApplyWriteGuards();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ConfigureDraftNumbers(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DraftNumberRow>();
        entity.ToTable("DraftNumbers", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftNumbers_Identity", "[CompanyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_DraftNumbers_Next", "[Next] >= 1");
            table.HasCheckConstraint("CK_DraftNumbers_Version", "[Version] >= 1");
        });
        entity.HasKey(x => x.CompanyId);
        entity.Property(x => x.CompanyId).ValueGeneratedNever();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureDrafts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DraftRow>();
        entity.ToTable("Drafts", Schema, table =>
        {
            table.HasCheckConstraint("CK_Drafts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000'");
            // K3 Head B: the header's Revision is a counter (0 at creation, +1 per archived approved revision), no longer
            // R3's "= 0" pin; Kind stays pinned. AddDraftRevisions widens the constraint. DEC-SAL-005: the lifecycle State is
            // Draft or Cancelled, and Cancelled only beside an approved order (AddDraftCancellations widens it again).
            table.HasCheckConstraint("CK_Drafts_State", StateConstraint);
            // SALES-A1: the approval facts follow the approval state exactly (a row cannot say "approved" without a decision).
            table.HasCheckConstraint("CK_Drafts_Approval", ApprovalConstraint);
            table.HasCheckConstraint("CK_Drafts_CustomerAcceptance", CustomerAcceptanceConstraint);
            // YOL-D259: an old order number is absent or non-empty, never an empty text.
            table.HasCheckConstraint("CK_Drafts_LegacyOrderNo", "[LegacyOrderNo] IS NULL OR LEN([LegacyOrderNo]) > 0");
            // No 162: a source quote always names the revision whose snapshot the order carries.
            table.HasCheckConstraint("CK_Drafts_SourceQuote",
                "([SourceQuoteId] IS NULL AND [SourceQuoteRevision] IS NULL) OR ([SourceQuoteId] IS NOT NULL AND [SourceQuoteId] <> '00000000-0000-0000-0000-000000000000' AND [SourceQuoteRevision] IS NOT NULL AND [SourceQuoteRevision] >= 0)");
            table.HasCheckConstraint("CK_Drafts_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_Drafts_Text",
                "LEN([DocumentNo]) > 0 AND LEN([MoneyOperation]) > 0 AND LEN([MoneyProfileVersion]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Drafts_Money", "[MoneyScale] >= 0 AND ([MoneyEffectiveThrough] IS NULL OR [MoneyEffectiveThrough] >= [MoneyEffectiveFrom])");
            table.HasCheckConstraint("CK_Drafts_References",
                "(([DeliveryAddressId] IS NULL AND [DeliveryAddressVersion] IS NULL) OR ([DeliveryAddressId] IS NOT NULL AND [DeliveryAddressVersion] IS NOT NULL)) AND (([ContactId] IS NULL AND [ContactVersion] IS NULL) OR ([ContactId] IS NOT NULL AND [ContactVersion] IS NOT NULL)) "
                + "AND (([ResponsibleId] IS NULL AND [ResponsibleVersion] IS NULL) OR ([ResponsibleId] IS NOT NULL AND [ResponsibleVersion] IS NOT NULL)) AND (([PaymentTermsId] IS NULL AND [PaymentTermsVersion] IS NULL) OR ([PaymentTermsId] IS NOT NULL AND [PaymentTermsVersion] IS NOT NULL)) "
                + "AND (([SourceStrategyId] IS NULL AND [SourceStrategyVersion] IS NULL) OR ([SourceStrategyId] IS NOT NULL AND [SourceStrategyVersion] IS NOT NULL)) AND (([PackageId] IS NULL AND [PackageVersion] IS NULL) OR ([PackageId] IS NOT NULL AND [PackageVersion] IS NOT NULL))");
            // API-04: the sales owner is a real id when present; the due terms are JSON when present.
            table.HasCheckConstraint("CK_Drafts_HeaderRevision", HeaderRevisionConstraint);
            // MOD-03 → Sales: the buyer tax is JSON when present (the shape is the store's strict reader's).
            table.HasCheckConstraint("CK_Drafts_BuyerTax", "[BuyerTaxJson] IS NULL OR ISJSON([BuyerTaxJson]) = 1");
        });
        entity.HasKey(x => x.Id);
        entity.HasAlternateKey(x => new { x.CompanyId, x.Id });
        entity.Property(x => x.Id).ValueGeneratedNever();
        entity.Property(x => x.DocumentNo).HasMaxLength(SalesOrderDraft.MaximumDocumentNoLength).IsRequired();
        entity.Property(x => x.Version).IsConcurrencyToken();
        entity.Property(x => x.RowVersion).IsRowVersion();
        entity.Property(x => x.BusinessDate).HasColumnType("date");
        entity.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        entity.Property(x => x.Note).HasMaxLength(SalesOrderDraft.MaximumNoteLength);
        entity.Property(x => x.LegacyOrderNo).HasMaxLength(SalesOrderDraft.MaximumLegacyOrderNoLength);
        foreach (var version in new[]
                 {
                     nameof(DraftRow.DeliveryAddressVersion), nameof(DraftRow.ContactVersion), nameof(DraftRow.ResponsibleVersion),
                     nameof(DraftRow.PaymentTermsVersion), nameof(DraftRow.SourceStrategyVersion), nameof(DraftRow.PackageVersion),
                 })
        {
            entity.Property<string?>(version).HasMaxLength(128);
        }

        entity.Property(x => x.DueTermsJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.BuyerTaxJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.MoneyOperation).HasMaxLength(128).IsRequired();
        entity.Property(x => x.MoneyProfileVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.MoneyEffectiveOn).HasColumnType("date");
        entity.Property(x => x.MoneyEffectiveFrom).HasColumnType("date");
        entity.Property(x => x.MoneyEffectiveThrough).HasColumnType("date");
        entity.Property(x => x.CreatedBy).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.SubmittedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength);
        entity.Property(x => x.DecidedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength);
        entity.Property(x => x.CustomerAcceptedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength);
        entity.Property(x => x.RejectionReason).HasMaxLength(SalesOrderDraft.MaximumRejectionReasonLength);
        entity.HasIndex(x => new { x.CompanyId, x.ApprovalState, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Drafts_CompanyId_ApprovalState_CreatedAtUtc_Id");
        entity.HasIndex(x => new { x.CompanyId, x.DocumentNo }).IsUnique().HasDatabaseName("UX_Drafts_DocumentNo");
        // No 162: one order per quote, and the source quote is this company's quote.
        entity.HasIndex(x => new { x.CompanyId, x.SourceQuoteId }).IsUnique().HasDatabaseName("UX_Drafts_SourceQuoteId")
            .HasFilter(SourceQuoteFilter);
        entity.HasOne<QuoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.SourceQuoteId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Drafts_CompanyId_CreatedAtUtc_Id");
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureDraftLines(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DraftLineRow>();
        entity.ToTable("DraftLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftLines_LineNo", "[LineNo] >= 1");
            table.HasCheckConstraint("CK_DraftLines_CertificateRequest", CertificateRequestConstraint);
            // SINAN-CEVAP 2026-12-09 (#1189; KIM-D108): a service (HZM) line has no stock unit; the binding is whole or absent.
            table.HasCheckConstraint("CK_DraftLines_StockUnit", SalesStockUnitColumns.AllOrNoneConstraint);
            table.HasCheckConstraint("CK_DraftLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderUnitId] <> '00000000-0000-0000-0000-000000000000' AND [OrderUnitProfileId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_DraftLines_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0");
            table.HasCheckConstraint("CK_DraftLines_Scale",
                "[OrderUnitProfileScale] >= 0 AND [OrderUnitScale] >= 0 AND [OrderUnitScale] <= [OrderUnitProfileScale] AND [OrderUnitScale] <= 3");
            table.HasCheckConstraint("CK_DraftLines_Price", "([UnitPrice] IS NULL AND [PriceUnitId] IS NULL) OR ([UnitPrice] IS NOT NULL AND [PriceUnitId] IS NOT NULL)");
            // AT-018 / AT-021: the pricing detail exists only beside a price.
            table.HasCheckConstraint("CK_DraftLines_Pricing", "[PricingJson] IS NULL OR ([UnitPrice] IS NOT NULL AND ISJSON([PricingJson]) = 1)");
            // MOD-03 → Sales: the tax snapshot is JSON when present; unlike the pricing detail it needs no price (SAT-D93).
            table.HasCheckConstraint("CK_DraftLines_Tax", "[TaxJson] IS NULL OR ISJSON([TaxJson]) = 1");
            // SAT-D176 (EK25): only a subcontract service order's line records its confirmed item type, and that is a service.
            table.HasCheckConstraint("CK_DraftLines_ItemType", "[ItemType] IS NULL OR [ItemType] = N'" + SalesOrderDraft.ServiceItemType + "'");
            // SAT-D167 (EK24): revision numbers are never negative; a replacement exists only beside a removal and names another line.
            table.HasCheckConstraint("CK_DraftLines_LineRevision",
                "([AddedInRevision] IS NULL OR [AddedInRevision] >= 0) AND ([RemovedInRevision] IS NULL OR [RemovedInRevision] >= 0) "
                + "AND ([ReinstatedInRevision] IS NULL OR [ReinstatedInRevision] >= 0) "
                + "AND ([ReplacedByLineId] IS NULL OR ([RemovedInRevision] IS NOT NULL AND [ReplacedByLineId] <> [LineId] "
                + "AND [ReplacedByLineId] <> '00000000-0000-0000-0000-000000000000'))");
            table.HasCheckConstraint("CK_DraftLines_Window",
                "[OrderUnitEffectiveThrough] IS NULL OR [OrderUnitEffectiveThrough] >= [OrderUnitEffectiveFrom]");
        });
        entity.HasKey(x => new { x.CompanyId, x.DraftId, x.LineNo });
        entity.HasIndex(x => new { x.CompanyId, x.DraftId, x.LineId }).IsUnique().HasDatabaseName("UX_DraftLines_LineId");
        // The line's position and identity together: the principal the line-bound history rows (over-delivery approvals, line
        // closures, remainder changes) reference, so a stored LineId can never name another line than the one at its LineNo.
        entity.HasAlternateKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId }).HasName(DraftLineIdentityKey);
        entity.Property(x => x.ProductVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.ProductCode).HasMaxLength(128).IsRequired();
        entity.Property(x => x.ProductName).HasMaxLength(256).IsRequired();
        entity.Property(x => x.ProductEffectiveOn).HasColumnType("date");
        entity.Property(x => x.StockUnitProfileVersion).HasMaxLength(128);
        entity.Property(x => x.SalesUnitProfileVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.OrderUnitBindingProfileVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.OrderUnitCode).HasMaxLength(64).IsRequired();
        entity.Property(x => x.OrderUnitDimensionCode).HasMaxLength(64).IsRequired();
        entity.Property(x => x.OrderUnitProfileVersion).HasMaxLength(128).IsRequired();
        entity.Property(x => x.OrderUnitEffectiveFrom).HasColumnType("date");
        entity.Property(x => x.OrderUnitEffectiveThrough).HasColumnType("date");
        entity.Property(x => x.Quantity).HasPrecision(18, 3);
        entity.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        entity.Property(x => x.Note).HasMaxLength(SalesOrderDraft.MaximumNoteLength);
        entity.Property(x => x.UnitPrice).HasMaxLength(128);
        entity.Property(x => x.DiscountPercent).HasMaxLength(128);
        entity.Property(x => x.PricingJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.TaxJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.ItemType).HasMaxLength(32);
        entity.Property(x => x.CertificateRequest).HasMaxLength(MaterialCertificateRequestsV1.MaxLength).IsRequired();
        entity.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureDraftDeliverySlices(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DraftDeliverySliceRow>();
        entity.ToTable("DraftDeliverySlices", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftDeliverySlices_SliceNo", "[SliceNo] >= 1");
            table.HasCheckConstraint("CK_DraftDeliverySlices_Identity",
                "[SliceId] <> '00000000-0000-0000-0000-000000000000' AND [OrderUnitId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_DraftDeliverySlices_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0");
        });
        entity.HasKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.SliceNo });
        entity.HasIndex(x => new { x.CompanyId, x.DraftId, x.LineNo, x.SliceId }).IsUnique().HasDatabaseName("UX_DraftDeliverySlices_SliceId");
        entity.Property(x => x.Quantity).HasPrecision(18, 3);
        entity.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        entity.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ConfigureDraftAttempts(ModelBuilder modelBuilder)
    {
        var entity = modelBuilder.Entity<DraftAttemptRow>();
        entity.ToTable("DraftAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 "
                + "AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_DraftAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            // ADR-011 §7: new mutation refusals bind to their draft; legacy null refusals remain replayable.
            table.HasCheckConstraint("CK_DraftAttempts_Outcome", AttemptOutcomeConstraint);
            table.HasCheckConstraint("CK_DraftAttempts_Result", AttemptResultConstraint);
        });
        entity.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        entity.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        entity.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        entity.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        entity.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        entity.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        entity.HasIndex(x => new { x.CompanyId, x.DraftId }).IsUnique().HasDatabaseName("UX_DraftAttempts_DraftId")
            .HasFilter(CreateAttemptFilter);
        entity.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        entity.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // API-22…24 (No 162, 163): the quote, its append-only revisions and lines, and the requests it covers.
    private void ConfigureQuotes(ModelBuilder modelBuilder)
    {
        var quote = modelBuilder.Entity<QuoteRow>();
        quote.ToTable("Quotes", Schema, table =>
        {
            table.HasCheckConstraint("CK_Quotes_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Quotes_State", "[State] IN (1, 2, 3) AND [Revision] >= 0");
            table.HasCheckConstraint("CK_Quotes_Lifecycle", QuoteLifecycleConstraint);
            table.HasCheckConstraint("CK_Quotes_Version", "[Version] >= [Revision] + 1");
            table.HasCheckConstraint("CK_Quotes_Text",
                "LEN([DocumentNo]) > 0 AND LEN([MoneyOperation]) > 0 AND LEN([MoneyProfileVersion]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_Quotes_Money", "[MoneyScale] >= 0 AND ([MoneyEffectiveThrough] IS NULL OR [MoneyEffectiveThrough] >= [MoneyEffectiveFrom])");
        });
        quote.HasKey(x => x.Id);
        quote.HasAlternateKey(x => new { x.CompanyId, x.Id });
        quote.Property(x => x.Id).ValueGeneratedNever();
        quote.Property(x => x.DocumentNo).HasMaxLength(SalesQuote.MaximumDocumentNoLength).IsRequired();
        quote.Property(x => x.Version).IsConcurrencyToken();
        quote.Property(x => x.RowVersion).IsRowVersion();
        quote.Property(x => x.BusinessDate).HasColumnType("date");
        quote.Property(x => x.MoneyOperation).HasMaxLength(128).IsRequired();
        quote.Property(x => x.MoneyProfileVersion).HasMaxLength(128).IsRequired();
        quote.Property(x => x.MoneyEffectiveOn).HasColumnType("date");
        quote.Property(x => x.MoneyEffectiveFrom).HasColumnType("date");
        quote.Property(x => x.MoneyEffectiveThrough).HasColumnType("date");
        quote.Property(x => x.LossReason).HasMaxLength(SalesQuote.MaximumReasonLength);
        quote.Property(x => x.LossReasonCode).HasMaxLength(SalesQuote.MaximumLossReasonCodeLength);
        quote.Property(x => x.LossReasonLabel).HasMaxLength(SalesQuote.MaximumLossReasonLabelLength);
        quote.Property(x => x.LostBy).HasMaxLength(SalesQuote.MaximumActorLength);
        quote.Property(x => x.ConvertedBy).HasMaxLength(SalesQuote.MaximumActorLength);
        quote.Property(x => x.CreatedBy).HasMaxLength(SalesQuote.MaximumActorLength).IsRequired();
        quote.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        quote.HasIndex(x => new { x.CompanyId, x.DocumentNo }).IsUnique().HasDatabaseName("UX_Quotes_DocumentNo");
        quote.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Quotes_CompanyId_CreatedAtUtc_Id");
        quote.HasIndex(x => new { x.CompanyId, x.State, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Quotes_CompanyId_State_CreatedAtUtc_Id");
        quote.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.Restrict);
        quote.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var revision = modelBuilder.Entity<QuoteRevisionRow>();
        revision.ToTable("QuoteRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteRevisions_Identity",
                "[QuoteId] <> '00000000-0000-0000-0000-000000000000' AND [Revision] >= 0 AND LEN([RevisedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_QuoteRevisions_DueTerms", QuoteRevisionDueTermsCheck);
        });
        revision.HasKey(x => new { x.CompanyId, x.QuoteId, x.Revision });
        revision.Property(x => x.ValidUntil).HasColumnType("date");
        revision.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        revision.Property(x => x.Note).HasMaxLength(SalesQuote.MaximumNoteLength);
        revision.Property(x => x.DueTermsJson).HasColumnType("nvarchar(max)");
        revision.Property(x => x.RevisedBy).HasMaxLength(SalesQuote.MaximumActorLength).IsRequired();
        revision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        revision.HasOne<QuoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.QuoteId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<QuoteLineRow>();
        line.ToTable("QuoteLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteLines_LineNo", "[LineNo] >= 1");
            table.HasCheckConstraint("CK_QuoteLines_CertificateRequest", CertificateRequestConstraint);
            // SINAN-CEVAP 2026-12-09 (#1189; KIM-D108): a service (HZM) line has no stock unit; the binding is whole or absent.
            table.HasCheckConstraint("CK_QuoteLines_StockUnit", SalesStockUnitColumns.AllOrNoneConstraint);
            table.HasCheckConstraint("CK_QuoteLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderUnitId] <> '00000000-0000-0000-0000-000000000000' AND [OrderUnitProfileId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_QuoteLines_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0");
            table.HasCheckConstraint("CK_QuoteLines_Scale",
                "[OrderUnitProfileScale] >= 0 AND [OrderUnitScale] >= 0 AND [OrderUnitScale] <= [OrderUnitProfileScale] AND [OrderUnitScale] <= 3");
            table.HasCheckConstraint("CK_QuoteLines_Price",
                "(([UnitPrice] IS NULL AND [PriceUnitId] IS NULL) OR ([UnitPrice] IS NOT NULL AND [PriceUnitId] IS NOT NULL)) AND ([DiscountPercent] IS NULL OR [UnitPrice] IS NOT NULL)");
            table.HasCheckConstraint("CK_QuoteLines_Window",
                "[OrderUnitEffectiveThrough] IS NULL OR [OrderUnitEffectiveThrough] >= [OrderUnitEffectiveFrom]");
        });
        line.HasKey(x => new { x.CompanyId, x.QuoteId, x.Revision, x.LineNo });
        line.HasIndex(x => new { x.CompanyId, x.QuoteId, x.Revision, x.LineId }).IsUnique().HasDatabaseName("UX_QuoteLines_LineId");
        line.Property(x => x.ProductVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.ProductCode).HasMaxLength(128).IsRequired();
        line.Property(x => x.ProductName).HasMaxLength(256).IsRequired();
        line.Property(x => x.ProductEffectiveOn).HasColumnType("date");
        line.Property(x => x.StockUnitProfileVersion).HasMaxLength(128);
        line.Property(x => x.SalesUnitProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitBindingProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitCode).HasMaxLength(64).IsRequired();
        line.Property(x => x.OrderUnitDimensionCode).HasMaxLength(64).IsRequired();
        line.Property(x => x.OrderUnitProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitEffectiveFrom).HasColumnType("date");
        line.Property(x => x.OrderUnitEffectiveThrough).HasColumnType("date");
        line.Property(x => x.Quantity).HasPrecision(18, 3);
        line.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        line.Property(x => x.UnitPrice).HasMaxLength(128);
        line.Property(x => x.DiscountPercent).HasMaxLength(128);
        line.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        line.Property(x => x.Note).HasMaxLength(SalesQuote.MaximumNoteLength);
        line.Property(x => x.CertificateRequest).HasMaxLength(MaterialCertificateRequestsV1.MaxLength).IsRequired();
        line.HasOne<QuoteRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.QuoteId, x.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var link = modelBuilder.Entity<QuoteRequestRow>();
        link.ToTable("QuoteRequests", Schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteRequests_Identity",
                "[QuoteId] <> '00000000-0000-0000-0000-000000000000' AND [RequestId] <> '00000000-0000-0000-0000-000000000000'");
        });
        link.HasKey(x => new { x.CompanyId, x.QuoteId, x.RequestId });
        link.HasIndex(x => new { x.CompanyId, x.RequestId }).IsUnique().HasDatabaseName("UX_QuoteRequests_ActiveRequest")
            .HasFilter(ActiveQuoteRequestFilter);
        link.HasOne<QuoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.QuoteId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        link.HasOne<RequestRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RequestId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        link.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // SAT-D24 / SAT-D44: the expired-quote approvals — one per (quote, revision), append-only.
        var approval = modelBuilder.Entity<QuoteExpiryApprovalRow>();
        approval.ToTable("QuoteExpiryApprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteExpiryApprovals_Identity",
                "[QuoteId] <> '00000000-0000-0000-0000-000000000000' AND [Revision] >= 0 AND LEN([ApprovedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_QuoteExpiryApprovals_Expired", "[ValidUntil] < [BusinessDay]");
            table.HasCheckConstraint("CK_QuoteExpiryApprovals_Note", "[Note] IS NULL OR LEN([Note]) > 0");
        });
        approval.HasKey(x => new { x.CompanyId, x.QuoteId, x.Revision });
        approval.Property(x => x.ValidUntil).HasColumnType("date");
        approval.Property(x => x.BusinessDay).HasColumnType("date");
        approval.Property(x => x.ApprovedBy).HasMaxLength(SalesQuote.MaximumActorLength).IsRequired();
        approval.Property(x => x.Note).HasMaxLength(SalesQuote.MaximumNoteLength);
        approval.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        approval.HasOne<QuoteRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.QuoteId, x.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // ADR-SAL-001 §2/§6: the quote commands' own attempt table, the draft attempt's shape, append-only in EF and in SQL.
        var attempt = modelBuilder.Entity<QuoteAttemptRow>();
        attempt.ToTable("QuoteAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_QuoteAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 "
                + "AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_QuoteAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_QuoteAttempts_Command", QuoteAttemptCommandConstraint);
            table.HasCheckConstraint("CK_QuoteAttempts_Outcome", QuoteAttemptOutcomeConstraint);
            table.HasCheckConstraint("CK_QuoteAttempts_Result", QuoteAttemptResultConstraint);
            table.HasTrigger(QuoteAttemptImmutabilityTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        attempt.HasIndex(x => new { x.CompanyId, x.QuoteId }).IsUnique().HasDatabaseName("UX_QuoteAttempts_QuoteId")
            .HasFilter(QuoteCreateAttemptFilter);
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<QuoteRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.QuoteId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // API-20 / API-21: the sales request, its lines and the display-number counter of the non-draft records.
    private void ConfigureRequests(ModelBuilder modelBuilder)
    {
        var counter = modelBuilder.Entity<DocumentCounterRow>();
        counter.ToTable("DocumentCounters", Schema, table =>
        {
            table.HasCheckConstraint("CK_DocumentCounters_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([Series]) > 0");
            table.HasCheckConstraint("CK_DocumentCounters_Next", "[Next] >= 1");
            table.HasCheckConstraint("CK_DocumentCounters_Version", "[Version] >= 1");
        });
        counter.HasKey(x => new { x.CompanyId, x.Series });
        counter.Property(x => x.Series).HasMaxLength(8).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        counter.Property(x => x.Version).IsConcurrencyToken();
        counter.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        counter.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var request = modelBuilder.Entity<RequestRow>();
        request.ToTable("Requests", Schema, table =>
        {
            table.HasCheckConstraint("CK_Requests_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Requests_State", "[State] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_Requests_Decision", RequestDecisionConstraint);
            table.HasCheckConstraint("CK_Requests_Version", "[Version] >= 1 AND ([State] = 1 OR [Version] >= 2)");
            table.HasCheckConstraint("CK_Requests_Text",
                "LEN([DocumentNo]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        request.HasKey(x => x.Id);
        request.HasAlternateKey(x => new { x.CompanyId, x.Id });
        request.Property(x => x.Id).ValueGeneratedNever();
        request.Property(x => x.DocumentNo).HasMaxLength(SalesRequest.MaximumDocumentNoLength).IsRequired();
        request.Property(x => x.Version).IsConcurrencyToken();
        request.Property(x => x.RowVersion).IsRowVersion();
        request.Property(x => x.DecidedBy).HasMaxLength(SalesRequest.MaximumActorLength);
        request.Property(x => x.RejectionReason).HasMaxLength(SalesRequest.MaximumReasonLength);
        request.Property(x => x.BusinessDate).HasColumnType("date");
        request.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        request.Property(x => x.Note).HasMaxLength(SalesRequest.MaximumNoteLength);
        request.Property(x => x.CreatedBy).HasMaxLength(SalesRequest.MaximumActorLength).IsRequired();
        request.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        request.HasIndex(x => new { x.CompanyId, x.DocumentNo }).IsUnique().HasDatabaseName("UX_Requests_DocumentNo");
        request.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Requests_CompanyId_CreatedAtUtc_Id");
        request.HasIndex(x => new { x.CompanyId, x.State, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Requests_CompanyId_State_CreatedAtUtc_Id");
        request.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        request.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<RequestLineRow>();
        line.ToTable("RequestLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_RequestLines_LineNo", "[LineNo] >= 1");
            // SINAN-CEVAP 2026-12-09 (#1189; KIM-D108): a service (HZM) line has no stock unit; the binding is whole or absent.
            table.HasCheckConstraint("CK_RequestLines_StockUnit", SalesStockUnitColumns.AllOrNoneConstraint);
            table.HasCheckConstraint("CK_RequestLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderUnitId] <> '00000000-0000-0000-0000-000000000000' AND [OrderUnitProfileId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_RequestLines_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0");
            table.HasCheckConstraint("CK_RequestLines_Scale",
                "[OrderUnitProfileScale] >= 0 AND [OrderUnitScale] >= 0 AND [OrderUnitScale] <= [OrderUnitProfileScale] AND [OrderUnitScale] <= 3");
            table.HasCheckConstraint("CK_RequestLines_Window",
                "[OrderUnitEffectiveThrough] IS NULL OR [OrderUnitEffectiveThrough] >= [OrderUnitEffectiveFrom]");
        });
        line.HasKey(x => new { x.CompanyId, x.RequestId, x.LineNo });
        line.HasIndex(x => new { x.CompanyId, x.RequestId, x.LineId }).IsUnique().HasDatabaseName("UX_RequestLines_LineId");
        line.Property(x => x.ProductVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.ProductCode).HasMaxLength(128).IsRequired();
        line.Property(x => x.ProductName).HasMaxLength(256).IsRequired();
        line.Property(x => x.ProductEffectiveOn).HasColumnType("date");
        line.Property(x => x.StockUnitProfileVersion).HasMaxLength(128);
        line.Property(x => x.SalesUnitProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitBindingProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitCode).HasMaxLength(64).IsRequired();
        line.Property(x => x.OrderUnitDimensionCode).HasMaxLength(64).IsRequired();
        line.Property(x => x.OrderUnitProfileVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.OrderUnitEffectiveFrom).HasColumnType("date");
        line.Property(x => x.OrderUnitEffectiveThrough).HasColumnType("date");
        line.Property(x => x.Quantity).HasPrecision(18, 3);
        line.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        line.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        line.Property(x => x.Note).HasMaxLength(SalesRequest.MaximumNoteLength);
        line.HasOne<RequestRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RequestId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // ADR-SAL-001 §2/§6: the request commands' own attempt table, the draft attempt's shape, append-only in EF and in SQL.
        var attempt = modelBuilder.Entity<RequestAttemptRow>();
        attempt.ToTable("RequestAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_RequestAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 "
                + "AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_RequestAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_RequestAttempts_Command", RequestAttemptCommandConstraint);
            table.HasCheckConstraint("CK_RequestAttempts_Outcome", RequestAttemptOutcomeConstraint);
            table.HasCheckConstraint("CK_RequestAttempts_Result", RequestAttemptResultConstraint);
            table.HasTrigger(RequestAttemptImmutabilityTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.Property(x => x.ResultJson).HasColumnType("nvarchar(max)");
        attempt.HasIndex(x => new { x.CompanyId, x.RequestId }).IsUnique().HasDatabaseName("UX_RequestAttempts_RequestId")
            .HasFilter(RequestCreateAttemptFilter);
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<RequestRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.RequestId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // S5 API-32 (Fatura çekirdeği 1): invoice drafts, their whole-share lines and attempts — append-only in this slice.
    private void ConfigureInvoices(ModelBuilder modelBuilder)
    {
        var invoice = modelBuilder.Entity<InvoiceRow>();
        invoice.ToTable("Invoices", Schema, table =>
        {
            table.HasCheckConstraint("CK_Invoices_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_Invoices_State", InvoiceStateConstraint);
            table.HasCheckConstraint("CK_Invoices_Decision", InvoiceDecisionConstraint);
            table.HasCheckConstraint("CK_Invoices_MakerChecker", InvoiceMakerCheckerConstraint);
            table.HasCheckConstraint("CK_Invoices_Reasons", InvoiceReasonsConstraint);
            table.HasTrigger(InvoiceGuardTrigger);
            table.HasCheckConstraint("CK_Invoices_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_Invoices_Scale", "[AmountScale] >= 0 AND [AmountScale] <= 8");
            table.HasCheckConstraint("CK_Invoices_Rate", InvoiceRateConstraint);
            table.HasCheckConstraint("CK_Invoices_Instalments", "ISJSON([InstalmentsJson]) = 1");
            table.HasCheckConstraint("CK_Invoices_Text",
                "LEN([DocumentNo]) > 0 AND LEN([MoneyProfileVersion]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        invoice.HasKey(x => x.Id);
        invoice.HasAlternateKey(x => new { x.CompanyId, x.Id });
        invoice.Property(x => x.Id).ValueGeneratedNever();
        invoice.Property(x => x.DocumentNo).HasMaxLength(SalesInvoice.MaximumDocumentNoLength).IsRequired();
        invoice.Property(x => x.Version).IsConcurrencyToken();
        invoice.Property(x => x.RowVersion).IsRowVersion();
        invoice.Property(x => x.BusinessDate).HasColumnType("date");
        invoice.Property(x => x.MoneyProfileVersion).HasMaxLength(128).IsRequired();
        invoice.Property(x => x.ExchangeRate).HasPrecision(28, 10);
        invoice.Property(x => x.RateDay).HasColumnType("date");
        invoice.Property(x => x.RateBulletinDate).HasColumnType("date");
        invoice.Property(x => x.InstalmentsJson).HasColumnType("nvarchar(max)").IsRequired();
        invoice.Property(x => x.CreatedBy).HasMaxLength(SalesInvoice.MaximumActorLength).IsRequired();
        invoice.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        invoice.Property(x => x.SubmittedBy).HasMaxLength(SalesInvoice.MaximumActorLength);
        invoice.Property(x => x.DecidedBy).HasMaxLength(SalesInvoice.MaximumActorLength);
        invoice.Property(x => x.CancelledBy).HasMaxLength(SalesInvoice.MaximumActorLength);
        invoice.Property(x => x.DecisionReason).HasMaxLength(SalesInvoice.MaximumReasonLength);
        invoice.Property(x => x.CancellationReason).HasMaxLength(SalesInvoice.MaximumReasonLength);
        invoice.HasIndex(x => new { x.CompanyId, x.DocumentNo }).IsUnique().HasDatabaseName("UX_Invoices_DocumentNo");
        invoice.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc, x.Id }).HasDatabaseName("IX_Invoices_CompanyId_CreatedAtUtc_Id");
        invoice.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        invoice.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<InvoiceLineRow>();
        line.ToTable("InvoiceLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_InvoiceLines_LineNo", "[LineNo] >= 1 AND [NoteLineNo] >= 1 AND [PriceBasisRevision] >= 0");
            table.HasCheckConstraint("CK_InvoiceLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [DispatchNoteId] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_InvoiceLines_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0 AND LEN([DispatchNoteNumber]) > 0");
            table.HasCheckConstraint("CK_InvoiceLines_Amounts",
                "LEN([NetUnitPrice]) > 0 AND [VatPercent] >= 0 AND [VatPercent] <= 100 AND ([WithholdingShare] IS NULL OR "
                + "([WithholdingShare] > 0 AND [WithholdingShare] <= 1)) AND [NetAmount] >= 0 AND [VatAmount] >= 0 AND [WithholdingAmount] >= 0");
            table.HasCheckConstraint("CK_InvoiceLines_Functional", InvoiceLineFunctionalConstraint);
            table.HasCheckConstraint("CK_InvoiceLines_Json",
                "ISJSON([TaxJson]) = 1 AND ([PricingJson] IS NULL OR ISJSON([PricingJson]) = 1)");
            // SAT-D434 (AK-4): a piece line's kg information is both values or neither, each positive.
            table.HasCheckConstraint("CK_InvoiceLines_KilogramInformation", InvoiceLineKilogramInformationConstraint);
            table.HasCheckConstraint("CK_InvoiceLines_Source", InvoiceLineSourceConstraint);
            table.HasTrigger(InvoiceLineGuardTrigger);
        });
        line.HasKey(x => new { x.CompanyId, x.InvoiceId, x.LineNo });
        line.HasIndex(x => new { x.CompanyId, x.LineId }).IsUnique().HasDatabaseName("UX_InvoiceLines_LineId");
        line.HasIndex(x => new { x.CompanyId, x.ShipmentId }).IsUnique().HasDatabaseName("UX_InvoiceLines_ActiveShipment")
            .HasFilter(ActiveInvoiceShipmentFilter);
        // B2c-3: the cap sum of a service line's active invoiced quantity reads by order line.
        line.HasIndex(x => new { x.CompanyId, x.SalesOrderLineId }).HasDatabaseName("IX_InvoiceLines_CompanyId_SalesOrderLineId");
        line.Property(x => x.DispatchNoteNumber).HasMaxLength(SalesInvoice.MaximumDispatchNumberLength);
        line.Property(x => x.ShipmentDate).HasColumnType("date");
        line.Property(x => x.Quantity).HasPrecision(18, 3);
        line.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        line.Property(x => x.TheoreticalKg).HasPrecision(18, SalesInvoice.KilogramInformationScale);
        line.Property(x => x.ActualKg).HasPrecision(18, SalesInvoice.KilogramInformationScale);
        line.Property(x => x.UnitPrice).HasMaxLength(64);
        line.Property(x => x.DiscountPercent).HasMaxLength(64);
        line.Property(x => x.PricingJson).HasColumnType("nvarchar(max)");
        line.Property(x => x.TaxJson).HasColumnType("nvarchar(max)").IsRequired();
        line.Property(x => x.NetUnitPrice).HasMaxLength(64).IsUnicode(false).IsRequired();
        line.Property(x => x.VatPercent).HasPrecision(9, 4);
        line.Property(x => x.WithholdingShare).HasPrecision(18, 10);
        line.Property(x => x.NetAmount).HasPrecision(28, 8);
        line.Property(x => x.VatAmount).HasPrecision(28, 8);
        line.Property(x => x.WithholdingAmount).HasPrecision(28, 8);
        line.Property(x => x.FunctionalNetAmount).HasPrecision(28, 8);
        line.Property(x => x.FunctionalVatAmount).HasPrecision(28, 8);
        line.Property(x => x.FunctionalWithholdingAmount).HasPrecision(28, 8);
        line.Property(x => x.FunctionalAdjusted).HasMaxLength(64).IsUnicode(false);
        line.HasOne<InvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<InvoiceAttemptRow>();
        attempt.ToTable("InvoiceAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_InvoiceAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 "
                + "AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_InvoiceAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_InvoiceAttempts_Command", InvoiceAttemptCommandConstraint);
            table.HasCheckConstraint("CK_InvoiceAttempts_Outcome", InvoiceAttemptOutcomeConstraint);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasIndex(x => new { x.CompanyId, x.InvoiceId }).IsUnique().HasDatabaseName("UX_InvoiceAttempts_InvoiceId")
            .HasFilter(InvoiceCreateAttemptFilter);
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<InvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var match = modelBuilder.Entity<InvoiceMatchRow>();
        match.ToTable("InvoiceMatches", Schema, table =>
        {
            table.HasCheckConstraint("CK_InvoiceMatches_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([OfficialInvoiceNo]) > 0 AND LEN([Ettn]) = 36 AND LEN([MatchedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_InvoiceMatches_Amounts", InvoiceMatchAmountsConstraint);
            table.HasCheckConstraint("CK_InvoiceMatches_TaxAmounts", InvoiceMatchTaxAmountsConstraint);
            table.HasCheckConstraint("CK_InvoiceMatches_SourceProof", InvoiceMatchSourceProofConstraint);
            table.HasTrigger(InvoiceMatchGuardTrigger);
        });
        match.HasKey(x => new { x.CompanyId, x.InvoiceId });
        match.Property(x => x.OfficialInvoiceNo).HasMaxLength(SalesInvoice.MaximumOfficialNoLength).UseCollation(IdentityCollation).IsRequired();
        match.Property(x => x.Ettn).HasMaxLength(SalesInvoice.EttnLength).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        match.Property(x => x.OfficialSourceProofJson).HasMaxLength(2048);
        match.Property(x => x.InvoiceAmount).HasPrecision(28, 8);
        match.Property(x => x.OfficialAmount).HasPrecision(28, 8);
        match.Property(x => x.Difference).HasPrecision(28, 8);
        match.Property(x => x.Tolerance).HasPrecision(28, 8);
        match.Property(x => x.InvoiceVatAmount).HasPrecision(28, 8);
        match.Property(x => x.OfficialVatAmount).HasPrecision(28, 8);
        match.Property(x => x.VatDifference).HasPrecision(28, 8);
        match.Property(x => x.InvoiceWithholdingAmount).HasPrecision(28, 8);
        match.Property(x => x.OfficialWithholdingAmount).HasPrecision(28, 8);
        match.Property(x => x.WithholdingDifference).HasPrecision(28, 8);
        match.Property(x => x.MatchedBy).HasMaxLength(SalesInvoice.MaximumActorLength).IsRequired();
        match.Property(x => x.DifferenceApprovedBy).HasMaxLength(SalesInvoice.MaximumActorLength);
        match.Property(x => x.DifferenceReason).HasMaxLength(SalesInvoice.MaximumReasonLength);
        match.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        match.HasIndex(x => new { x.CompanyId, x.OfficialInvoiceNo }).IsUnique().HasDatabaseName("UX_InvoiceMatches_OfficialNo");
        match.HasIndex(x => new { x.CompanyId, x.Ettn }).IsUnique().HasDatabaseName("UX_InvoiceMatches_Ettn");
        match.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        match.HasOne<InvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        match.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // S5 API-36: the finalisation ledger of a finalised invoice and the Sales outbox (SAT-D208).
    private void ConfigureInvoiceFinalizations(ModelBuilder modelBuilder)
    {
        var finalization = modelBuilder.Entity<InvoiceFinalizationRow>();
        finalization.ToTable("InvoiceFinalizations", Schema, table =>
        {
            table.HasCheckConstraint("CK_InvoiceFinalizations_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AdmissionId] <> '00000000-0000-0000-0000-000000000000' AND [FinalizedVersion] >= 2 AND LEN([FinalizedBy]) > 0 "
                + "AND LEN([CorrelationId]) > 0 AND ISJSON([PlanJson]) = 1 AND [FinanceStatus] IN (1, 2) "
                + "AND ([LastOutcome] IS NULL OR LEN([LastOutcome]) > 0)");
            table.HasCheckConstraint("CK_InvoiceFinalizations_Ledger", InvoiceFinalizationLedgerConstraint);
            table.HasTrigger(InvoiceFinalizationGuardTrigger);
        });
        finalization.HasKey(x => new { x.CompanyId, x.InvoiceId });
        finalization.Property(x => x.FinalizedBy).HasMaxLength(SalesInvoice.MaximumActorLength).IsRequired();
        finalization.Property(x => x.AttemptCount).IsConcurrencyToken();
        finalization.Property(x => x.LastOutcome).HasMaxLength(SalesInvoiceFinalization.MaximumOutcomeLength).IsUnicode(false);
        finalization.Property(x => x.PlanJson).HasColumnType("nvarchar(max)").IsRequired();
        finalization.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        finalization.HasIndex(x => new { x.CompanyId, x.AdmissionId }).IsUnique().HasDatabaseName("UX_InvoiceFinalizations_AdmissionId");
        finalization.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        finalization.HasOne<InvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        finalization.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var outbox = modelBuilder.Entity<SalesOutboxRow>();
        outbox.ToTable("OutboxMessages", Schema, table =>
        {
            table.HasCheckConstraint("CK_OutboxMessages_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [AggregateId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_OutboxMessages_Envelope",
                "LEN([EventType]) > 0 AND [SchemaVersion] >= 1 AND LEN([SourceOperation]) > 0 "
                + "AND LEN([AggregateType]) > 0 AND [AggregateVersion] >= 1 AND [Sequence] >= 1 "
                + "AND LEN([CorrelationId]) > 0 AND ISJSON([PayloadJson]) = 1");
            table.HasTrigger(SalesOutboxGuardTrigger);
        });
        outbox.HasKey(x => x.Id);
        outbox.Property(x => x.Id).ValueGeneratedNever();
        outbox.Property(x => x.Position).IsRowVersion().HasConversion<byte[]>();
        outbox.HasIndex(x => new { x.CompanyId, x.Position });
        outbox.Property(x => x.EventType).HasMaxLength(160).IsUnicode(false).IsRequired();
        outbox.Property(x => x.SourceOperation).HasMaxLength(128).IsUnicode(false).IsRequired();
        outbox.Property(x => x.AggregateType).HasMaxLength(160).IsUnicode(false).IsRequired();
        outbox.Property(x => x.PayloadJson).HasColumnType("nvarchar(max)").IsRequired();
        outbox.Property(x => x.CorrelationId).HasMaxLength(128).UseCollation(IdentityCollation).IsRequired();
        outbox.Property(x => x.CausationId).HasMaxLength(128).UseCollation(IdentityCollation);
        outbox.HasIndex(x => new { x.CompanyId, x.EventType, x.AggregateId, x.Sequence })
            .IsUnique().HasDatabaseName("UX_OutboxMessages_AggregateSequence");
        outbox.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        outbox.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // DEC-SAL-003: the recorded delivery-schedule changes and their dates — append-only history beside the draft.
    private void ConfigureDraftDeliverySchedules(ModelBuilder modelBuilder)
    {
        var schedule = modelBuilder.Entity<DraftDeliveryScheduleRow>();
        schedule.ToTable("DraftDeliverySchedules", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftDeliverySchedules_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ScheduleNo] >= 1 AND [DraftVersion] >= 2 AND LEN([ChangedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        schedule.HasKey(x => new { x.CompanyId, x.DraftId, x.ScheduleNo });
        schedule.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        schedule.Property(x => x.ChangedBy).HasMaxLength(128).IsRequired();
        schedule.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        schedule.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        schedule.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var date = modelBuilder.Entity<DraftDeliveryScheduleDateRow>();
        date.ToTable("DraftDeliveryScheduleDates", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftDeliveryScheduleDates_Position", "[LineNo] >= 1 AND [SliceNo] >= 0");
            table.HasCheckConstraint("CK_DraftDeliveryScheduleDates_Slice",
                "([SliceNo] = 0 AND [SliceId] IS NULL) "
                + "OR ([SliceNo] >= 1 AND [SliceId] IS NOT NULL AND [SliceId] <> '00000000-0000-0000-0000-000000000000' AND [RequestedDeliveryDate] IS NOT NULL)");
        });
        date.HasKey(x => new { x.CompanyId, x.DraftId, x.ScheduleNo, x.LineNo, x.SliceNo });
        date.Property(x => x.RequestedDeliveryDate).HasColumnType("date");
        date.HasOne<DraftDeliveryScheduleRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.ScheduleNo })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.ScheduleNo })
            .OnDelete(DeleteBehavior.Restrict);
        date.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        date.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D115 (EK14): the recorded customer rejections — append-only history beside the draft, at most one per revision.
    private void ConfigureDraftCustomerRejections(ModelBuilder modelBuilder)
    {
        var rejection = modelBuilder.Entity<DraftCustomerRejectionRow>();
        rejection.ToTable("DraftCustomerRejections", Schema, table =>
        {
            // A rejected revision is never Rev.0 (an earlier accepted one exists); the smallest version a rejection can produce is
            // create (1), one line (2), submit (3), approve (4), accept (5), revise (6), submit (7), approve (8), reject (9).
            table.HasCheckConstraint("CK_DraftCustomerRejections_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [Revision] >= 1 AND [DraftVersion] >= 9 AND LEN([RejectedBy]) > 0 AND LEN([Reason]) > 0 AND LEN([CorrelationId]) > 0");
        });
        rejection.HasKey(x => new { x.CompanyId, x.DraftId, x.Revision });
        rejection.Property(x => x.RejectedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        rejection.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumCustomerRejectionReasonLength).IsRequired();
        rejection.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        rejection.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        rejection.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // F-018 / plan S1 (FNS-D27(3)): the recorded credit limit warnings — append-only history beside the draft, at most one per
    // draft version (one submit or approve produces exactly one version). No amount.
    private void ConfigureDraftRiskWarnings(ModelBuilder modelBuilder)
    {
        var warning = modelBuilder.Entity<DraftRiskWarningRow>();
        warning.ToTable("DraftRiskWarnings", Schema, table =>
            table.HasCheckConstraint("CK_DraftRiskWarnings_Facts", DraftRiskWarningFactsConstraint));
        warning.HasKey(x => new { x.CompanyId, x.DraftId, x.DraftVersion });
        warning.Property(x => x.Command).HasMaxLength(160).IsRequired();
        warning.Property(x => x.RecordedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        warning.Property(x => x.RiskSourceContract).HasMaxLength(128).IsRequired();
        warning.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        warning.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        warning.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // DEC-SAL-005 / AT-007: the recorded cancellation — append-only history beside the draft, at most one per draft.
    private void ConfigureDraftCancellations(ModelBuilder modelBuilder)
    {
        var cancellation = modelBuilder.Entity<DraftCancellationRow>();
        cancellation.ToTable("DraftCancellations", Schema, table =>
        {
            // The smallest version a cancellation can produce: create (1), one line (2), submit (3), approve (4), cancel (5).
            table.HasCheckConstraint("CK_DraftCancellations_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [Revision] >= 0 AND [DraftVersion] >= 5 AND LEN([CancelledBy]) > 0 AND LEN([Reason]) > 0 "
                + "AND LEN([ImpactToken]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_DraftCancellations_Impact", "ISJSON([ImpactJson]) = 1");
            table.HasCheckConstraint("CK_DraftCancellations_InvoicedServiceLines",
                "[InvoicedServiceLinesJson] IS NULL OR ISJSON([InvoicedServiceLinesJson]) = 1");
        });
        cancellation.HasKey(x => new { x.CompanyId, x.DraftId });
        cancellation.Property(x => x.CancelledBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        cancellation.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumCancellationReasonLength).IsRequired();
        cancellation.Property(x => x.ImpactToken).HasMaxLength(128).IsRequired();
        cancellation.Property(x => x.ImpactJson).HasColumnType("nvarchar(max)").IsRequired();
        cancellation.Property(x => x.InvoicedServiceLinesJson).HasColumnType("nvarchar(max)");
        cancellation.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        cancellation.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        cancellation.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // No 30 / SAT-D12: the recorded force-closure — append-only history beside the draft, at most one per draft; the impact the
    // user confirmed and every line's closed remainder as JSON.
    private void ConfigureDraftForceClosures(ModelBuilder modelBuilder)
    {
        var closure = modelBuilder.Entity<DraftForceClosureRow>();
        closure.ToTable("DraftForceClosures", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftForceClosures_Identity", ForceClosureIdentityConstraint);
            table.HasCheckConstraint("CK_DraftForceClosures_Impact", "ISJSON([ImpactJson]) = 1");
            table.HasCheckConstraint("CK_DraftForceClosures_Lines", "ISJSON([LinesJson]) = 1");
        });
        closure.HasKey(x => new { x.CompanyId, x.DraftId });
        closure.Property(x => x.ClosedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        closure.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumForceCloseReasonLength).IsRequired();
        closure.Property(x => x.ImpactToken).HasMaxLength(128).IsRequired();
        closure.Property(x => x.ImpactJson).HasColumnType("nvarchar(max)").IsRequired();
        closure.Property(x => x.LinesJson).HasColumnType("nvarchar(max)").IsRequired();
        closure.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        closure.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        closure.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D32: the recorded user closure of a "kapanmaya hazır" order — append-only history beside the draft, at most one per
    // draft; no reason (SAT-D215), no remainder.
    private void ConfigureDraftUserClosures(ModelBuilder modelBuilder)
    {
        var closure = modelBuilder.Entity<DraftUserClosureRow>();
        closure.ToTable("DraftUserClosures", Schema, table =>
            table.HasCheckConstraint("CK_DraftUserClosures_Identity", UserClosureIdentityConstraint));
        closure.HasKey(x => new { x.CompanyId, x.DraftId });
        closure.Property(x => x.ClosedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        closure.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        closure.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        closure.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D538: the recorded conversion of a credit order to cash — append-only history beside the draft, at most one per draft
    // ("geri dönüş yok"); its reason is required.
    private void ConfigureDraftCashConversions(ModelBuilder modelBuilder)
    {
        var conversion = modelBuilder.Entity<DraftCashConversionRow>();
        conversion.ToTable("DraftCashConversions", Schema, table =>
            table.HasCheckConstraint("CK_DraftCashConversions_Identity", CashConversionIdentityConstraint));
        conversion.HasKey(x => new { x.CompanyId, x.DraftId });
        conversion.Property(x => x.ConvertedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        conversion.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumCashConversionReasonLength).IsRequired();
        conversion.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        conversion.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        conversion.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>UX_DraftLegacyLineClaims_Active (YOL-D259): one old order line is claimed by at most one open order.</summary>
    internal const string ActiveLegacyLineClaimFilter = "[IsActive] = 1";

    /// <summary>The unique index whose violation means "this old order line is already on an open order" (409).</summary>
    internal const string ActiveLegacyLineClaimIndex = "UX_DraftLegacyLineClaims_Active";

    internal const string LegacyLineClaimIdentityConstraint =
        "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
        + "AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND LEN([LegacyOrderNo]) > 0 AND LEN([LegacyLineNo]) > 0";

    private void ConfigureDraftLegacyLineClaims(ModelBuilder modelBuilder)
    {
        var claim = modelBuilder.Entity<DraftLegacyLineClaimRow>();
        claim.ToTable("DraftLegacyLineClaims", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftLegacyLineClaims_Identity", LegacyLineClaimIdentityConstraint);
            table.HasTrigger("TR_DraftLegacyLineClaims_RejectMutation");
        });
        claim.HasKey(x => new { x.CompanyId, x.DraftId, x.LineId });
        claim.Property(x => x.LegacyOrderNo).HasMaxLength(SalesOrderDraft.MaximumLegacyOrderNoLength).IsRequired();
        claim.Property(x => x.LegacyLineNo).HasMaxLength(SalesOrderDraft.MaximumLegacyLineNoLength).IsRequired();
        claim.HasIndex(x => new { x.CompanyId, x.LegacyOrderNo, x.LegacyLineNo }).IsUnique().HasDatabaseName(ActiveLegacyLineClaimIndex)
            .HasFilter(ActiveLegacyLineClaimFilter);
        claim.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        claim.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D30 / SAT-D213: the recorded over-delivery approvals — append-only history beside the draft, numbered per line, one per
    // version step. The line stays as it is; a larger shipped total is approved again under the next number.
    private void ConfigureDraftOverDeliveryApprovals(ModelBuilder modelBuilder)
    {
        var approval = modelBuilder.Entity<DraftOverDeliveryApprovalRow>();
        approval.ToTable("DraftOverDeliveryApprovals", Schema, table =>
            table.HasCheckConstraint("CK_DraftOverDeliveryApprovals_Identity", OverDeliveryApprovalIdentityConstraint));
        approval.HasKey(x => new { x.CompanyId, x.DraftId, x.LineId, x.ApprovalNo });
        approval.HasIndex(x => new { x.CompanyId, x.DraftId, x.DraftVersion }).IsUnique()
            .HasDatabaseName("UX_DraftOverDeliveryApprovals_DraftVersion");
        approval.Property(x => x.Ordered).HasMaxLength(128).IsRequired();
        approval.Property(x => x.ApprovedShipped).HasMaxLength(128).IsRequired();
        approval.Property(x => x.ApprovedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        approval.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        approval.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        // The stored line identity is the line at that position (the review finding: LineNo alone let LineId name another line).
        approval.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D17: the recorded line closures - append-only history beside the draft, at most one per line, one per version step. The
    // line, its quantities and the approval axis stay as they are; the remainder is only counted as cancelled.
    private void ConfigureDraftLineClosures(ModelBuilder modelBuilder)
    {
        var closure = modelBuilder.Entity<DraftLineClosureRow>();
        closure.ToTable("DraftLineClosures", Schema, table =>
            table.HasCheckConstraint("CK_DraftLineClosures_Identity", LineClosureIdentityConstraint));
        closure.HasKey(x => new { x.CompanyId, x.DraftId, x.LineId });
        closure.HasIndex(x => new { x.CompanyId, x.DraftId, x.DraftVersion }).IsUnique()
            .HasDatabaseName("UX_DraftLineClosures_DraftVersion");
        closure.Property(x => x.Ordered).HasMaxLength(128).IsRequired();
        closure.Property(x => x.ShippedAtClosure).HasMaxLength(128).IsRequired();
        closure.Property(x => x.CancelledRemainder).HasMaxLength(128).IsRequired();
        closure.Property(x => x.ClosedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        closure.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        closure.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        closure.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        // The stored line identity is the line at that position (the review finding: LineNo alone let LineId name another line).
        closure.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        closure.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // SAT-D252..SAT-D255 / API-11: the recorded source plans - append-only history beside the draft, one row per planned line and
    // save (the current plan of a line is its row with the highest draft version). The line, its quantities, the revision and the
    // approval axis stay as they are; the plan reserves nothing and writes no other module's record.
    private void ConfigureDraftSourcePlanLines(ModelBuilder modelBuilder)
    {
        var plan = modelBuilder.Entity<DraftSourcePlanLineRow>();
        plan.ToTable("DraftSourcePlanLines", Schema, table =>
            table.HasCheckConstraint("CK_DraftSourcePlanLines_Identity", SourcePlanLineIdentityConstraint));
        plan.HasKey(x => new { x.CompanyId, x.DraftId, x.DraftVersion, x.LineId });
        plan.HasIndex(x => new { x.CompanyId, x.DraftId, x.LineId, x.DraftVersion })
            .HasDatabaseName("IX_DraftSourcePlanLines_Line");
        plan.Property(x => x.LineQuantity).HasPrecision(18, 3);
        plan.Property(x => x.LockedQuantity).HasPrecision(18, 3);
        plan.Property(x => x.StockQuantity).HasPrecision(18, 3);
        plan.Property(x => x.ProductionQuantity).HasPrecision(18, 3);
        plan.Property(x => x.PurchasingQuantity).HasPrecision(18, 3);
        plan.Property(x => x.SubcontractQuantity).HasPrecision(18, 3);
        plan.Property(x => x.SavedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        plan.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        plan.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        plan.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        plan.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        plan.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // Partial delivery (user decision 2026-09-30): the remainder changes and their decisions — append-only history beside the
    // draft. The line's approved quantity lives on the line row (the quantity revision's writable columns).
    private void ConfigureDraftRemainderChanges(ModelBuilder modelBuilder)
    {
        var change = modelBuilder.Entity<DraftRemainderChangeRow>();
        change.ToTable("DraftRemainderChanges", Schema, table =>
        {
            // The smallest version a request can produce: create (1), one line (2), submit (3), approve (4), request (5).
            table.HasCheckConstraint("CK_DraftRemainderChanges_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [ChangeNo] >= 1 AND [Revision] >= 0 AND [LineNo] >= 1 "
                + "AND [DraftVersion] >= 5 AND LEN([OrderedQuantityText]) > 0 AND LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_DraftRemainderChanges_Kind", RemainderKindConstraint);
            table.HasCheckConstraint("CK_DraftRemainderChanges_Floor", RemainderFloorConstraint);
        });
        change.HasKey(x => new { x.CompanyId, x.DraftId, x.ChangeNo });
        change.HasIndex(x => new { x.CompanyId, x.DraftId, x.DraftVersion }).IsUnique().HasDatabaseName("UX_DraftRemainderChanges_DraftVersion");
        change.Property(x => x.OrderedQuantityText).HasMaxLength(128).IsRequired();
        change.Property(x => x.RequestedQuantity).HasPrecision(18, 3);
        change.Property(x => x.RequestedQuantityText).HasMaxLength(128);
        change.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumRemainderReasonLength).IsRequired();
        change.Property(x => x.RequestedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        change.Property(x => x.LoadedQuantity).HasPrecision(18, 3);
        change.Property(x => x.ShippedQuantity).HasPrecision(18, 3);
        change.Property(x => x.DeliveredQuantity).HasPrecision(18, 3);
        change.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        change.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        change.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo })
            .OnDelete(DeleteBehavior.Restrict);
        // The stored line identity is the line at that position (the review finding: LineNo alone let LineId name another line).
        change.HasOne<DraftLineRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.LineNo, x.LineId })
            .OnDelete(DeleteBehavior.Restrict);
        change.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var decision = modelBuilder.Entity<DraftRemainderDecisionRow>();
        decision.ToTable("DraftRemainderDecisions", Schema, table =>
        {
            // The smallest version a decision can produce: the request's (5) plus the decision (6).
            table.HasCheckConstraint("CK_DraftRemainderDecisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ChangeNo] >= 1 AND [DraftVersion] >= 6 AND LEN([DecidedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_DraftRemainderDecisions_Outcome", RemainderOutcomeConstraint);
        });
        decision.HasKey(x => new { x.CompanyId, x.DraftId, x.ChangeNo });
        decision.HasIndex(x => new { x.CompanyId, x.DraftId, x.DraftVersion }).IsUnique().HasDatabaseName("UX_DraftRemainderDecisions_DraftVersion");
        decision.Property(x => x.DecidedBy).HasMaxLength(SalesOrderDraft.MaximumActorLength).IsRequired();
        decision.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumRemainderReasonLength);
        decision.Property(x => x.ResultQuantity).HasPrecision(18, 3);
        decision.Property(x => x.ResultQuantityText).HasMaxLength(128);
        decision.Property(x => x.LoadedQuantity).HasPrecision(18, 3);
        decision.Property(x => x.ShippedQuantity).HasPrecision(18, 3);
        decision.Property(x => x.DeliveredQuantity).HasPrecision(18, 3);
        decision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        decision.HasOne<DraftRemainderChangeRow>().WithOne()
            .HasForeignKey<DraftRemainderDecisionRow>(x => new { x.CompanyId, x.DraftId, x.ChangeNo })
            .HasPrincipalKey<DraftRemainderChangeRow>(x => new { x.CompanyId, x.DraftId, x.ChangeNo })
            .OnDelete(DeleteBehavior.Restrict);
        decision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // K3 Head B: the archived approved revisions and their lines — append-only history beside the draft.
    private void ConfigureDraftRevisions(ModelBuilder modelBuilder)
    {
        var revision = modelBuilder.Entity<DraftRevisionRow>();
        revision.ToTable("DraftRevisions", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftRevisions_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [DraftId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [Revision] >= 0 AND LEN([SubmittedBy]) > 0 AND LEN([ApprovedBy]) > 0 AND LEN([ArchivedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasCheckConstraint("CK_DraftRevisions_Money",
                "[MoneyProfileId] <> '00000000-0000-0000-0000-000000000000' AND LEN([MoneyProfileVersion]) > 0 AND [MoneyScale] >= 0");
            // DEC-SAL-002: a quantity revision's reason is non-blank; a price revision archives with none (AddRevisionReasons).
            table.HasCheckConstraint("CK_DraftRevisions_Reason", "[Reason] IS NULL OR LEN([Reason]) > 0");
        });
        revision.HasKey(x => new { x.CompanyId, x.DraftId, x.Revision });
        revision.Property(x => x.SubmittedBy).HasMaxLength(128).IsRequired();
        revision.Property(x => x.ApprovedBy).HasMaxLength(128).IsRequired();
        revision.Property(x => x.ArchivedBy).HasMaxLength(128).IsRequired();
        revision.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        revision.Property(x => x.MoneyProfileVersion).HasMaxLength(128).IsRequired();
        revision.Property(x => x.Reason).HasMaxLength(SalesOrderDraft.MaximumRevisionReasonLength);
        revision.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        revision.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<DraftRevisionLineRow>();
        line.ToTable("DraftRevisionLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftRevisionLines_Identity",
                "[LineNo] >= 1 AND [LineId] <> '00000000-0000-0000-0000-000000000000' AND [ProductId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderUnitId] <> '00000000-0000-0000-0000-000000000000' AND LEN([QuantityText]) > 0");
            table.HasCheckConstraint("CK_DraftRevisionLines_Price",
                "([UnitPrice] IS NULL AND [PriceUnitId] IS NULL) OR ([UnitPrice] IS NOT NULL AND [PriceUnitId] IS NOT NULL)");
            table.HasCheckConstraint("CK_DraftRevisionLines_Pricing",
                "[PricingJson] IS NULL OR ([UnitPrice] IS NOT NULL AND ISJSON([PricingJson]) = 1)");
            table.HasCheckConstraint("CK_DraftRevisionLines_Tax", "[TaxJson] IS NULL OR ISJSON([TaxJson]) = 1");
            table.HasCheckConstraint("CK_DraftRevisionLines_CertificateRequest", CertificateRequestConstraint);
        });
        line.HasKey(x => new { x.CompanyId, x.DraftId, x.Revision, x.LineNo });
        line.HasIndex(x => new { x.CompanyId, x.DraftId, x.Revision, x.LineId }).IsUnique().HasDatabaseName("UX_DraftRevisionLines_LineId");
        line.Property(x => x.ProductVersion).HasMaxLength(128).IsRequired();
        line.Property(x => x.QuantityText).HasMaxLength(128).IsRequired();
        line.Property(x => x.UnitPrice).HasMaxLength(128);
        line.Property(x => x.DiscountPercent).HasMaxLength(128);
        line.Property(x => x.PricingJson).HasColumnType("nvarchar(max)");
        line.Property(x => x.TaxJson).HasColumnType("nvarchar(max)");
        line.Property(x => x.CertificateRequest).HasMaxLength(MaterialCertificateRequestsV1.MaxLength).IsRequired();
        line.HasOne<DraftRevisionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.DraftId, x.Revision })
            .HasPrincipalKey(x => new { x.CompanyId, x.DraftId, x.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // API-04: the header an archived approved revision was approved with — one row per archive, append-only.
        var header = modelBuilder.Entity<DraftRevisionHeaderRow>();
        header.ToTable("DraftRevisionHeaders", Schema, table =>
        {
            table.HasCheckConstraint("CK_DraftRevisionHeaders_Identity",
                "[PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_DraftRevisionHeaders_References",
                "(([DeliveryAddressId] IS NULL AND [DeliveryAddressVersion] IS NULL) OR ([DeliveryAddressId] IS NOT NULL AND [DeliveryAddressVersion] IS NOT NULL)) "
                + "AND (([ContactId] IS NULL AND [ContactVersion] IS NULL) OR ([ContactId] IS NOT NULL AND [ContactVersion] IS NOT NULL))");
            table.HasCheckConstraint("CK_DraftRevisionHeaders_HeaderRevision", HeaderRevisionConstraint);
            table.HasCheckConstraint("CK_DraftRevisionHeaders_BuyerTax", "[BuyerTaxJson] IS NULL OR ISJSON([BuyerTaxJson]) = 1");
        });
        header.HasKey(x => new { x.CompanyId, x.DraftId, x.Revision });
        header.Property(x => x.DeliveryAddressVersion).HasMaxLength(128);
        header.Property(x => x.ContactVersion).HasMaxLength(128);
        header.Property(x => x.DueTermsJson).HasColumnType("nvarchar(max)");
        header.Property(x => x.BuyerTaxJson).HasColumnType("nvarchar(max)");
        header.HasOne<DraftRevisionRow>().WithOne()
            .HasForeignKey<DraftRevisionHeaderRow>(x => new { x.CompanyId, x.DraftId, x.Revision })
            .HasPrincipalKey<DraftRevisionRow>(x => new { x.CompanyId, x.DraftId, x.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        header.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    /// <summary>SAT-D132: the quote revision's due terms, when present, are JSON (the shape is the store's strict reader's).</summary>
    internal const string QuoteRevisionDueTermsCheck = "[DueTermsJson] IS NULL OR ISJSON([DueTermsJson]) = 1";

    /// <summary>API-04: a present sales owner is a real id; present due terms are JSON (the shape is the store's strict reader's).</summary>
    private const string HeaderRevisionConstraint =
        "([SalesOwnerUserId] IS NULL OR [SalesOwnerUserId] <> '00000000-0000-0000-0000-000000000000') "
        + "AND ([DueTermsJson] IS NULL OR ISJSON([DueTermsJson]) = 1)";

    // API-07 (SAT-D153…D162): the single-shipment risk exceptions and their attempts.
    private void ConfigureShipmentRiskExceptions(ModelBuilder modelBuilder)
    {
        var exception = modelBuilder.Entity<ShipmentRiskExceptionRow>();
        exception.ToTable("ShipmentRiskExceptions", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRiskExceptions_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [LoadingInstructionId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ExceptionNo] >= 1");
            table.HasCheckConstraint("CK_ShipmentRiskExceptions_State", ShipmentRiskExceptionStateConstraint);
            table.HasCheckConstraint("CK_ShipmentRiskExceptions_Decision", ShipmentRiskExceptionDecisionConstraint);
            table.HasCheckConstraint("CK_ShipmentRiskExceptions_MakerChecker", ShipmentRiskExceptionMakerCheckerConstraint);
            table.HasCheckConstraint("CK_ShipmentRiskExceptions_Text",
                "LEN([Reason]) > 0 AND LEN([RequestedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasTrigger(ShipmentRiskExceptionGuardTrigger);
        });
        exception.HasKey(x => x.Id);
        exception.HasAlternateKey(x => new { x.CompanyId, x.Id });
        exception.Property(x => x.Id).ValueGeneratedNever();
        exception.Property(x => x.Reason).HasMaxLength(SalesShipmentRiskException.MaximumReasonLength).IsRequired();
        exception.Property(x => x.RequestedBy).HasMaxLength(SalesShipmentRiskException.MaximumActorLength).IsRequired();
        exception.Property(x => x.DecidedBy).HasMaxLength(SalesShipmentRiskException.MaximumActorLength);
        exception.Property(x => x.RejectionReason).HasMaxLength(SalesShipmentRiskException.MaximumReasonLength);
        exception.Property(x => x.ValidOn).HasColumnType("date");
        exception.Property(x => x.Version).IsConcurrencyToken();
        exception.Property(x => x.RowVersion).IsRowVersion();
        exception.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        exception.HasIndex(x => new { x.CompanyId, x.OrderId, x.ExceptionNo }).IsUnique().HasDatabaseName("UX_ShipmentRiskExceptions_No");
        exception.HasIndex(x => new { x.CompanyId, x.OrderId, x.LoadingInstructionId }).IsUnique()
            .HasFilter(PendingShipmentRiskExceptionFilter).HasDatabaseName("UX_ShipmentRiskExceptions_PendingShipment");
        exception.HasIndex(x => new { x.CompanyId, x.OrderId, x.LoadingInstructionId, x.ExceptionNo })
            .HasDatabaseName("IX_ShipmentRiskExceptions_Shipment");
        exception.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        exception.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        exception.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<ShipmentRiskExceptionAttemptRow>();
        attempt.ToTable("ShipmentRiskExceptionAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRiskExceptionAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_ShipmentRiskExceptionAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_ShipmentRiskExceptionAttempts_Command", ShipmentRiskExceptionAttemptCommandConstraint);
            table.HasCheckConstraint("CK_ShipmentRiskExceptionAttempts_Outcome", ShipmentRiskExceptionAttemptOutcomeConstraint);
            table.HasTrigger(ShipmentRiskExceptionAttemptGuardTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<ShipmentRiskExceptionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExceptionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        // LOJ-D19, SAT-D285: the Logistics usage mirror; one row per shipment and kind, one shipment per exception and kind.
        var usage = modelBuilder.Entity<ShipmentRiskExceptionUsageRow>();
        usage.ToTable("ShipmentRiskExceptionUsages", Schema, table =>
        {
            table.HasCheckConstraint("CK_ShipmentRiskExceptionUsages_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [ShipmentId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ExceptionId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LoadingInstructionId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SourceEventId] <> '00000000-0000-0000-0000-000000000000' AND [ExceptionNo] >= 1");
            table.HasCheckConstraint("CK_ShipmentRiskExceptionUsages_Kind", ShipmentRiskExceptionUsageKindConstraint);
            table.HasCheckConstraint("CK_ShipmentRiskExceptionUsages_Text", "LEN([SourceName]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasTrigger(ShipmentRiskExceptionUsageGuardTrigger);
        });
        usage.HasKey(x => new { x.CompanyId, x.ShipmentId, x.Kind });
        usage.Property(x => x.SourceName).HasMaxLength(ShipmentRiskExceptionUsageSourceNameLength).UseCollation(IdentityCollation)
            .IsRequired();
        usage.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        usage.Property(x => x.CausationId).HasMaxLength(128);
        usage.HasIndex(x => new { x.CompanyId, x.ExceptionId, x.Kind }).IsUnique()
            .HasDatabaseName("UX_ShipmentRiskExceptionUsages_Exception");
        usage.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        usage.HasOne<ShipmentRiskExceptionRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ExceptionId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        usage.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // API-40 (SAT-D288…SAT-D294): the recorded customer return invoices and their attempts.
    private void ConfigureCustomerReturns(ModelBuilder modelBuilder)
    {
        var customerReturn = modelBuilder.Entity<CustomerReturnRow>();
        customerReturn.ToTable("CustomerReturns", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturns_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OriginalInvoiceId] <> '00000000-0000-0000-0000-000000000000' AND [PartyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND ([ShipmentId] IS NULL OR [ShipmentId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_CustomerReturns_State", "[State] IN (1, 2, 3, 4, 5, 6, 7)");
            table.HasCheckConstraint("CK_CustomerReturns_Facts", CustomerReturnFactsConstraint);
            table.HasCheckConstraint("CK_CustomerReturns_MakerChecker", CustomerReturnMakerCheckerConstraint);
            table.HasCheckConstraint("CK_CustomerReturns_Scale", "[AmountScale] >= 0 AND [AmountScale] <= 8");
            table.HasCheckConstraint("CK_CustomerReturns_Rate", CustomerReturnRateConstraint);
            table.HasCheckConstraint("CK_CustomerReturns_Lines", "ISJSON([LinesJson]) = 1 AND [LineCount] >= 1");
            table.HasCheckConstraint("CK_CustomerReturns_Text",
                "LEN([OriginalDocumentNo]) > 0 AND LEN([CustomerDocumentNo]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasTrigger(CustomerReturnGuardTrigger);
        });
        customerReturn.HasKey(x => x.Id);
        customerReturn.HasAlternateKey(x => new { x.CompanyId, x.Id });
        customerReturn.Property(x => x.Id).ValueGeneratedNever();
        customerReturn.Property(x => x.OriginalDocumentNo).HasMaxLength(SalesInvoice.MaximumDocumentNoLength).IsRequired();
        customerReturn.Property(x => x.CustomerDocumentNo).HasMaxLength(SalesCustomerReturn.MaximumCustomerDocumentNoLength)
            .UseCollation(IdentityCollation).IsRequired();
        customerReturn.Property(x => x.CustomerDocumentDate).HasColumnType("date");
        customerReturn.Property(x => x.ExchangeRate).HasPrecision(28, 10);
        customerReturn.Property(x => x.CreatedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength).IsRequired();
        customerReturn.Property(x => x.SubmittedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.ApprovedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.FinalizedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.RejectedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.RejectionReason).HasMaxLength(SalesCustomerReturn.MaximumReasonLength);
        customerReturn.Property(x => x.CancelledBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.CancellationReason).HasMaxLength(SalesCustomerReturn.MaximumReasonLength);
        customerReturn.Property(x => x.FinanceClosedBy).HasMaxLength(SalesCustomerReturn.MaximumActorLength);
        customerReturn.Property(x => x.FinanceClosureReason).HasMaxLength(SalesCustomerReturn.MaximumReasonLength);
        customerReturn.Property(x => x.FinanceRefusalCode).HasMaxLength(SalesCustomerReturn.MaximumFinanceRefusalCodeLength);
        customerReturn.Property(x => x.NetAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.VatAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.WithholdingAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.LineTotalAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.FunctionalNetAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.FunctionalVatAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.FunctionalWithholdingAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.FunctionalLineTotalAmount).HasPrecision(28, 8);
        customerReturn.Property(x => x.LinesJson).HasColumnType("nvarchar(max)").IsRequired();
        customerReturn.Property(x => x.Version).IsConcurrencyToken();
        customerReturn.Property(x => x.RowVersion).IsRowVersion();
        customerReturn.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        customerReturn.HasIndex(x => new { x.CompanyId, x.PartyId, x.CustomerDocumentNo }).IsUnique()
            .HasDatabaseName("UX_CustomerReturns_CustomerDocument");
        customerReturn.HasIndex(x => new { x.CompanyId, x.OriginalInvoiceId, x.FinalizationSequence }).IsUnique()
            .HasFilter(CustomerReturnFinalizationSequenceFilter).HasDatabaseName("UX_CustomerReturns_FinalizationSequence");
        customerReturn.HasIndex(x => new { x.CompanyId, x.CreatedAtUtc }).HasDatabaseName("IX_CustomerReturns_Created");
        customerReturn.HasIndex(x => new { x.CompanyId, x.CustomerDocumentDate })
            .HasDatabaseName("IX_CustomerReturns_CustomerDocumentDate");
        customerReturn.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        customerReturn.HasOne<InvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OriginalInvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        customerReturn.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<CustomerReturnAttemptRow>();
        attempt.ToTable("CustomerReturnAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND LEN([ActorId]) > 0 AND ([TargetId] IS NULL OR [TargetId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Command", CustomerReturnAttemptCommandConstraint);
            table.HasCheckConstraint("CK_CustomerReturnAttempts_Outcome", CustomerReturnAttemptOutcomeConstraint);
            table.HasTrigger(CustomerReturnAttemptGuardTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<CustomerReturnRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.CustomerReturnId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // S-11 (SAT-D28, NS-13, SAT-D346): the sales contracts and their attempts.
    private void ConfigureContracts(ModelBuilder modelBuilder)
    {
        var contract = modelBuilder.Entity<ContractRow>();
        contract.ToTable("Contracts", Schema, table =>
        {
            table.HasCheckConstraint("CK_Contracts_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ContractNo] >= 1");
            table.HasCheckConstraint("CK_Contracts_StateAxis", "[State] IN (1, 2, 3)");
            table.HasCheckConstraint("CK_Contracts_State", ContractStateConstraint);
            table.HasCheckConstraint("CK_Contracts_MakerChecker", ContractMakerCheckerConstraint);
            table.HasCheckConstraint("CK_Contracts_Validity", ContractValidityConstraint);
            table.HasCheckConstraint("CK_Contracts_Money", "[MoneyScale] >= 0 AND [MoneyScale] <= 8 AND LEN([MoneyProfileVersion]) > 0");
            table.HasCheckConstraint("CK_Contracts_DiscountLimit", ContractDiscountLimitConstraint);
            table.HasCheckConstraint("CK_Contracts_Json", "ISJSON([InstallmentsJson]) = 1 AND ISJSON([DiscountRulesJson]) = 1");
            table.HasCheckConstraint("CK_Contracts_Text",
                "LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0 AND ([Clauses] IS NULL OR LEN([Clauses]) > 0)");
            table.HasTrigger(ContractGuardTrigger);
        });
        contract.HasKey(x => x.Id);
        contract.HasAlternateKey(x => new { x.CompanyId, x.Id });
        contract.Property(x => x.Id).ValueGeneratedNever();
        contract.Property(x => x.MoneyProfileVersion).HasMaxLength(128).IsRequired();
        contract.Property(x => x.ValidFrom).HasColumnType("date");
        contract.Property(x => x.ValidThrough).HasColumnType("date");
        contract.Property(x => x.InstallmentsJson).HasColumnType("nvarchar(max)").IsRequired();
        contract.Property(x => x.DiscountRulesJson).HasColumnType("nvarchar(max)").IsRequired();
        contract.Property(x => x.Clauses).HasMaxLength(SalesContract.MaximumClausesLength);
        contract.Property(x => x.DiscountLimitPercent).HasPrecision(7, SalesContract.RateScale);
        contract.Property(x => x.CreatedBy).HasMaxLength(SalesContract.MaximumActorLength).IsRequired();
        contract.Property(x => x.DecidedBy).HasMaxLength(SalesContract.MaximumActorLength);
        contract.Property(x => x.RejectionReason).HasMaxLength(SalesContract.MaximumReasonLength);
        contract.Property(x => x.Version).IsConcurrencyToken();
        contract.Property(x => x.RowVersion).IsRowVersion();
        contract.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        contract.HasIndex(x => new { x.CompanyId, x.ContractNo }).IsUnique().HasDatabaseName("UX_Contracts_No");
        contract.HasIndex(x => new { x.CompanyId, x.PartyId, x.ValidFrom }).HasDatabaseName("IX_Contracts_Party");
        contract.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        contract.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<ContractAttemptRow>();
        attempt.ToTable("ContractAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_ContractAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 "
                + "AND LEN([ActorId]) > 0 AND ([ContractId] IS NULL OR [ContractId] <> '00000000-0000-0000-0000-000000000000')");
            table.HasCheckConstraint("CK_ContractAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_ContractAttempts_Command", ContractAttemptCommandConstraint);
            table.HasCheckConstraint("CK_ContractAttempts_Outcome", ContractAttemptOutcomeConstraint);
            table.HasTrigger(ContractAttemptGuardTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<ContractRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.ContractId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // WP13 (YOL-D11): the signed approval records of sales orders and their attempts.
    private void ConfigureOrderSignedApprovals(ModelBuilder modelBuilder)
    {
        var approval = modelBuilder.Entity<OrderSignedApprovalRow>();
        approval.ToTable("OrderSignedApprovals", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderSignedApprovals_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [OrderId] <> '00000000-0000-0000-0000-000000000000' AND [OrderRevision] >= 0 AND [OrderVersion] >= 1");
            table.HasCheckConstraint("CK_OrderSignedApprovals_Document", OrderSignedApprovalDocumentConstraint);
            table.HasCheckConstraint("CK_OrderSignedApprovals_State", OrderSignedApprovalStateConstraint);
            table.HasCheckConstraint("CK_OrderSignedApprovals_Text", "LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0");
            table.HasTrigger(OrderSignedApprovalGuardTrigger);
        });
        approval.HasKey(x => x.Id);
        approval.HasAlternateKey(x => new { x.CompanyId, x.Id });
        approval.Property(x => x.Id).ValueGeneratedNever();
        approval.Property(x => x.DocumentSha256).HasMaxLength(SalesOrderSignedApproval.Sha256Length).IsUnicode(false)
            .IsFixedLength().UseCollation(IdentityCollation).IsRequired();
        approval.Property(x => x.RecordedBy).HasMaxLength(SalesOrderSignedApproval.MaximumActorLength).IsRequired();
        approval.Property(x => x.DeactivatedBy).HasMaxLength(SalesOrderSignedApproval.MaximumActorLength);
        approval.Property(x => x.DeactivationReason).HasMaxLength(SalesOrderSignedApproval.MaximumReasonLength);
        approval.Property(x => x.Version).IsConcurrencyToken();
        approval.Property(x => x.RowVersion).IsRowVersion();
        approval.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        approval.HasIndex(x => new { x.CompanyId, x.OrderId }).IsUnique().HasFilter(OrderSignedApprovalActiveFilter)
            .HasDatabaseName("UX_OrderSignedApprovals_Active");
        approval.HasIndex(x => new { x.CompanyId, x.OrderId, x.RecordedAtUtc }).HasDatabaseName("IX_OrderSignedApprovals_Order");
        approval.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<OrderSignedApprovalAttemptRow>();
        attempt.ToTable("OrderSignedApprovalAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_OrderSignedApprovalAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [OrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_OrderSignedApprovalAttempts_Hashes", "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_OrderSignedApprovalAttempts_Command", OrderSignedApprovalAttemptCommandConstraint);
            table.HasCheckConstraint("CK_OrderSignedApprovalAttempts_Outcome", OrderSignedApprovalAttemptOutcomeConstraint);
            table.HasTrigger(OrderSignedApprovalAttemptGuardTrigger);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.RefusalJson).HasColumnType("nvarchar(max)");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<DraftRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.OrderId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    // F2 (SAT-D309/D312, LOJ-D4/D9/D12): the subcontract service invoice drafts, their service lines and their attempts.
    private void ConfigureSubcontractServiceInvoices(ModelBuilder modelBuilder)
    {
        var invoice = modelBuilder.Entity<SubcontractServiceInvoiceRow>();
        invoice.ToTable("SubcontractServiceInvoices", Schema, table =>
        {
            table.HasTrigger("TR_SubcontractServiceInvoices_Lifecycle");
            table.UseSqlOutputClause(false);
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_Identity",
                "[Id] <> '00000000-0000-0000-0000-000000000000' AND [CompanyId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [PartyId] <> '00000000-0000-0000-0000-000000000000' AND [CompanyAccountId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [CurrencyId] <> '00000000-0000-0000-0000-000000000000' AND [MoneyProfileId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [SalesOrderId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [LoadingInstructionId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [WeighingId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_State", SubcontractServiceInvoiceStateConstraint);
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_Source", SubcontractServiceInvoiceSourceConstraint);
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_Version", "[Version] >= 1");
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_Scale", "[AmountScale] >= 0 AND [AmountScale] <= 8");
            table.HasCheckConstraint("CK_SubcontractServiceInvoices_Text",
                "LEN([DocumentNo]) > 0 AND LEN([MoneyProfileVersion]) > 0 AND LEN([CreatedBy]) > 0 AND LEN([CorrelationId]) > 0");
        });
        invoice.HasKey(x => x.Id);
        invoice.HasAlternateKey(x => new { x.CompanyId, x.Id });
        invoice.Property(x => x.Id).ValueGeneratedNever();
        invoice.Property(x => x.DocumentNo).HasMaxLength(SalesSubcontractServiceInvoice.MaximumDocumentNoLength).IsRequired();
        invoice.Property(x => x.Version).IsConcurrencyToken();
        invoice.Property(x => x.RowVersion).IsRowVersion();
        invoice.Property(x => x.BusinessDate).HasColumnType("date");
        invoice.Property(x => x.MoneyProfileVersion).HasMaxLength(SalesSubcontractServiceInvoice.MaximumMoneyProfileVersionLength)
            .IsRequired();
        invoice.Property(x => x.NetKgText).HasMaxLength(SalesSubcontractServiceInvoice.MaximumQuantityTextLength).IsUnicode(false)
            .IsRequired();
        invoice.Property(x => x.CreatedBy).HasMaxLength(SalesSubcontractServiceInvoice.MaximumActorLength).IsRequired();
        invoice.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        invoice.HasIndex(x => new { x.CompanyId, x.DocumentNo }).IsUnique().HasDatabaseName("UX_SubcontractServiceInvoices_DocumentNo");
        invoice.HasIndex(x => new { x.CompanyId, x.LoadingInstructionId, x.WeighingId, x.SalesOrderId }).IsUnique()
            .HasFilter("[State] IN (1,2,3,6)")
            .HasDatabaseName("UX_SubcontractServiceInvoices_Weighing");
        invoice.HasIndex(x => new { x.CompanyId, x.SalesOrderId }).HasDatabaseName("IX_SubcontractServiceInvoices_Order");
        // The Serializable owner claim reads all states, including an initially empty range.
        invoice.HasIndex(x => new { x.CompanyId, x.LoadingInstructionId, x.WeighingId })
            .HasDatabaseName("IX_SubcontractServiceInvoices_ClaimRange");
        invoice.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        invoice.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var line = modelBuilder.Entity<SubcontractServiceInvoiceLineRow>();
        line.ToTable("SubcontractServiceInvoiceLines", Schema, table =>
        {
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_LineNo", "[LineNo] >= 1 AND [PriceBasisRevision] >= 0");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_Identity",
                "[LineId] <> '00000000-0000-0000-0000-000000000000' AND [SalesOrderLineId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND [ProductId] <> '00000000-0000-0000-0000-000000000000' AND [UnitId] <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_Quantity", "[Quantity] > 0 AND LEN([QuantityText]) > 0");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_Amounts",
                "LEN([NetUnitPrice]) > 0 AND [VatPercent] >= 0 AND [VatPercent] <= 100 AND ([WithholdingShare] IS NULL OR "
                + "([WithholdingShare] > 0 AND [WithholdingShare] <= 1)) AND [NetAmount] >= 0 AND [VatAmount] >= 0 AND [WithholdingAmount] >= 0");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceLines_Json",
                "ISJSON([TaxJson]) = 1 AND ([PricingJson] IS NULL OR ISJSON([PricingJson]) = 1)");
        });
        line.HasKey(x => new { x.CompanyId, x.InvoiceId, x.LineNo });
        line.HasIndex(x => new { x.CompanyId, x.LineId }).IsUnique().HasDatabaseName("UX_SubcontractServiceInvoiceLines_LineId");
        line.Property(x => x.Quantity).HasPrecision(18, SalesSubcontractServiceInvoiceRows.QuantityStoredScale);
        line.Property(x => x.QuantityText).HasMaxLength(SalesSubcontractServiceInvoice.MaximumQuantityTextLength).IsRequired();
        line.Property(x => x.UnitPrice).HasMaxLength(64);
        line.Property(x => x.DiscountPercent).HasMaxLength(64);
        line.Property(x => x.PricingJson).HasColumnType("nvarchar(max)");
        line.Property(x => x.TaxJson).HasColumnType("nvarchar(max)").IsRequired();
        line.Property(x => x.NetUnitPrice).HasMaxLength(64).IsUnicode(false).IsRequired();
        line.Property(x => x.VatPercent).HasPrecision(9, 4);
        line.Property(x => x.WithholdingShare).HasPrecision(18, 10);
        line.Property(x => x.NetAmount).HasPrecision(28, 8);
        line.Property(x => x.VatAmount).HasPrecision(28, 8);
        line.Property(x => x.WithholdingAmount).HasPrecision(28, 8);
        line.HasOne<SubcontractServiceInvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        line.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);

        var attempt = modelBuilder.Entity<SubcontractServiceInvoiceAttemptRow>();
        attempt.ToTable("SubcontractServiceInvoiceAttempts", Schema, table =>
        {
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceAttempts_Identity",
                "[CompanyId] <> '00000000-0000-0000-0000-000000000000' AND [InvoiceId] <> '00000000-0000-0000-0000-000000000000' "
                + "AND LEN([CommandName]) > 0 AND LEN([CorrelationId]) > 0 AND LEN([ActorId]) > 0");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceAttempts_Hashes",
                "LEN([IdempotencyKeyHash]) = 64 AND LEN([RequestHash]) = 64");
            table.HasCheckConstraint("CK_SubcontractServiceInvoiceAttempts_Command", SubcontractServiceInvoiceAttemptCommandConstraint);
        });
        attempt.HasKey(x => new { x.CompanyId, x.CommandName, x.IdempotencyKeyHash });
        attempt.Property(x => x.CommandName).HasMaxLength(160).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.IdempotencyKeyHash).HasMaxLength(64).IsUnicode(false).UseCollation(IdentityCollation).IsRequired();
        attempt.Property(x => x.RequestHash).HasMaxLength(64).IsUnicode(false).IsRequired();
        attempt.Property(x => x.ActorId).HasMaxLength(128).IsRequired();
        attempt.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
        attempt.HasIndex(x => new { x.CompanyId, x.InvoiceId }).IsUnique().HasDatabaseName("UX_SubcontractServiceInvoiceAttempts_InvoiceId");
        attempt.HasOne<OrganizationCompanyReference>().WithMany().HasForeignKey(x => x.CompanyId)
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasOne<SubcontractServiceInvoiceRow>().WithMany()
            .HasForeignKey(x => new { x.CompanyId, x.InvoiceId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id })
            .OnDelete(DeleteBehavior.Restrict);
        attempt.HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);
    }

    private void ApplyWriteGuards()
    {
        SalesAuditEventTenantGuard.Validate(this, companyContext);

        foreach (var entry in ChangeTracker.Entries<ISalesTenantRow>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            if (entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException("Satış taslağı kayıtları silinmez; değişiklik yeni bir revizyondur (T33).");
            }

            if (entry.Entity.CompanyId == Guid.Empty)
            {
                throw new InvalidOperationException("Satış kaydı CompanyId olmadan yazılamaz.");
            }

            if (!companyContext.IsResolved || entry.Entity.CompanyId != companyContext.CompanyId)
            {
                throw new InvalidOperationException("Satış kaydı yalnız aktif şirket bağlamında ve o şirket için yazılır.");
            }

            if (entry.State == EntityState.Modified)
            {
                string[] allowed = entry.Entity switch
                {
                    DraftNumberRow => [nameof(DraftNumberRow.Next), nameof(DraftNumberRow.UpdatedAtUtc)],
                    // SALES-A1: the header moves only along the approval axis (state, facts, time; the version is the token);
                    // K3 Head B: and its commercial revision number, which the archived history explains; DEC-SAL-005: and its
                    // lifecycle State, Draft → Cancelled only (checked below), which the appended cancellation row explains; No 30:
                    // or Draft → Closed, which the appended force-closure row explains.
                    DraftRow =>
                    [
                        nameof(DraftRow.UpdatedAtUtc), nameof(DraftRow.ApprovalState), nameof(DraftRow.SubmittedBy), nameof(DraftRow.SubmittedAtUtc),
                        nameof(DraftRow.DecidedBy), nameof(DraftRow.DecidedAtUtc), nameof(DraftRow.RejectionReason), nameof(DraftRow.Revision),
                        nameof(DraftRow.State), nameof(DraftRow.CustomerAcceptedRevision), nameof(DraftRow.CustomerAcceptedBy),
                        nameof(DraftRow.CustomerAcceptedAtUtc),
                        // API-04 (DEC-SAL-002) — a DELIBERATE widening of "the header moves only along its axes", declared here
                        // and in the PR: the header revision moves the customer, the currency with its money profile, the
                        // delivery references, the sales owner and the due terms (the approved values stay in the archived
                        // revision's header row). The business date, note, document number, creator and the other owner
                        // references stay immutable (the persistence test pins both halves).
                        nameof(DraftRow.PartyId), nameof(DraftRow.CompanyAccountId), nameof(DraftRow.CurrencyId),
                        nameof(DraftRow.MoneyOperation), nameof(DraftRow.MoneyProfileId), nameof(DraftRow.MoneyProfileVersion),
                        nameof(DraftRow.MoneyEffectiveOn), nameof(DraftRow.MoneyIsActive), nameof(DraftRow.MoneyEffectiveFrom),
                        nameof(DraftRow.MoneyEffectiveThrough), nameof(DraftRow.MoneyScale),
                        nameof(DraftRow.DeliveryAddressId), nameof(DraftRow.DeliveryAddressVersion), nameof(DraftRow.ContactId),
                        nameof(DraftRow.ContactVersion), nameof(DraftRow.SalesOwnerUserId), nameof(DraftRow.DueTermsJson),
                        // MOD-03 → Sales (SAT-D140, SAT-D105): the buyer tax situation moves under a header revision.
                        nameof(DraftRow.BuyerTaxJson),
                    ],
                    // K3 Head B — a DELIBERATE narrowing of "lines never change", declared here and in the PR: ONLY the three
                    // commercial columns may change, under a commercial revision; DEC-SAL-002 widens it by exactly the ordered
                    // quantity and its verbatim text, under a quantity revision (the approved values stay in the archived
                    // revision's lines). Identity, product, unit and slice columns stay immutable (the persistence test pins both halves).
                    DraftLineRow =>
                    [
                        nameof(DraftLineRow.UnitPrice), nameof(DraftLineRow.PriceUnitId), nameof(DraftLineRow.DiscountPercent),
                        // AT-018 / AT-021: the pricing detail moves with the three commercial columns, under a commercial revision.
                        nameof(DraftLineRow.PricingJson),
                        nameof(DraftLineRow.Quantity), nameof(DraftLineRow.QuantityText),
                        // SAT-D556: the certificate request moves with a quantity revision (its reason, a new revision) or its withdrawal.
                        nameof(DraftLineRow.CertificateRequest),
                        // MOD-03 → Sales (SAT-D93/D97/D105): the tax snapshot moves under a commercial revision or a buyer tax change.
                        nameof(DraftLineRow.TaxJson),
                        // SAT-D167 (EK24): a line revision passivates a line — its removal revision and replacement, null → value once
                        // (checked below); the line is never deleted and nothing else of it moves with them.
                        nameof(DraftLineRow.RemovedInRevision), nameof(DraftLineRow.ReplacedByLineId),
                        // SAT-D211 (EK36): a rejection reverts the rejected revision's removal — RemovedInRevision R → null with
                        // ReinstatedInRevision → R (checked below); nothing else of the line moves with them.
                        nameof(DraftLineRow.ReinstatedInRevision),
                    ],
                    // DEC-SAL-003: the delivery schedule is APPEND-ONLY — a change adds a schedule and its dates and moves
                    // only the header's version (the token) and UpdatedAtUtc, both already admitted above. Nothing of an
                    // added schedule may change afterwards: no column is admitted.
                    DraftDeliveryScheduleRow => [],
                    DraftDeliveryScheduleDateRow => [],
                    // API-04: an archived revision's header is APPEND-ONLY — no column may change afterwards.
                    DraftRevisionHeaderRow => [],
                    // DEC-SAL-005: a recorded cancellation is APPEND-ONLY — no column of it may change afterwards.
                    DraftCancellationRow => [],
                    // SAT-D115: a recorded customer rejection is APPEND-ONLY — no column of it may change afterwards.
                    DraftCustomerRejectionRow => [],
                    // F-018 / plan S1: a recorded credit limit warning is APPEND-ONLY — no column of it may change afterwards.
                    DraftRiskWarningRow => [],
                    DraftMarginCostRow => [],
                    // SAT-D437: a pinned theoretical kg/unit is APPEND-ONLY — no column of it may change afterwards.
                    DraftLineKilogramsPerUnitRow => [],
                    // No 30 / SAT-D12: a recorded force-closure is APPEND-ONLY — no column of it may change afterwards.
                    DraftForceClosureRow => [],
                    // SAT-D32: a recorded user closure is APPEND-ONLY — no column of it may change afterwards.
                    DraftUserClosureRow => [],
                    // SAT-D30 / SAT-D213: a recorded over-delivery approval is APPEND-ONLY — no column of it may change afterwards.
                    DraftOverDeliveryApprovalRow => [],
                    // SAT-D17: a recorded line closure is APPEND-ONLY - no column of it may change afterwards.
                    DraftLineClosureRow => [],
                    // SAT-D252..SAT-D255: a recorded source plan line is APPEND-ONLY - a new save is a new row.
                    DraftSourcePlanLineRow => [],
                    // Partial delivery: a remainder request and its decision are APPEND-ONLY — no column may change afterwards.
                    DraftRemainderChangeRow => [],
                    DraftRemainderDecisionRow => [],
                    // API-20: a counter moves its counter only (the version is its token).
                    DocumentCounterRow => [nameof(DocumentCounterRow.Next), nameof(DocumentCounterRow.UpdatedAtUtc)],
                    // API-21: a request moves only along its decision; its lines never change.
                    RequestRow =>
                    [
                        nameof(RequestRow.State), nameof(RequestRow.DecidedBy), nameof(RequestRow.DecidedAtUtc),
                        nameof(RequestRow.RejectionReason), nameof(RequestRow.UpdatedAtUtc),
                    ],
                    RequestLineRow => [],
                    // API-22…24: a quote moves only along its lifecycle (state, current revision, loss, conversion); its
                    // revisions and lines are append-only; a covered request's link only deactivates (the quote was lost).
                    QuoteRow =>
                    [
                        nameof(QuoteRow.State), nameof(QuoteRow.Revision), nameof(QuoteRow.LossReason), nameof(QuoteRow.LostBy),
                        nameof(QuoteRow.LostAtUtc), nameof(QuoteRow.ConvertedDraftId), nameof(QuoteRow.ConvertedBy),
                        nameof(QuoteRow.ConvertedAtUtc), nameof(QuoteRow.UpdatedAtUtc),
                        // SAT-D25: the chosen list entry's snapshot moves with the loss (Open → Lost only, checked below).
                        nameof(QuoteRow.LossReasonId), nameof(QuoteRow.LossReasonCode), nameof(QuoteRow.LossReasonLabel),
                        nameof(QuoteRow.LossReasonProfileId), nameof(QuoteRow.LossReasonProfileVersion),
                    ],
                    QuoteRevisionRow => [],
                    // SAT-D24 / SAT-D44: a recorded expired-quote approval is APPEND-ONLY — no column may change afterwards.
                    QuoteExpiryApprovalRow => [],
                    QuoteLineRow => [],
                    QuoteRequestRow => [nameof(QuoteRequestRow.IsActive)],
                    // YOL-D259: the cancellation releases an old order line claim (IsActive only, 1 → 0, checked below).
                    DraftLegacyLineClaimRow => [nameof(DraftLegacyLineClaimRow.IsActive)],
                    // FNS-D254: a declaration only records its confirmation or withdrawal; the declared facts never change.
                    OfficialCancellationDeclarationRow => SalesCancellationDeclarationColumns,
                    // ADR-SAL-001 §2: a quote attempt is APPEND-ONLY (the SQL trigger refuses the same).
                    QuoteAttemptRow => [],
                    // ADR-SAL-001 §2: a request attempt is APPEND-ONLY (the SQL trigger refuses the same).
                    RequestAttemptRow => [],
                    // S5 API-32/33: an invoice header moves only along the approval axis (state, the decision facts, time; the version is the
                    // token); its lines and attempts stay APPEND-ONLY from the app (the release stamp is TR_Invoices_Guard's, in SQL).
                    InvoiceRow =>
                    [
                        nameof(InvoiceRow.State), nameof(InvoiceRow.SubmittedBy), nameof(InvoiceRow.SubmittedAtUtc), nameof(InvoiceRow.DecidedBy),
                        nameof(InvoiceRow.DecidedAtUtc), nameof(InvoiceRow.DecisionReason), nameof(InvoiceRow.CancelledBy),
                        nameof(InvoiceRow.CancelledAtUtc), nameof(InvoiceRow.CancellationReason),
                    ],
                    InvoiceLineRow => [],
                    InvoiceAttemptRow => [],
                    // API-35: the official match is APPEND-ONLY (TR_InvoiceMatches_Guard refuses the same).
                    InvoiceMatchRow => [],
                    // API-36: the finalisation facts never change; only the Finance hand-off ledger moves (checked below, and by the trigger).
                    InvoiceFinalizationRow =>
                    [
                        nameof(InvoiceFinalizationRow.FinanceStatus), nameof(InvoiceFinalizationRow.AdmittedAtUtc),
                        nameof(InvoiceFinalizationRow.AttemptCount), nameof(InvoiceFinalizationRow.LastAttemptAtUtc),
                        nameof(InvoiceFinalizationRow.LastOutcome),
                    ],
                    // API-36: the outbox is APPEND-ONLY (TR_OutboxMessages_Guard refuses the same).
                    SalesOutboxRow => [],
                    // API-07 (SAT-D153/D160): a risk exception moves only along its one decision (checked below); the request facts
                    // never change; its attempts are APPEND-ONLY.
                    ShipmentRiskExceptionRow =>
                    [
                        nameof(ShipmentRiskExceptionRow.State), nameof(ShipmentRiskExceptionRow.DecidedBy),
                        nameof(ShipmentRiskExceptionRow.DecidedAtUtc), nameof(ShipmentRiskExceptionRow.RejectionReason),
                        nameof(ShipmentRiskExceptionRow.ValidOn), nameof(ShipmentRiskExceptionRow.UpdatedAtUtc),
                    ],
                    ShipmentRiskExceptionAttemptRow => [],
                    ShipmentRiskExceptionUsageRow => [],
                    // WP4 (SAT-D475 / SAT-D476): an approval request moves only along its one decision (checked below); the request
                    // facts never change; its attempts are APPEND-ONLY.
                    ApprovalRequestRow =>
                    [
                        nameof(ApprovalRequestRow.State), nameof(ApprovalRequestRow.DecidedBy), nameof(ApprovalRequestRow.DecidedAtUtc),
                        nameof(ApprovalRequestRow.DecisionReason), nameof(ApprovalRequestRow.Version), nameof(ApprovalRequestRow.UpdatedAtUtc),
                    ],
                    ApprovalRequestAttemptRow => [],
                    // API-40 (SAT-D290): a customer return moves only along its approval axis, one allowed step (checked below);
                    // the header, the customer's document, the lines and the totals never change; its attempts are APPEND-ONLY.
                    CustomerReturnRow =>
                    [
                        nameof(CustomerReturnRow.State), nameof(CustomerReturnRow.SubmittedBy), nameof(CustomerReturnRow.SubmittedAtUtc),
                        nameof(CustomerReturnRow.ApprovedBy), nameof(CustomerReturnRow.ApprovedAtUtc), nameof(CustomerReturnRow.FinalizedBy),
                        nameof(CustomerReturnRow.FinalizedAtUtc), nameof(CustomerReturnRow.FinalizationSequence),
                        nameof(CustomerReturnRow.RejectedBy), nameof(CustomerReturnRow.RejectedAtUtc),
                        nameof(CustomerReturnRow.RejectionReason), nameof(CustomerReturnRow.CancelledBy),
                        nameof(CustomerReturnRow.CancelledAtUtc), nameof(CustomerReturnRow.CancellationReason),
                        // KT-16: the Finance refusal closure's own facts (only with the 3 → 7 step the guard below checks).
                        nameof(CustomerReturnRow.FinanceClosedBy), nameof(CustomerReturnRow.FinanceClosedAtUtc),
                        nameof(CustomerReturnRow.FinanceClosureReason), nameof(CustomerReturnRow.FinanceRefusalId),
                        nameof(CustomerReturnRow.FinanceRefusalCode),
                        nameof(CustomerReturnRow.UpdatedAtUtc),
                    ],
                    CustomerReturnAttemptRow => [],
                    // S-11 (NS-13): a contract moves only along its one discount decision (checked below); the contract facts, the
                    // payment plan, the discount rules and the limit snapshot never change; its attempts are APPEND-ONLY.
                    ContractRow =>
                    [
                        nameof(ContractRow.State), nameof(ContractRow.DecidedBy), nameof(ContractRow.DecidedAtUtc),
                        nameof(ContractRow.RejectionReason), nameof(ContractRow.UpdatedAtUtc),
                    ],
                    ContractAttemptRow => [],
                    // AG-079 / AG-108 (SAT-D524): the bağlantı ledger moves only its bound total (the version is the token); the
                    // allocation revisions and the attempts are APPEND-ONLY.
                    // R6: an approved increase raises the committed quantity (the increase row explains it; checked by the domain).
                    ContractCommitmentRow =>
                    [
                        nameof(ContractCommitmentRow.AllocatedQuantity), nameof(ContractCommitmentRow.CommittedQuantity),
                        nameof(ContractCommitmentRow.UpdatedAtUtc),
                    ],
                    ContractAllocationRevisionRow => [],
                    // R6: an increase proposal moves only along its one decision.
                    ContractCommitmentIncreaseRow =>
                    [
                        nameof(ContractCommitmentIncreaseRow.State), nameof(ContractCommitmentIncreaseRow.DecidedBy),
                        nameof(ContractCommitmentIncreaseRow.DecidedAtUtc), nameof(ContractCommitmentIncreaseRow.DecisionReason),
                    ],
                    ContractCommitmentAttemptRow => [],
                    // AG-109 (DEC-SAL-003): a line's shipment request ledger moves only its requested total (the version is the
                    // token); the request revisions and the attempts are APPEND-ONLY.
                    ShipmentRequestLedgerRow =>
                    [
                        nameof(ShipmentRequestLedgerRow.RequestedQuantity), nameof(ShipmentRequestLedgerRow.UpdatedAtUtc),
                    ],
                    ShipmentRequestRevisionRow => [],
                    ShipmentRequestAttemptRow => [],
                    // WP13 (YOL-D11): a signed approval moves only Active → Passive once (checked below); its facts never change;
                    // its attempts are APPEND-ONLY.
                    OrderSignedApprovalRow =>
                    [
                        nameof(OrderSignedApprovalRow.State), nameof(OrderSignedApprovalRow.DeactivationKind),
                        nameof(OrderSignedApprovalRow.DeactivatedBy), nameof(OrderSignedApprovalRow.DeactivatedAtUtc),
                        nameof(OrderSignedApprovalRow.DeactivationReason), nameof(OrderSignedApprovalRow.SupersededById),
                    ],
                    OrderSignedApprovalAttemptRow => [],
                    // SAT-D380: only the declared lifecycle state/version may change; source lines and lifecycle history remain append-only.
                    SubcontractServiceInvoiceRow => [nameof(SubcontractServiceInvoiceRow.State), nameof(SubcontractServiceInvoiceRow.Version)],
                    SubcontractInvoiceLifecycleRow => [],
                    OfficialInvoiceClaimRow => [],
                    SubcontractInvoiceCommandAttemptRow => [],
                    SubcontractServiceInvoiceLineRow => [],
                    SubcontractServiceInvoiceAttemptRow => [],
                    _ => [],
                };
                if (entry.Entity is DraftLineRow)
                {
                    // SAT-D167: a line goes passive by a removal (RemovedInRevision null → R, with its replacement). SAT-D211
                    // (EK36): the ONLY way back is the rejection of that same revision — RemovedInRevision R → null, the replacement
                    // cleared, ReinstatedInRevision → R. Nothing else moves these columns.
                    var removedIn = entry.Property(nameof(DraftLineRow.RemovedInRevision));
                    var replacedBy = entry.Property(nameof(DraftLineRow.ReplacedByLineId));
                    var reinstatedIn = entry.Property(nameof(DraftLineRow.ReinstatedInRevision));
                    var removal = removedIn.IsModified && removedIn.OriginalValue is null && removedIn.CurrentValue is not null
                        && !reinstatedIn.IsModified && (!replacedBy.IsModified || replacedBy.OriginalValue is null);
                    // The reinstatement's final value is what counts, not whether the column "moved": a line removed again in the SAME
                    // revision and reverted by that revision's second rejection (or by the next revision after a customer rejection)
                    // writes the same value (R -> R), which EF does not report as modified.
                    var reinstatement = removedIn.IsModified && removedIn.OriginalValue is int revision && removedIn.CurrentValue is null
                        && replacedBy.CurrentValue is null && reinstatedIn.CurrentValue is int back && back == revision;
                    if ((removedIn.IsModified || replacedBy.IsModified || reinstatedIn.IsModified) && !removal && !reinstatement)
                    {
                        throw new InvalidOperationException(
                            "Satış sipariş satırı bir kez pasif olur ve yalnız o revizyonun reddiyle geri döner.");
                    }
                }

                if (entry.Entity is RequestRow)
                {
                    // API-21: a decision is taken once — Submitted → Approved | Rejected, Approved → Rejected; nothing else.
                    var requestState = entry.Property(nameof(RequestRow.State));
                    if (requestState.IsModified && !((int)requestState.OriginalValue! == (int)SalesRequestState.Submitted
                            && (int)requestState.CurrentValue! is (int)SalesRequestState.Approved or (int)SalesRequestState.Rejected
                        || (int)requestState.OriginalValue! == (int)SalesRequestState.Approved
                            && (int)requestState.CurrentValue! == (int)SalesRequestState.Rejected))
                    {
                        throw new InvalidOperationException("Satış talebinin durumu yalnız Onay bekliyor → Onaylı/Reddedildi ya da Onaylı → Reddedildi yönünde değişir.");
                    }
                }

                if (entry.Entity is ShipmentRiskExceptionRow)
                {
                    // API-07: a decision is taken once — Requested → Approved | Rejected, or the requester's Withdrawn
                    // (EK56 SAT-D286); nothing else.
                    var exceptionState = entry.Property(nameof(ShipmentRiskExceptionRow.State));
                    if (!(exceptionState.IsModified
                            && (int)exceptionState.OriginalValue! == (int)SalesShipmentRiskExceptionState.Requested
                            && (int)exceptionState.CurrentValue! is (int)SalesShipmentRiskExceptionState.Approved
                                or (int)SalesShipmentRiskExceptionState.Rejected or (int)SalesShipmentRiskExceptionState.Withdrawn))
                    {
                        throw new InvalidOperationException("Risk istisnasının durumu yalnız bir kez, Onay bekliyor → Onaylı/Reddedildi/Geri çekildi yönünde değişir.");
                    }
                }

                if (entry.Entity is ApprovalRequestRow)
                {
                    // WP4: a decision is taken once — Requested → Approved | Rejected; nothing else.
                    var requestState = entry.Property(nameof(ApprovalRequestRow.State));
                    if (!(requestState.IsModified
                            && (int)requestState.OriginalValue! == (int)SalesApprovalRequestState.Requested
                            && (int)requestState.CurrentValue! is (int)SalesApprovalRequestState.Approved
                                or (int)SalesApprovalRequestState.Rejected))
                    {
                        throw new InvalidOperationException("Onay talebinin durumu yalnız bir kez, Bekliyor → Onaylı/Reddedildi yönünde değişir.");
                    }
                }

                if (entry.Entity is ContractRow)
                {
                    // S-11 (NS-13): the discount decision is taken once — PendingDiscountApproval → Active | DiscountRejected.
                    var contractState = entry.Property(nameof(ContractRow.State));
                    if (!(contractState.IsModified
                            && (int)contractState.OriginalValue! == (int)SalesContractState.PendingDiscountApproval
                            && (int)contractState.CurrentValue! is (int)SalesContractState.Active or (int)SalesContractState.DiscountRejected))
                    {
                        throw new InvalidOperationException("Sözleşmenin durumu yalnız bir kez, İskonto onayı bekliyor → Etkin/İskonto reddedildi yönünde değişir.");
                    }
                }

                if (entry.Entity is OrderSignedApprovalRow)
                {
                    // WP13: a signed approval becomes passive once — Active → Passive; nothing else.
                    var approvalState = entry.Property(nameof(OrderSignedApprovalRow.State));
                    if (!(approvalState.IsModified
                            && (int)approvalState.OriginalValue! == (int)SalesOrderSignedApprovalState.Active
                            && (int)approvalState.CurrentValue! == (int)SalesOrderSignedApprovalState.Passive))
                    {
                        throw new InvalidOperationException("İmzalı onay yalnız bir kez, Etkin → Pasif yönünde değişir.");
                    }
                }

                if (entry.Entity is CustomerReturnRow)
                {
                    // API-40, SAT-D290: Draft → PendingApproval → Approved → Finalized, PendingApproval → Rejected, Draft |
                    // PendingApproval → Cancelled; exactly one allowed step per save, nothing else.
                    var returnState = entry.Property(nameof(CustomerReturnRow.State));
                    if (!(returnState.IsModified && SalesCustomerReturnRows.IsStep((SalesCustomerReturnState)(int)returnState.OriginalValue!,
                            (SalesCustomerReturnState)(int)returnState.CurrentValue!)))
                    {
                        throw new InvalidOperationException("İade faturasının durumu yalnız izinli bir adım gider: Taslak → Onay bekliyor → Onaylı → Kesinleşti, Onay bekliyor → Reddedildi, Taslak/Onay bekliyor → İptal edildi.");
                    }
                }

                if (entry.Entity is QuoteRow)
                {
                    // API-22…24: Open → Converted | Lost only; a revision moves the revision counter forward on an open quote.
                    var quoteState = entry.Property(nameof(QuoteRow.State));
                    if (quoteState.IsModified && !((int)quoteState.OriginalValue! == (int)SalesQuoteState.Open
                            && (int)quoteState.CurrentValue! is (int)SalesQuoteState.Converted or (int)SalesQuoteState.Lost))
                    {
                        throw new InvalidOperationException("Teklifin durumu yalnız Açık → Dönüştürüldü/Kaybedildi yönünde değişir.");
                    }

                    var revision = entry.Property(nameof(QuoteRow.Revision));
                    if (revision.IsModified && (int)revision.CurrentValue! <= (int)revision.OriginalValue!)
                    {
                        throw new InvalidOperationException("Teklif revizyonu yalnız ileri gider.");
                    }
                }

                if (entry.Entity is QuoteRequestRow)
                {
                    var active = entry.Property(nameof(QuoteRequestRow.IsActive));
                    if (active.IsModified && !((bool)active.OriginalValue! && !(bool)active.CurrentValue!))
                    {
                        throw new InvalidOperationException("Teklifin talep bağı yalnız etkinden pasife döner.");
                    }
                }

                if (entry.Entity is DraftLegacyLineClaimRow)
                {
                    var active = entry.Property(nameof(DraftLegacyLineClaimRow.IsActive));
                    if (active.IsModified && !((bool)active.OriginalValue! && !(bool)active.CurrentValue!))
                    {
                        throw new InvalidOperationException("Eski sipariş satırı bağı yalnız etkinden pasife döner.");
                    }
                }

                if (entry.Entity is InvoiceFinalizationRow)
                {
                    // API-36: the ledger only moves forward — Admitted never goes back to Waiting, and every save counts one attempt.
                    var status = entry.Property(nameof(InvoiceFinalizationRow.FinanceStatus));
                    var attempts = entry.Property(nameof(InvoiceFinalizationRow.AttemptCount));
                    if ((status.IsModified && (int)status.OriginalValue! != (int)SalesInvoiceFinanceStatus.Waiting)
                        || (int)attempts.CurrentValue! != (int)attempts.OriginalValue! + 1)
                    {
                        throw new InvalidOperationException("Finans kabul defteri yalnız ileri gider ve her kayıt bir deneme sayar.");
                    }
                }

                if (entry.Entity is DraftRow)
                {
                    var state = entry.Property(nameof(DraftRow.State));
                    if (state.IsModified && !((int)state.OriginalValue! == (int)SalesDraftState.Draft
                            && (int)state.CurrentValue! is (int)SalesDraftState.Cancelled or (int)SalesDraftState.Closed))
                    {
                        throw new InvalidOperationException("Satış siparişinin yaşam döngüsü yalnız Taslak → İptal ya da Taslak → Kapalı yönünde değişir.");
                    }

                    var acceptedRevision = entry.Property(nameof(DraftRow.CustomerAcceptedRevision));
                    var acceptedBy = entry.Property(nameof(DraftRow.CustomerAcceptedBy));
                    var acceptedAt = entry.Property(nameof(DraftRow.CustomerAcceptedAtUtc));
                    if (acceptedRevision.IsModified || acceptedBy.IsModified || acceptedAt.IsModified)
                    {
                        var required = entry.Property(nameof(DraftRow.CustomerAcceptanceRequired));
                        var approval = entry.Property(nameof(DraftRow.ApprovalState));
                        var revision = entry.Property(nameof(DraftRow.Revision));
                        var currentAcceptedRevision = (int?)acceptedRevision.CurrentValue;
                        var originalAcceptedRevision = (int?)acceptedRevision.OriginalValue;
                        if (required.IsModified || required.CurrentValue is not true || approval.IsModified
                            || approval.CurrentValue is not (int)InternalApprovalState.Approved || revision.IsModified
                            || currentAcceptedRevision is null || currentAcceptedRevision != (int)revision.CurrentValue!
                            || originalAcceptedRevision is { } previous && previous >= currentAcceptedRevision
                            || acceptedBy.CurrentValue is not string actor || string.IsNullOrWhiteSpace(actor)
                            || acceptedAt.CurrentValue is not DateTimeOffset)
                        {
                            throw new InvalidOperationException("Müşteri kabulü yalnız onaylı güncel revizyona ileri bir geçiş olarak kaydedilir.");
                        }
                    }
                }

                var changed = entry.Properties
                    .Where(property => property.IsModified && !property.Metadata.IsConcurrencyToken)
                    .Select(property => property.Metadata.Name)
                    .Where(name => !allowed.Contains(name))
                    .ToArray();
                if (changed.Length > 0 || allowed.Length == 0)
                {
                    throw new InvalidOperationException(
                        "Satış kaydının yalnız izinli alanı değişir; satırlar, dilimler ve deneme kayıtları değişmez.");
                }
            }
        }
    }
}
