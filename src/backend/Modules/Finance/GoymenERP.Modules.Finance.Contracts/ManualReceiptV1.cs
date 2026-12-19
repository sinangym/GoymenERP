using System.Text.Json;
using System.Text.Json.Serialization;
using System.Globalization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Contracts;

// Preparation contract v1. No endpoint, grant, persistence or financial execution is implemented.
public static class FinanceJson
{
    public static JsonSerializerOptions CreateOptions() => new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
}

// Constructed by the authenticated backend adapter, never bound from a request body.
public sealed record FinanceContext(Guid CompanyId, string ActorId, string CorrelationId, string? CausationId);
public sealed record CommandMetadata(string IdempotencyKey);
public sealed record MoneyText(string Amount, Guid CurrencyId);
public sealed record ProfileReference(string ProfileId, string Version);
/// <summary>KIM-D53 / Q7. Actual committed record number and its frozen company format version.
/// Missing on legacy sources; neither an external bank reference nor a draft number.</summary>
public sealed record FinanceDocumentNumberV1(string Number, string FormatVersion);

// DEC-FIN-014: Pos is present only for a customer POS collection (Money is then its GROSS amount). It is omitted from
// the JSON when null, so a bank-transfer preparation keeps the exact #258 shape and the same ADR-011 payload hash.
public sealed record ReceiptPreparation(Guid PartyId, Guid CompanyAccountId, Guid TreasuryAccountId,
    MoneyText Money, ProfileReference Profile, DateOnly OccurredOn, DateOnly? ValueOn,
    string? BankReference, string? Description,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PosCollectionInput? Pos = null,
    // E-35 / FNS-D206: null or Bank is a bank receipt (the bank payload keeps null and its hash); Cash names a cash account
    // and carries no bank reference and no POS facts. A cash receipt is recorded first and approved afterwards (FNS-D207).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceTreasuryAccountKindV1? TreasuryKind = null);

/// <summary>E-35 / FNS-D207: where a recorded cash receipt stands in its post-record approval.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CashReceiptApprovalStatusV1>))]
public enum CashReceiptApprovalStatusV1 { Pending = 1, Approved = 2, Rejected = 3 }

/// <summary>
/// E-35 (FNS-D207/D211): a recorded cash receipt's approval. The decider is never the recorder. A rejection writes its own
/// reversal (its source id is <see cref="SourceDetail.ReversalSourceId"/>) and keeps its reason.
/// </summary>
public sealed record CashReceiptApprovalView(CashReceiptApprovalStatusV1 Status, string? DecidedBy,
    DateTimeOffset? DecidedAtUtc, string? RejectionReason);

/// <summary>E-35 / FNS-D207: another person approves a recorded cash receipt at its current version.</summary>
public sealed record ApproveCashReceiptRequest(Guid SourceId, string ExpectedVersion);

/// <summary>
/// E-35 / FNS-D211: another person rejects a recorded cash receipt; the receipt is reversed in the same save. FNS-D214: the
/// reversal is booked on the rejection's day, the company business day of the server clock at the decision;
/// <paramref name="OccurredOn"/> only states that day and any other date is refused (<c>cash_receipt_rejection_not_business_day</c>),
/// never moved. That day must not be before the receipt and must be in an open period. A distributed receipt is refused until
/// its distribution is released (FNS-D212).
/// </summary>
public sealed record RejectCashReceiptRequest(Guid SourceId, string ExpectedVersion, DateOnly OccurredOn, string Reason);

/// <summary>
/// E-35 / FNS-D214: the Onaylarım rejection of a recorded cash receipt. It carries no date: the reversal is booked on the
/// rejection day, the company business day (Europe/Istanbul) of the server clock when the decision is made. The owner then
/// runs the same rejection as <see cref="RejectCashReceiptRequest"/> with that date (its idempotency payload included).
/// </summary>
public sealed record RejectCashReceiptOnDecisionDayRequest(Guid SourceId, string ExpectedVersion, string Reason);

/// <summary>E-35: approve / reject a recorded cash receipt. Each answer is the receipt's detail.</summary>
public interface ICashReceiptApprovalService
{
    Task<CommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata, ApproveCashReceiptRequest request,
        CancellationToken cancellationToken);
    Task<CommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata, RejectCashReceiptRequest request,
        CancellationToken cancellationToken);
    /// <summary>FNS-D214: the rejection dated on the decision's business day (Onaylarım has no date field).</summary>
    Task<CommandResult> RejectOnDecisionDayAsync(FinanceContext context, CommandMetadata metadata,
        RejectCashReceiptOnDecisionDayRequest request, CancellationToken cancellationToken);
}

// Save replaces the complete draft; optional nulls clear fields. No patch semantics.
public sealed record DraftSaveRequest(Guid? DraftId, string? ExpectedVersion, ReceiptPreparation Preparation);
public sealed record RecordRequest(Guid DraftId, string ExpectedVersion);
// Original amount/currency/account are resolved from the source, never supplied for reversal.
public sealed record ReverseRequest(Guid SourceId, string ExpectedVersion, DateOnly OccurredOn, string Reason);

/// <summary>
/// FIN-T06/B1-B2 command that opens a persistent reversal proposal. The requested
/// occurrence date belongs to the future reversal event; it never changes the
/// original receipt's occurrence date or accounting period.
/// </summary>
public sealed record ProposeReversalRequest(
    Guid SourceId,
    string ExpectedVersion,
    DateOnly OccurredOn,
    string Reason);

/// <summary>FIN-T06/B1 checker command. The service must refuse the proposal's maker.</summary>
public sealed record ApproveReversalRequest(Guid ProposalId, string ExpectedVersion);

/// <summary>FIN-T06/B1 checker command. Rejection is audited separately from approval.</summary>
public sealed record RejectReversalRequest(Guid ProposalId, string ExpectedVersion, string Reason);

[JsonConverter(typeof(JsonStringEnumConverter<ReversalProposalStatus>))]
public enum ReversalProposalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

/// <summary>
/// Persistent FIN-T06 proposal projection. <paramref name="ReversalSourceId"/> is
/// populated only after approval creates the immutable reversing source/event.
/// </summary>
public sealed record ReversalProposalView(
    Guid Id,
    Guid OriginalSourceId,
    DateOnly OccurredOn,
    string Reason,
    ReversalProposalStatus Status,
    string ProposedBy,
    DateTimeOffset ProposedAtUtc,
    string? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    Guid? ReversalSourceId,
    string Version);
public sealed record SourceListRequest(string? Cursor);
public sealed record SourceDetailRequest(Guid SourceId);

// D4 (#66 5749046401) adds ProposeBankAccountIbanChange and ApproveBankAccountIbanChange. They are
// separate ACTIONS — they carry their own idempotency records and audit envelopes — but they map onto
// the EXISTING finance.bank-account.propose/.approve permission NAMES, because D4 says the changed
// value "Ö4 öneren≠onaylayan sürecine girer": the same dual control, applied to a change. Minting new
// permission names would be granting authority nobody approved.
public enum FinanceAction
{
    ReadBankAccounts, ReadSources, ReadAmount, SaveDraft, Record, Reverse, ProposeReversal, ApproveReversal,
    ProposeBankAccount, ApproveBankAccount,
    ProposeBankAccountIbanChange, ApproveBankAccountIbanChange,
    SaveManualBankPaymentDraft, ReadManualBankPayments,
    ApproveManualBankPayment, RecordManualBankPayment,
    WriteAllocation, ReadAllocation,
    // DEC-FIN-016 first release: the customer cheque / note portfolio. Its own narrow names, because the portfolio's
    // lifecycle is not a receipt draft's; only collection creates a (recorded) receipt source.
    ReadCustomerInstruments, ReadCustomerInstrumentAmount, ReceiveCustomerInstrument,
    ChangeCustomerInstrumentStatus, CollectCustomerInstrument,
    // The first-release party ledger (cari hesap ekstresi): read-only, amounts under their own grant.
    ReadPartyLedger, ReadPartyLedgerAmount,
    // FI04: open-item metadata and its monetary disclosure are independent reads.
    ReadOpenItems, ReadOpenItemAmount,
    // API-23: maker-checker reversal of a recorded outgoing payment; its own names, not the receipt reversal's.
    ProposePaymentReversal, ApprovePaymentReversal,
    // API-30: the cash account (kasa) master; its own names, aligned with the bank-account master's.
    ReadCashAccounts, ProposeCashAccount, ApproveCashAccount,
    // API-30 passivation/reactivation: each its own propose/approve pair, so who may do which stays a separate grant.
    ProposeCashAccountPassivation, ApproveCashAccountPassivation,
    ProposeCashAccountReactivation, ApproveCashAccountReactivation,
    // API-85a: the party credit limit master (F018 §L1).
    ReadCreditLimits, ProposeCreditLimit, ApproveCreditLimit,
    // FNS-D25 (API-25): the payment not tied to a party (single expense item, mandatory description); its own
    // names, so preparing, approving and recording an expense payment stay separate grants from R47's.
    SaveExpensePaymentDraft, ReadExpensePayments, ApproveExpensePayment, RecordExpensePayment,
    // FNS-D24 (API-32/34): the transfer between two treasury accounts (same currency or currency exchange); its own
    // names, so reading transfers and committing one stay separate grants.
    ReadCashTransfers, CommitCashTransfer,
    // API-85b (FNS-D57): the customer collateral; read and a one-step record/change/release, its own names.
    ReadCollaterals, RecordCollateral,
    // FIN-S9 (FNS-D23): the cash/bank/party opening balance; read, a specialist's proposal and a manager's decision.
    ReadOpeningBalances, ProposeOpeningBalance, ApproveOpeningBalance,
    // FIN-SC47 (FNS-D88): the credit account (kredi) with its imported repayment plan; read, proposal and decision.
    ReadCredits, ProposeCredit, ApproveCredit,
    // KLN-D72/76: one-step full balance transfer to the recorded legal successor; registration grants nothing.
    RecordPartyBalanceTransfer,
    // WP12 (FNS-D13/D52): the bank statement import and its read; registration grants nothing.
    ImportBankStatement, ReadBankStatements, MatchBankStatement,
    // AI-D43 (WP-A3c): the treasury account's ledger balance read; its own name, registration grants nothing.
    ReadTreasuryBalances,
    // P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 item 3): the given (own) cheque / note register; its own names, so
    // reading, issuing, paying and changing the status stay separate grants.
    ReadGivenInstruments, ReadGivenInstrumentAmount, IssueGivenInstrument, PayGivenInstrument,
    ChangeGivenInstrumentStatus,
    // P2-f1a (SINAN-CEVAP 7555933914 item 1): endorsing a customer instrument to a supplier; its own name.
    EndorseCustomerInstrument,
    // FX-F (FNS-D157/D144): the approved party offset (cari mahsup); proposal and decision are separate names.
    ProposePartyOffset, ApprovePartyOffset,
    // YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3): giving or changing a bank account's short code in one step.
    // It maps onto the EXISTING finance.bank-account.propose name: "banka hesabı önerme yetkisi olan kişi" decides it.
    SetBankAccountCode,
    // E-35 / FNS-D210: approving or rejecting a RECORDED receipt (FNS-D207/D211); finance.manual-receipt.approve.
    ApproveRecordedReceipt,
    // FNS-D201 (E-41): DBS lines and assignments; reading, proposing and approving are separate names.
    ReadDbs, ProposeDbs, ApproveDbs,
    // FNS-D201 (E-42): company credit cards; reading, proposing, approving and recording (spends, statements, payments).
    ReadCompanyCards, ProposeCompanyCard, ApproveCompanyCard, RecordCompanyCard,
}
public enum PermissionDecision { Unavailable, Denied, Allowed }

public enum ReadOutcome { Unavailable, Denied, NotFound, Found }
// String names on the wire, in the generated OpenAPI schema as in FinanceJson (FIN-T04b; the FE decodes names).
[JsonConverter(typeof(JsonStringEnumConverter<CommandOutcome>))]
public enum CommandOutcome { Unavailable, Denied, ValidationFailed, VersionConflict, IdempotencyConflict, Succeeded }
[JsonConverter(typeof(JsonStringEnumConverter<SourceStage>))]
public enum SourceStage { Draft, Recorded, Reversed }
[JsonConverter(typeof(JsonStringEnumConverter<AmountDisclosure>))]
public enum AmountDisclosure { Unavailable, Redacted, Visible }
[JsonConverter(typeof(JsonStringEnumConverter<AllocationKnowledge>))]
public enum AllocationKnowledge { Unavailable, Known }
public sealed record AmountView(AmountDisclosure Disclosure, MoneyText? Money);
public sealed record UnallocatedView(AllocationKnowledge Knowledge, AmountView Amount);
public sealed record BankAccountView(Guid Id, Guid CompanyId, Guid CurrencyId, string DisplayName,
    bool IsActive, bool IsUsableForReceipt, string Version);
public sealed record PartyAccountEligibility(Guid PartyId, Guid CompanyAccountId, Guid CompanyId, bool IsActive,
    DraftPartyLabel? Label = null, bool IsPartyActive = false);
public sealed record SourceSummary(Guid Id, Guid CompanyId, string SourceNumber, string Version,
    SourceStage Stage, Guid PartyId, Guid CompanyAccountId, Guid TreasuryAccountId, Guid CurrencyId,
    DateOnly OccurredOn, DateOnly? ValueOn, AmountView Amount,
    // E-35: a cash receipt says so, with its approval state; a bank receipt omits both (its list shape is unchanged).
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceTreasuryAccountKindV1? TreasuryKind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CashReceiptApprovalStatusV1? CashApprovalStatus = null);
// DEC-FIN-014: Pos is present only on a customer POS collection (omitted when null, so a bank-transfer detail and every
// stored ADR-011 result keep the #258 shape). The gross is Source.Amount; Unallocated is measured from that gross.
public sealed record SourceDetail(SourceSummary Source, ProfileReference Profile, string? BankReference,
    string? Description, DateTimeOffset? RecordedAtUtc, Guid? ReversalSourceId, Guid? ReversesSourceId,
    UnallocatedView Unallocated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PosCollectionView? Pos = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FinanceAllocationPositionV1>? AllocationPositions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceDocumentNumberV1? DocumentNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CashReceiptApprovalView? CashApproval = null);
/// <summary>Exact available amount held by the original account or by an explicit, bounded balance transfer.</summary>
public sealed record FinanceAllocationPositionV1(Guid PartyId, Guid CompanyAccountId, string AvailableAmount,
    string AssignmentVersion, Guid? TransferId);
public sealed record SourcePage(Guid CompanyId, IReadOnlyList<SourceSummary> Items, string? NextCursor);
public sealed record BankAccountPage(Guid CompanyId, IReadOnlyList<BankAccountView> Items);
public sealed record ReadResult<T>(ReadOutcome Outcome, T? Resource) where T : class;
public sealed record ValidationIssue(string Field, string Code);
public sealed record CommandResult(CommandOutcome Outcome, SourceDetail? Resource,
    bool IsReplay, string OriginalCorrelationId, IReadOnlyList<ValidationIssue> Issues);

// Adapters must check fresh company/action authority on every read and command, including replay.
// These are proposed module ports, not published Identity grant names or HTTP status mappings.
/// <summary>One company/actor-bound fresh image for metadata and amount; not sequential measurements.</summary>
public sealed record FinanceOpenItemReadAuthorityV1(Guid CompanyId, string ActorId, PermissionDecision Read, PermissionDecision Amount);

public interface IFinancePermissionPort
{
    Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
        CancellationToken cancellationToken) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(null);

    Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken);
}
public interface IFinancePartyAccountPort
{
    Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken);
}
public interface IFinanceBankAccountReader
{
    Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context, CancellationToken cancellationToken);
    Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId, CancellationToken cancellationToken);
}
public interface IManualReceiptService
{
    Task<CommandResult> DraftSaveAsync(FinanceContext context, CommandMetadata metadata, DraftSaveRequest request, CancellationToken cancellationToken);
    Task<CommandResult> RecordAsync(FinanceContext context, CommandMetadata metadata, RecordRequest request, CancellationToken cancellationToken);
    Task<CommandResult> ReverseAsync(FinanceContext context, CommandMetadata metadata, ReverseRequest request, CancellationToken cancellationToken);
    Task<ReadResult<SourcePage>> ListAuthorizedAsync(FinanceContext context, SourceListRequest request, CancellationToken cancellationToken);
    Task<ReadResult<SourceDetail>> DetailAuthorizedAsync(FinanceContext context, SourceDetailRequest request, CancellationToken cancellationToken);
}

public static partial class PreparationValidator
{
    // String inspection avoids decimal/double range loss and never rounds.
    public static IReadOnlyList<ValidationIssue> Validate(ReceiptPreparation request, Guid companyId,
        BankAccountView? bank, PartyAccountEligibility? party, MoneyProfileV1? profile, string operation)
    {
        var issues = new List<ValidationIssue>();
        void Reject(string field, string code) => issues.Add(new(field, code));
        if (companyId == Guid.Empty) Reject("companyId", "company_required");
        if (request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty ||
            request.TreasuryAccountId == Guid.Empty || request.Money.CurrencyId == Guid.Empty)
            Reject("identity", "identity_required");
        if (bank is null) Reject("treasuryAccountId", "bank_account_unavailable");
        else if (bank.Id != request.TreasuryAccountId || bank.CompanyId != companyId ||
            bank.CurrencyId != request.Money.CurrencyId || !bank.IsActive || !bank.IsUsableForReceipt)
            Reject("treasuryAccountId", "bank_account_ineligible");
        if (party is null) Reject("companyAccountId", "party_account_unavailable");
        else if (party.CompanyId != companyId || party.PartyId != request.PartyId ||
            party.CompanyAccountId != request.CompanyAccountId || !party.IsActive)
            Reject("companyAccountId", "party_account_ineligible");
        if (profile is null) Reject("profile", "settings_provider_unavailable");
        else
        {
            if (profile.Profile is null || profile.Profile.ProfileId == Guid.Empty || profile.Profile.Version <= 0)
            {
                Reject("profile", "settings_profile_invalid");
                return issues;
            }
            if (profile.CompanyId != companyId || profile.CurrencyId != request.Money.CurrencyId ||
                profile.Operation != operation || !profile.IsActive ||
                request.Profile is null ||
                profile.Profile.ProfileId.ToString("D") != request.Profile.ProfileId ||
                profile.Profile.Version.ToString(CultureInfo.InvariantCulture) != request.Profile.Version ||
                request.OccurredOn < profile.EffectiveFrom ||
                (profile.EffectiveThrough is { } through && request.OccurredOn > through))
                Reject("profile", "profile_mismatch");
            try
            {
                _ = ExactPositiveDecimalV1.Parse(request.Money.Amount, profile.Scale);
                // DEC-FIN-014: the POS commission is judged against the gross under the same approved scale.
                if (request.Pos is not null)
                    issues.AddRange(PosCollectionRules.Validate(request.Money.Amount, request.Pos, profile.Scale));
            }
            catch (SettingsPrerequisiteException exception) { Reject("money.amount", exception.Code); }
        }
        return issues;
    }

    public static bool IsValidDraftIdentity(DraftSaveRequest request) => request.DraftId is null
        ? request.ExpectedVersion is null
        : request.DraftId != Guid.Empty && !string.IsNullOrWhiteSpace(request.ExpectedVersion);

    public static bool IsValidReverse(ReverseRequest request) => request.SourceId != Guid.Empty &&
        !string.IsNullOrWhiteSpace(request.ExpectedVersion) && !string.IsNullOrWhiteSpace(request.Reason);
}
