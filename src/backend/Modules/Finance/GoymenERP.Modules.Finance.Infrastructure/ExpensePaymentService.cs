using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The centrally approved Settings money operation whose profile governs an expense payment amount. Null or blank
/// refuses every preparation as unavailable (no default scale).
/// </summary>
public sealed record ExpensePaymentBinding(string? MoneyOperation);

public sealed record ExpensePaymentAuditEnvelopes(
    FinanceAuditEnvelope Draft,
    FinanceAuditEnvelope Approve,
    FinanceAuditEnvelope Record);

/// <summary>
/// FNS-D25 (API-25): the payment not tied to a party, paid from an approved bank account or an approved cash
/// account, naming an expense item by identity and carrying a mandatory description. FNS-D51/KIM-D49 selects it from
/// the current active Settings expense types without seeding a default. Draft and approval
/// move no money. The approver differs from the preparer. Only a successful, explicitly confirmed final Record is
/// the money fact: the recorded row itself (no second movement row is written for it). Before the record the
/// treasury balance guard must answer Sufficient (FNS-D11 / FNS-D22: refused, never clipped); an unavailable
/// answer refuses the record.
/// FNS-D50: a cash account whose passivation waits for approval pays nothing new — the draft save, the approval
/// (FNS-D65, also for a draft prepared before the proposal) and the record refuse it (<c>expense_payment_treasury_account_passivation_pending</c>) and the draft context does not offer it.
/// A rejected passivation is no longer pending, so the account pays again. (A bank account has no passivation yet.)
/// </summary>
public sealed partial class ExpensePaymentService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceExpenseItemCatalog expenseItems,
    IFinanceTreasuryBalanceGuard balanceGuard,
    ISettingsPrerequisiteProvider settings,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector auditEvents,
    ExpensePaymentBinding binding,
    ExpensePaymentAuditEnvelopes envelopes,
    TimeProvider timeProvider,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceDocumentNumberReservationV1? documentNumbers = null,
    IFinanceBankTransactionEvidenceV1? bankEvidence = null,
    IFinancePartyAccountPort? payeeParties = null,
    IFinanceExpenseClaimEmployeePortV1? payeeEmployees = null) : IExpensePaymentService
{
    /// <summary>FNS-D249 (2a): a draft saved, or a record-first payment recorded, without its payee.</summary>
    public const string PayeeRequiredCode = "expense_payment_payee_required";

    /// <summary>FNS-D249 (2a): the payee's shape is wrong, or its employee / party account is not an active one of the company.</summary>
    public const string PayeeInvalidCode = "expense_payment_payee_invalid";

    /// <summary>FNS-D249 (2a): the owner of the payee (Organization or the party accounts) cannot answer now (fail closed).</summary>
    public const string PayeeUnavailableCode = "expense_payment_payee_unavailable";

    public const string DraftCommand = "finance.expense-payment.draft.save";
    public const string ApproveCommand = "finance.expense-payment.approve";
    public const string RecordCommand = "finance.expense-payment.record";

    /// <summary>FNS-D208: the legacy approve command refuses a record-first payment (its approval comes after the record).</summary>
    public const string RecordsFirstCode = "expense_payment_records_first";

    private const string EntityType = "Finance.ExpensePayment";
    private const int ApprovedTreasuryAccountStatus = 2;
    private const int CashAccountPassivationChange = 1;
    private const int CashAccountChangePending = 1;
    private const int IdentityMaximumLength = 128;
    private const int PageSize = 50;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ExpensePaymentCommandResult> DraftSaveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ExpensePaymentDraftSaveRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.SaveExpensePaymentDraft;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, DraftCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
            return prior;
        if (!ExpensePaymentValidator.IsValidDraftIdentity(request) || request.Preparation is null
            || request.Preparation.Money is null || request.Preparation.Profile is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_identity_invalid"));
        var preparation = request.Preparation;
        var shape = ExpensePaymentValidator.ValidateShape(preparation);
        if (shape.Count > 0) return Refused(context, CommandOutcome.ValidationFailed, [.. shape]);
        // FNS-D216 / FNS-D217: a cash expense payment is not dated after today's business day (not terminal: the key stays free).
        if (preparation.SourceKind == ExpensePaymentSourceKind.Cash
            && FinanceCashMovementDate.Refusal(preparation.OccurredOn, timeProvider.GetUtcNow()) is { } cashDate)
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        if (await RequireExpenseItemAsync(context, action, request.PaymentId, preparation.ExpenseItemId, cancellationToken) is { } unknown)
            return unknown;
        if (await PayeeRefusalAsync(context, preparation.Payee, cancellationToken) is { } payeeRefusal) return payeeRefusal;
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } afterPayee) return afterPayee;

        ExpensePaymentRow? row = null;
        if (request.PaymentId is { } paymentId)
        {
            row = await dbContext.ExpensePayments.SingleOrDefaultAsync(candidate => candidate.Id == paymentId,
                cancellationToken);
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } afterRead) return afterRead;
            if (row is null)
                return await TerminalAsync(context, DraftCommand, action, keyHash, payloadHash, null,
                    Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_found")),
                    cancellationToken);
            if (VersionText(row.Version) != request.ExpectedVersion)
                return await TerminalAsync(context, DraftCommand, action, keyHash, payloadHash, row.Id,
                    Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                    cancellationToken);
            if (row.Status != ExpensePaymentStatuses.Draft)
                return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_draft"));
        }

        if (await RequireEligibleTreasuryAsync(context, preparation, action, request.PaymentId, cancellationToken)
            is { } treasuryFailure) return treasuryFailure;
        if (await ValidateMoneyProfileAsync(context, preparation, request.PaymentId, action, cancellationToken)
            is { } invalid) return invalid;

        // Last current-catalog read BEFORE touching a draft, command or Audit draft. A provider refusal owns no cleanup.
        if (await RequireExpenseItemAsync(context, action, request.PaymentId, preparation.ExpenseItemId, cancellationToken) is { } changedItem)
            return changedItem;

        var now = timeProvider.GetUtcNow();
        var before = row is null ? "{}" : AuditJson(row);
        var versionBefore = row?.Version;
        if (row is null)
        {
            row = new ExpensePaymentRow
            {
                Id = Guid.NewGuid(),
                CompanyId = context.CompanyId,
                Version = 1,
                Status = ExpensePaymentStatuses.Draft,
                PreparedBy = context.ActorId,
                PreparedAtUtc = now,
                // FNS-D208: every payment prepared from now on is recorded first and approved afterwards.
                RecordApproval = ExpensePaymentRecordApprovals.AwaitingRecord,
            };
            Apply(row, preparation);
            dbContext.ExpensePayments.Add(row);
        }
        else
        {
            Apply(row, preparation);
            row.Version = checked(row.Version + 1);
        }

        var result = Succeeded(context, row);
        AddCommand(context, DraftCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Draft,
            versionBefore is null ? "finance.expense-payment.created.v1" : "finance.expense-payment.updated.v1",
            versionBefore is null ? "Create" : "Update", versionBefore, before);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave) return beforeSave;
        return await SaveAsync(context, DraftCommand, action, keyHash, payloadHash, cancellationToken) ?? result;
    }

    public async Task<ExpensePaymentCommandResult> ApproveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveExpensePaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ApproveExpensePayment;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, ApproveCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
            return prior;
        // A collision winner pass may only release the original native receipt; it cannot stage a refusal or retry mutation.
        if (ownedApproval?.ReplayOnly == true)
            return Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        var row = await dbContext.ExpensePayments.SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId,
            cancellationToken);
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, ApproveCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_found")),
                cancellationToken);
        if (VersionText(row.Version) != request.ExpectedVersion)
            return await TerminalAsync(context, ApproveCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        // FNS-D208: a record-first payment is approved only after its record (ApproveRecordedAsync), never before it.
        if (row.RecordApproval is not null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", RecordsFirstCode));
        if (!ExpensePaymentValidator.CanApprove(ToStatus(row.Status), row.PreparedBy, context.ActorId, request))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_approval_invalid"));
        // FNS-D118: a reviser of the draft is a preparer and cannot approve it.
        var revisedByApprover = await RevisedByAsync(row.Id, context.ActorId, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterRevisers) return afterRevisers;
        if (revisedByApprover)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_approval_invalid"));
        // FNS-D65: while a passivation of the paying cash account waits for its decision, no payment from it is
        // approved — not even a draft prepared before the proposal. Not recorded as terminal: once the passivation is
        // rejected the same approval may be asked again.
        if (row.SourceKind == ExpensePaymentSourceKinds.Cash)
        {
            var cash = await dbContext.CashAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == row.TreasuryAccountId, cancellationToken);
            if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterCash) return afterCash;
            if (cash is null || PassivationPending(cash))
                return Refused(context, CommandOutcome.ValidationFailed, Issue("treasuryAccountId",
                    cash is null ? "expense_payment_treasury_account_ineligible"
                        : "expense_payment_treasury_account_passivation_pending"));
        }

        var before = AuditJson(row);
        var versionBefore = row.Version;
        var now = timeProvider.GetUtcNow();
        row.Status = ExpensePaymentStatuses.Approved;
        row.ApprovedBy = context.ActorId;
        row.ApprovedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, ApproveCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Approve, "finance.expense-payment.approved.v1", "Approve",
            versionBefore, before);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave) return beforeSave;
        return await SaveAsync(context, ApproveCommand, action, keyHash, payloadHash, cancellationToken) ?? result;
    }

    public async Task<ExpensePaymentCommandResult> RecordAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordExpensePaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, FinanceAction.RecordExpensePayment, request.PaymentId, cancellationToken)
            is { } denied) return denied;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                var result = await RecordTreasuryCoreAsync(context, metadata, request, cancellationToken);
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, FinanceAction.RecordExpensePayment, request.PaymentId, cancellationToken) ?? result : result;
            },
            async () => await FenceAsync(context, FinanceAction.RecordExpensePayment, request.PaymentId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode)), auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<ExpensePaymentCommandResult> RecordTreasuryCoreAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RecordExpensePaymentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.RecordExpensePayment;
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } denied) return denied;
        if (!ValidMetadata(context, metadata))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));

        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payloadHash = Hash(request);
        if (await PriorAsync(context, RecordCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
            return prior;
        var row = await dbContext.ExpensePayments.SingleOrDefaultAsync(candidate => candidate.Id == request.PaymentId,
            cancellationToken);
        if (await FenceAsync(context, action, request.PaymentId, cancellationToken) is { } afterRead) return afterRead;
        if (row is null)
            return await TerminalAsync(context, RecordCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("paymentId", "payment_not_found")),
                cancellationToken);
        if (VersionText(row.Version) != request.ExpectedVersion)
            return await TerminalAsync(context, RecordCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        // FNS-D208: a payment prepared in the record-first order is recorded from its draft; an earlier one after its approval.
        var recordFirst = row.RecordApproval is not null;
        var recordIssues = ExpensePaymentValidator.ValidateRecord(ToStatus(row.Status), request, recordFirst);
        if (recordIssues.Count > 0) return Refused(context, CommandOutcome.ValidationFailed, [.. recordIssues]);

        // FNS-D249 (2a): a record-first payment moves money only with its payee (a rejection makes the amount theirs); a draft
        // saved before FNS-D249 is saved again with its payee first.
        if (recordFirst && row.PayeeKind is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeRequiredCode));
        var preparation = Preparation(row);
        if (await RequireExpenseItemAsync(context, action, row.Id, preparation.ExpenseItemId, cancellationToken) is { } unknown)
            return unknown;
        if (await RequireEligibleTreasuryAsync(context, preparation, action, row.Id, cancellationToken)
            is { } treasuryFailure) return treasuryFailure;
        if (await ValidateMoneyProfileAsync(context, preparation, row.Id, action, cancellationToken)
            is { } invalid) return invalid;

        var now = timeProvider.GetUtcNow();
        // FNS-D216 / FNS-D217: the stored date is checked again at record: a cash expense payment is never recorded for a later day.
        if (preparation.SourceKind == ExpensePaymentSourceKind.Cash
            && FinanceCashMovementDate.Refusal(row.OccurredOn, now) is { } cashDate)
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        var period = await periodRule.CheckAsync(context, row.OccurredOn, row.ValueOn, now, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterPeriod) return afterPeriod;
        if (period.Outcome != RecordPeriodOutcome.Open)
            return Refused(context, period.Outcome == RecordPeriodOutcome.Unavailable
                ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? (period.Outcome == RecordPeriodOutcome.Unavailable
                    ? RecordPeriodAnswer.RuleUnavailableCode : RecordPeriodAnswer.PeriodNotOpenCode)));

        // FNS-D11 / FNS-D22: the CURRENT balance at record time must cover the payment; never clipped.
        TreasuryBalanceAnswer? balance;
        try
        {
            balance = await balanceGuard.CheckOutgoingAsync(context, preparation.SourceKind,
                preparation.TreasuryAccountId, preparation.Money, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            balance = null;
        }

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBalance) return afterBalance;
        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return Refused(context, CommandOutcome.Unavailable,
                Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode));
        if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("money.amount", TreasuryBalanceAnswer.InsufficientCode));

        if (preparation.SourceKind == ExpensePaymentSourceKind.Bank)
        {
            var facts = new FinanceBankTransactionRequestV1(context.CompanyId, row.TreasuryAccountId, row.CurrencyId,
                row.AmountText, row.OccurredOn, FinanceBankDirectionV1.Outgoing, FinanceBankSourceV1.ExpensePayment, row.Id);
            var claim = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(dbContext, bankEvidence, context, facts,
                async () => await FenceAsync(context, action, row.Id, cancellationToken) is null, cancellationToken);
            if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBankProof) return afterBankProof;
            if (claim != FinanceBankClaimOutcomeV1.Staged)
                return Refused(context, FinanceBankTransactionClaimV1.OutcomeOf(claim),
                    Issue("treasuryAccountId", FinanceBankTransactionClaimV1.CodeOf(claim)));
        }
        var before = AuditJson(row);
        var numbering = await FinanceDocumentNumbering.ReserveAsync(dbContext, documentNumbers, context, metadata,
            envelopes.Record, SettingsFinanceDocumentPurposeV1.ExpensePaymentRecord, row.Id, row.OccurredOn, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterNumber) return afterNumber;
        if (numbering.Number is not { } number) return Refused(context,
            numbering.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable,
            Issue("documentNumber", numbering.Code ?? SettingsDocumentNumberSeriesProblemCodesV1.Unavailable));
        // The existing Record transaction rolls back any number reservation on a later refusal; no expense state is staged yet.
        if (await RequireExpenseItemAsync(context, action, row.Id, preparation.ExpenseItemId, cancellationToken) is { } changedItem)
            return changedItem;
        row.DocumentNumber = number.Number;
        row.DocumentNumberFormatVersion = number.FormatVersion;

        var versionBefore = row.Version;
        row.Status = ExpensePaymentStatuses.Recorded;
        row.RecordedBy = context.ActorId;
        row.RecordedAtUtc = now;
        row.PaymentConfirmed = true;
        // FNS-D208: a record-first payment now waits for a person other than its recorder; the balance changed already.
        if (recordFirst) row.RecordApproval = ExpensePaymentRecordApprovals.Pending;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, RecordCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, row, envelopes.Record, "finance.expense-payment.recorded.v1", "Record",
            versionBefore, before);
        // FNS-D224: the accounting event is published at the record in both orders (record-first: still pending approval).
        FinanceFinancialMovementOutboxV1.Expense(dbContext, context, View(row));
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave) return beforeSave;
        return await SaveAsync(context, RecordCommand, action, keyHash, payloadHash, cancellationToken) ?? result;
    }

    public async Task<ReadResult<ExpensePaymentPage>> ListAuthorizedAsync(
        FinanceContext context,
        string? cursor,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new ReadResult<ExpensePaymentPage>(ReadOutcome.Denied, null);
        var decision = await permissions.CheckAsync(context, FinanceAction.ReadExpensePayments, null, cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context))
            return ReadFailure<ExpensePaymentPage>(decision);
        var query = dbContext.ExpensePayments.AsNoTracking();
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, context.CompanyId) is not { } after)
                return new ReadResult<ExpensePaymentPage>(ReadOutcome.NotFound, null);
            query = query.Where(row => row.PreparedAtUtc < after.CreatedAtUtc
                || (row.PreparedAtUtc == after.CreatedAtUtc && row.Id.CompareTo(after.Id) < 0));
        }

        var rows = await query.OrderByDescending(row => row.PreparedAtUtc).ThenByDescending(row => row.Id)
            .Take(PageSize + 1).ToListAsync(cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadExpensePayments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ExpensePaymentPage>(again);
        var page = rows.Take(PageSize).ToArray();
        var rejections = await RejectionsAsync(page, cancellationToken);
        var final = await permissions.CheckAsync(context, FinanceAction.ReadExpensePayments, null, cancellationToken);
        if (final != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ExpensePaymentPage>(final);
        if (rejections is null) return new ReadResult<ExpensePaymentPage>(ReadOutcome.Unavailable, null);
        var next = rows.Count > PageSize
            ? DraftListCursor.Encode(context.CompanyId, page[^1].PreparedAtUtc, page[^1].Id)
            : null;
        return new ReadResult<ExpensePaymentPage>(
            ReadOutcome.Found,
            new ExpensePaymentPage(context.CompanyId,
                page.Select(row => View(row, rejections.GetValueOrDefault(row.Id))).ToArray(), next));
    }

    public async Task<ReadResult<ExpensePaymentView>> DetailAuthorizedAsync(
        FinanceContext context,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new ReadResult<ExpensePaymentView>(ReadOutcome.Denied, null);
        var decision = await permissions.CheckAsync(context, FinanceAction.ReadExpensePayments, paymentId,
            cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context))
            return ReadFailure<ExpensePaymentView>(decision);
        var row = await dbContext.ExpensePayments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == paymentId, cancellationToken);
        var rejections = row is null ? new Dictionary<Guid, ExpensePaymentRejectionRow>() : await RejectionsAsync([row], cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadExpensePayments, paymentId,
            cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context)) return ReadFailure<ExpensePaymentView>(again);
        if (rejections is null) return new ReadResult<ExpensePaymentView>(ReadOutcome.Unavailable, null);
        return row is null
            ? new ReadResult<ExpensePaymentView>(ReadOutcome.NotFound, null)
            : new ReadResult<ExpensePaymentView>(ReadOutcome.Found, View(row, rejections.GetValueOrDefault(row.Id)));
    }

    public async Task<ReadResult<ExpenseItemCatalogView>> ExpenseItemsAuthorizedAsync(
        FinanceContext context,
        CancellationToken cancellationToken)
    {
        return await ReadExpenseCatalogAsync(context, FinanceAction.ReadExpensePayments, null, cancellationToken);
    }

    public async Task<ReadResult<ExpensePaymentDraftContextView>> DraftContextAuthorizedAsync(
        FinanceContext context,
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        DateOnly occurredOn,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new ReadResult<ExpensePaymentDraftContextView>(ReadOutcome.Denied, null);
        const FinanceAction action = FinanceAction.SaveExpensePaymentDraft;
        var decision = await permissions.CheckAsync(context, action, null, cancellationToken);
        if (decision != PermissionDecision.Allowed || !SameContext(context))
            return ReadFailure<ExpensePaymentDraftContextView>(decision);
        if (!Enum.IsDefined(sourceKind) || treasuryAccountId == Guid.Empty)
            return new ReadResult<ExpensePaymentDraftContextView>(ReadOutcome.NotFound, null);

        var currencyId = await EligibleCurrencyAsync(sourceKind, treasuryAccountId, cancellationToken);
        MoneyProfileV1? profile = null;
        var profileUnavailable = string.IsNullOrWhiteSpace(binding.MoneyOperation);
        if (currencyId is { } currency && !profileUnavailable)
        {
            try
            {
                profile = await settings.GetMoneyProfileAsync(currency, binding.MoneyOperation!, occurredOn,
                    cancellationToken);
            }
            catch (SettingsPrerequisiteException exception)
            {
                var afterRefusal = await permissions.CheckAsync(context, action, null, cancellationToken);
                if (afterRefusal != PermissionDecision.Allowed || !SameContext(context))
                    return ReadFailure<ExpensePaymentDraftContextView>(afterRefusal);
                return new ReadResult<ExpensePaymentDraftContextView>(
                    exception.Code == "settings_access_denied" ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
            }
        }

        var again = await permissions.CheckAsync(context, action, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
            return ReadFailure<ExpensePaymentDraftContextView>(again);
        if (currencyId is not { } eligibleCurrency)
            return new ReadResult<ExpensePaymentDraftContextView>(ReadOutcome.NotFound, null);
        if (profileUnavailable || profile?.Profile is null || profile.Profile.ProfileId == Guid.Empty
            || profile.Profile.Version <= 0 || profile.CompanyId != context.CompanyId
            || profile.CurrencyId != eligibleCurrency
            || !string.Equals(profile.Operation, binding.MoneyOperation, StringComparison.Ordinal) || !profile.IsActive
            || occurredOn < profile.EffectiveFrom
            || (profile.EffectiveThrough is { } through && occurredOn > through))
            return new ReadResult<ExpensePaymentDraftContextView>(ReadOutcome.Unavailable, null);
        return new ReadResult<ExpensePaymentDraftContextView>(ReadOutcome.Found, new ExpensePaymentDraftContextView(
            context.CompanyId, sourceKind, treasuryAccountId, eligibleCurrency,
            new ProfileReference(profile.Profile.ProfileId.ToString("D"),
                profile.Profile.Version.ToString(CultureInfo.InvariantCulture)),
            occurredOn));
    }

    /// <summary>The source account's currency when it may pay (the same rule as the draft save), else null.</summary>
    private async Task<Guid?> EligibleCurrencyAsync(
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        CancellationToken cancellationToken)
    {
        if (sourceKind == ExpensePaymentSourceKind.Bank)
        {
            var bank = await dbContext.BankAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == treasuryAccountId, cancellationToken);
            return bank is not null && bank.Status == ApprovedTreasuryAccountStatus
                && bank.MoneyMovementEligible == true && !string.IsNullOrWhiteSpace(bank.Iban)
                && bank.CurrencyId != Guid.Empty
                    ? bank.CurrencyId
                    : null;
        }

        var cash = await dbContext.CashAccounts.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == treasuryAccountId, cancellationToken);
        return cash is not null && cash.Status == ApprovedTreasuryAccountStatus && cash.CurrencyId != Guid.Empty
            && !PassivationPending(cash)
            ? cash.CurrencyId
            : null;
    }

    /// <summary>FNS-D50: the cash account's passivation is proposed and not yet decided.</summary>
    private static bool PassivationPending(CashAccountRow cash) =>
        cash.ChangeKind == CashAccountPassivationChange && cash.ChangeStatus == CashAccountChangePending;

    internal static string Hash<T>(T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private async Task<ExpensePaymentCommandResult?> RequireExpenseItemAsync(FinanceContext context, FinanceAction action,
        Guid? paymentId, Guid expenseItemId, CancellationToken token)
    {
        var catalog = await ReadExpenseCatalogAsync(context, action, paymentId, token);
        if (catalog.Outcome != ReadOutcome.Found)
            return Refused(context, catalog.Outcome == ReadOutcome.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable);
        return expenseItemId != Guid.Empty && catalog.Resource!.Items.Any(x => x.Id == expenseItemId)
            ? null : Refused(context, CommandOutcome.ValidationFailed, Issue("expenseItemId", "expense_item_unknown"));
    }

    private async Task<ReadResult<ExpenseItemCatalogView>> ReadExpenseCatalogAsync(FinanceContext context, FinanceAction action,
        Guid? paymentId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (await FenceAsync(context, action, paymentId, token) is { } before) return Refusal(before);
        ReadResult<ExpenseItemCatalogView>? answer = null; ExpenseItemView[]? items = null;
        try
        {
            answer = await expenseItems.ReadAsync(context, token);
            token.ThrowIfCancellationRequested();
            items = answer?.Resource?.Items?.ToArray(); // Freeze before the next asynchronous Finance authority check.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { /* The fresh native authority below retains Denied precedence over unavailable owner data. */ }
        if (await FenceAsync(context, action, paymentId, token) is { } after) return Refusal(after);
        token.ThrowIfCancellationRequested();
        if (answer is { Outcome: ReadOutcome.Denied, Resource: null }) return new(ReadOutcome.Denied, null);
        if (answer is not { Outcome: ReadOutcome.Found, Resource: { } view } || view.CompanyId != context.CompanyId
            || items is null || items.Any(x => x is null || x.Id == Guid.Empty || string.IsNullOrWhiteSpace(x.Code)
                || x.Code.Length > 64 || x.Code != x.Code.Trim() || x.Code.Any(char.IsControl)
                || x.DisplayName is { } name && (name.Length is < 1 or > 200 || name != name.Trim() || name.Any(char.IsControl)))
            || items.Select(x => x.Id).Distinct().Count() != items.Length)
            return new(ReadOutcome.Unavailable, null);
        return new(ReadOutcome.Found, new(context.CompanyId, Array.AsReadOnly(items)));

        static ReadResult<ExpenseItemCatalogView> Refusal(ExpensePaymentCommandResult result) =>
            new(result.Outcome == CommandOutcome.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
    }

    /// <summary>
    /// A bank source must be an approved, money-movement-eligible account with an IBAN; a cash source an approved
    /// cash account whose passivation is not pending (FNS-D50). Both must hold the payment currency. Each read is
    /// Finance's own table.
    /// </summary>
    private async Task<ExpensePaymentCommandResult?> RequireEligibleTreasuryAsync(
        FinanceContext context,
        ExpensePaymentPreparation preparation,
        FinanceAction action,
        Guid? paymentId,
        CancellationToken cancellationToken)
    {
        bool eligible;
        var passivationPending = false;
        if (preparation.SourceKind == ExpensePaymentSourceKind.Bank)
        {
            var bank = await dbContext.BankAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == preparation.TreasuryAccountId, cancellationToken);
            eligible = bank is not null && bank.Status == ApprovedTreasuryAccountStatus
                && bank.MoneyMovementEligible == true && bank.CurrencyId == preparation.Money.CurrencyId
                && !string.IsNullOrWhiteSpace(bank.Iban);
        }
        else
        {
            var cash = await dbContext.CashAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == preparation.TreasuryAccountId, cancellationToken);
            eligible = cash is not null && cash.Status == ApprovedTreasuryAccountStatus
                && cash.CurrencyId == preparation.Money.CurrencyId;
            passivationPending = eligible && PassivationPending(cash!);
        }

        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
        if (!eligible)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", "expense_payment_treasury_account_ineligible"));
        return passivationPending
            ? Refused(context, CommandOutcome.ValidationFailed,
                Issue("treasuryAccountId", "expense_payment_treasury_account_passivation_pending"))
            : null;
    }

    private async Task<ExpensePaymentCommandResult?> ValidateMoneyProfileAsync(
        FinanceContext context,
        ExpensePaymentPreparation preparation,
        Guid? paymentId,
        FinanceAction action,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(binding.MoneyOperation))
            return Refused(context, CommandOutcome.Unavailable,
                Issue("profile", "finance_operation_mapping_unavailable"));
        try
        {
            var profile = await settings.GetMoneyProfileAsync(preparation.Money.CurrencyId, binding.MoneyOperation,
                preparation.OccurredOn, cancellationToken);
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
            if (profile is null)
                return Refused(context, CommandOutcome.Unavailable, Issue("profile", "settings_provider_unavailable"));
            var issues = ExpensePaymentValidator.ValidateMoneyProfile(preparation, context.CompanyId, profile,
                binding.MoneyOperation);
            return issues.Count == 0 ? null : Refused(context, CommandOutcome.ValidationFailed, [.. issues]);
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
            return exception.Code == "settings_access_denied"
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue("profile", exception.Code));
        }
    }

    private async Task<ExpensePaymentCommandResult?> PriorAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        var prior = await dbContext.ExpensePaymentCommands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (await FenceAsync(context, action, prior?.PaymentId, cancellationToken) is { } fenced) return fenced;
        if (prior is null) return null;
        if (prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId)
            return Refused(context, CommandOutcome.IdempotencyConflict);
        var stored = JsonSerializer.Deserialize<ExpensePaymentCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayitli masraf odemesi komut sonucu okunamadi.");
        return stored with { IsReplay = true };
    }

    /// <summary>
    /// FNS-D118 (SINAN_KARARLARI_2026-11-22_EK_SORULAR.md, E-55; YOL-D23), on P6 (maker != approver, SINAN_KARARLARI_2026-10-21)
    /// with No 103: as on orders, the preparer may revise the draft and an approver holding the approval permission decides.
    /// There is no separate "send for approval" step, so everyone who prepared or revised the draft is on the preparer's
    /// side: a successful draft save by the actor for this payment bars that actor from approving it. No other exclusion.
    /// The successful saves are the module's own command rows (one per accepted create/update, written with the row).
    /// </summary>
    private async Task<bool> RevisedByAsync(Guid paymentId, string actorId, CancellationToken cancellationToken)
    {
        var results = await dbContext.ExpensePaymentCommands.AsNoTracking()
            .Where(command => command.CommandName == DraftCommand && command.PaymentId == paymentId
                && command.ActorId == actorId)
            .Select(command => command.ResultJson)
            .ToListAsync(cancellationToken);
        return results.Any(json =>
            (JsonSerializer.Deserialize<ExpensePaymentCommandResult>(json, Json)
                ?? throw new InvalidOperationException("Kayitli masraf odemesi komut sonucu okunamadi.")).Outcome
            == CommandOutcome.Succeeded);
    }

    private async Task<ExpensePaymentCommandResult?> SaveAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        if (ownedApproval is not null)
        {
            if (command != ApproveCommand) throw new InvalidOperationException("Expense approval ownership cannot save another command.");
            await SaveOwnedApprovalAsync(context, cancellationToken);
            return null;
        }
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(dbContext)) throw;
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, command, action, keyHash, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
    }

    private async Task<ExpensePaymentCommandResult> TerminalAsync(
        FinanceContext context,
        string command,
        FinanceAction action,
        string keyHash,
        string payloadHash,
        Guid? paymentId,
        ExpensePaymentCommandResult refusal,
        CancellationToken cancellationToken)
    {
        AddCommand(context, command, keyHash, payloadHash, paymentId, refusal, timeProvider.GetUtcNow());
        if (await FenceAsync(context, action, paymentId, cancellationToken) is { } fenced) return fenced;
        return await SaveAsync(context, command, action, keyHash, payloadHash, cancellationToken) ?? refusal;
    }

    private async Task<ExpensePaymentCommandResult?> FenceAsync(
        FinanceContext context,
        FinanceAction action,
        Guid? paymentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        var decision = await permissions.CheckAsync(context, action, paymentId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (decision != PermissionDecision.Allowed)
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    Issue("permission", "finance_permission_mapping_unavailable"));
        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private void AddCommand(
        FinanceContext context,
        string command,
        string keyHash,
        string payloadHash,
        Guid? paymentId,
        ExpensePaymentCommandResult result,
        DateTimeOffset now) => dbContext.ExpensePaymentCommands.Add(new ExpensePaymentCommandRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            PaymentId = paymentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private void Audit(
        FinanceContext context,
        CommandMetadata metadata,
        ExpensePaymentRow row,
        FinanceAuditEnvelope envelope,
        string eventType,
        string operation,
        long? versionBefore,
        string before,
        string? approvalContextJson = null) => auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            eventType,
            EntityType,
            row.Id.ToString("D"),
            operation,
            versionBefore,
            row.Version,
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            AuditJson(row),
            "Cariye bagli olmayan masraf odemesi",
            ApprovalContextJson: approvalContextJson,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && currentUser.UserId == context.ActorId && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);

    private static bool ValidMetadata(FinanceContext context, CommandMetadata metadata) =>
        !string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
        && metadata.IdempotencyKey == metadata.IdempotencyKey.Trim()
        && metadata.IdempotencyKey.Length <= IdentityMaximumLength
        && context.ActorId.Length <= IdentityMaximumLength
        && context.CorrelationId.Length <= IdentityMaximumLength;

    private static ExpensePaymentStatus ToStatus(int status) => status switch
    {
        ExpensePaymentStatuses.Draft => ExpensePaymentStatus.Draft,
        ExpensePaymentStatuses.Approved => ExpensePaymentStatus.Approved,
        ExpensePaymentStatuses.Recorded => ExpensePaymentStatus.Recorded,
        _ => throw new InvalidOperationException("Bilinmeyen masraf odemesi durumu."),
    };

    private static ExpensePaymentSourceKind ToSourceKind(int sourceKind) => sourceKind switch
    {
        ExpensePaymentSourceKinds.Bank => ExpensePaymentSourceKind.Bank,
        ExpensePaymentSourceKinds.Cash => ExpensePaymentSourceKind.Cash,
        _ => throw new InvalidOperationException("Bilinmeyen masraf odemesi kaynagi."),
    };

    private static int FromSourceKind(ExpensePaymentSourceKind sourceKind) => sourceKind switch
    {
        ExpensePaymentSourceKind.Bank => ExpensePaymentSourceKinds.Bank,
        ExpensePaymentSourceKind.Cash => ExpensePaymentSourceKinds.Cash,
        _ => throw new InvalidOperationException("Bilinmeyen masraf odemesi kaynagi."),
    };

    private static void Apply(ExpensePaymentRow row, ExpensePaymentPreparation preparation)
    {
        row.SourceKind = FromSourceKind(preparation.SourceKind);
        row.TreasuryAccountId = preparation.TreasuryAccountId;
        row.ExpenseItemId = preparation.ExpenseItemId;
        row.CurrencyId = preparation.Money.CurrencyId;
        row.AmountText = preparation.Money.Amount;
        row.ProfileId = preparation.Profile.ProfileId;
        row.ProfileVersion = preparation.Profile.Version;
        row.OccurredOn = preparation.OccurredOn;
        row.ValueOn = preparation.ValueOn;
        row.Reference = preparation.Reference;
        row.Description = preparation.Description;
        row.PayeeKind = preparation.Payee?.Kind switch
        {
            ExpensePaymentPayeeKindV1.Employee => ExpensePaymentPayeeKinds.Employee,
            ExpensePaymentPayeeKindV1.Party => ExpensePaymentPayeeKinds.Party,
            _ => null,
        };
        row.PayeeEmployeeId = preparation.Payee?.EmployeeId;
        row.PayeePartyId = preparation.Payee?.PartyId;
        row.PayeePartyAccountId = preparation.Payee?.PartyAccountId;
    }

    private static ExpensePaymentPreparation Preparation(ExpensePaymentRow row) => new ExpensePaymentPreparation(
        ToSourceKind(row.SourceKind), row.TreasuryAccountId, row.ExpenseItemId,
        new MoneyText(row.AmountText, row.CurrencyId), new ProfileReference(row.ProfileId, row.ProfileVersion),
        row.OccurredOn, row.ValueOn, row.Reference, row.Description, PayeeOf(row));

    /// <summary>FNS-D249 (2a): the stored payee, or null for a payment saved before FNS-D249.</summary>
    internal static ExpensePaymentPayeeV1? PayeeOf(ExpensePaymentRow row) => row.PayeeKind switch
    {
        null => null,
        ExpensePaymentPayeeKinds.Employee => new(ExpensePaymentPayeeKindV1.Employee, row.PayeeEmployeeId, null, null),
        ExpensePaymentPayeeKinds.Party => new(ExpensePaymentPayeeKindV1.Party, null, row.PayeePartyId, row.PayeePartyAccountId),
        _ => throw new InvalidOperationException("Masraf ödemesi alıcı türü tanınmıyor."),
    };

    /// <summary>
    /// FNS-D249 (2a): the payee is mandatory and names exactly one active employee, or one active party account of the company
    /// that this actor may use. The owners answer; nothing is guessed (an owner that cannot answer refuses, unavailable).
    /// </summary>
    private async Task<ExpensePaymentCommandResult?> PayeeRefusalAsync(FinanceContext context, ExpensePaymentPayeeV1? payee,
        CancellationToken cancellationToken)
    {
        if (payee is null) return Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeRequiredCode));
        switch (payee.Kind)
        {
            case ExpensePaymentPayeeKindV1.Employee
                when payee.EmployeeId is { } employeeId && employeeId != Guid.Empty && payee.PartyId is null && payee.PartyAccountId is null:
            {
                if (payeeEmployees is null) return Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode));
                FinanceExpenseClaimEmployeeAnswerV1 answer;
                try { answer = await payeeEmployees.GetAsync(context.CompanyId, employeeId, cancellationToken); }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode));
                }

                return answer.Outcome switch
                {
                    FinanceExpenseClaimEmployeeOutcomeV1.Found when answer.Employee is { Active: true } employee && employee.Id == employeeId => null,
                    FinanceExpenseClaimEmployeeOutcomeV1.NotFound or FinanceExpenseClaimEmployeeOutcomeV1.Inactive
                        or FinanceExpenseClaimEmployeeOutcomeV1.Found =>
                        Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeInvalidCode)),
                    _ => Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode)),
                };
            }
            case ExpensePaymentPayeeKindV1.Party
                when payee.EmployeeId is null && payee.PartyId is { } partyId && partyId != Guid.Empty
                    && payee.PartyAccountId is { } accountId && accountId != Guid.Empty:
            {
                if (payeeParties is null) return Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode));
                ReadResult<PartyAccountEligibility> party;
                try { party = await payeeParties.GetAuthorizedAsync(context, partyId, accountId, cancellationToken); }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    return Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode));
                }

                return party.Outcome switch
                {
                    ReadOutcome.Found when party.Resource is { IsActive: true } account && account.PartyId == partyId
                        && account.CompanyAccountId == accountId && account.CompanyId == context.CompanyId => null,
                    ReadOutcome.Unavailable => Refused(context, CommandOutcome.Unavailable, Issue("payee", PayeeUnavailableCode)),
                    ReadOutcome.Denied => Refused(context, CommandOutcome.Denied, Issue("payee", PayeeInvalidCode)),
                    _ => Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeInvalidCode)),
                };
            }
            default:
                return Refused(context, CommandOutcome.ValidationFailed, Issue("payee", PayeeInvalidCode));
        }
    }

    private static ExpensePaymentView View(ExpensePaymentRow row) => View(row, rejection: null);

    /// <summary>
    /// The payment as the client sees it. A record-first payment carries its after-record state; a rejected one needs its
    /// rejection row (a rejected payment without it is not a readable payment).
    /// </summary>
    private static ExpensePaymentView View(ExpensePaymentRow row, ExpensePaymentRejectionRow? rejection) => new ExpensePaymentView(
        row.Id, row.CompanyId, ToStatus(row.Status), Preparation(row),
        row.PreparedBy, row.PreparedAtUtc,
        row.ApprovedBy, row.ApprovedAtUtc, row.RecordedBy, row.RecordedAtUtc, row.PaymentConfirmed,
        VersionText(row.Version), FinanceDocumentNumbering.View(row), RecordApprovalView(row, rejection));

    private static ExpensePaymentRecordApprovalView? RecordApprovalView(ExpensePaymentRow row,
        ExpensePaymentRejectionRow? rejection) => row.RecordApproval switch
    {
        null => null,
        ExpensePaymentRecordApprovals.AwaitingRecord => new(ExpensePaymentRecordApprovalStatusV1.AwaitingRecord, null, null, null, null),
        ExpensePaymentRecordApprovals.Pending => new(ExpensePaymentRecordApprovalStatusV1.Pending, null, null, null, null),
        ExpensePaymentRecordApprovals.Approved => new(ExpensePaymentRecordApprovalStatusV1.Approved, row.ApprovedBy,
            row.ApprovedAtUtc, null, null),
        ExpensePaymentRecordApprovals.Rejected when rejection is not null && rejection.PaymentId == row.Id
            && rejection.Disposition == ExpensePaymentRejectionDispositions.Reversal =>
            new(ExpensePaymentRecordApprovalStatusV1.Rejected, rejection.RejectedBy, rejection.RejectedAtUtc, rejection.Reason,
                rejection.OccurredOn),
        // FNS-D249: no reversal; the amount became the payee's receivable on the rejection day.
        ExpensePaymentRecordApprovals.Rejected when rejection is not null && rejection.PaymentId == row.Id
            && rejection.Disposition == ExpensePaymentRejectionDispositions.Receivable =>
            new(ExpensePaymentRecordApprovalStatusV1.Rejected, rejection.RejectedBy, rejection.RejectedAtUtc, rejection.Reason,
                null, rejection.OccurredOn),
        _ => throw new InvalidOperationException("Masraf odemesi kayit sonrasi onay durumu okunamadi."),
    };

    /// <summary>The rejection rows of the rejected record-first payments among <paramref name="rows"/>; null when one is missing.</summary>
    private async Task<IReadOnlyDictionary<Guid, ExpensePaymentRejectionRow>?> RejectionsAsync(
        IReadOnlyCollection<ExpensePaymentRow> rows, CancellationToken cancellationToken)
    {
        var rejected = rows.Where(row => row.RecordApproval == ExpensePaymentRecordApprovals.Rejected)
            .Select(row => row.Id).ToArray();
        if (rejected.Length == 0) return new Dictionary<Guid, ExpensePaymentRejectionRow>();
        var found = await dbContext.ExpensePaymentRejections.AsNoTracking()
            .Where(row => rejected.Contains(row.PaymentId)).ToListAsync(cancellationToken);
        return found.Count == rejected.Length && found.Select(row => row.PaymentId).Distinct().Count() == rejected.Length
            ? found.ToDictionary(row => row.PaymentId) : null;
    }

    private static ExpensePaymentCommandResult Succeeded(FinanceContext context, ExpensePaymentRow row) =>
        new ExpensePaymentCommandResult(CommandOutcome.Succeeded, View(row), IsReplay: false, context.CorrelationId, []);

    private static ExpensePaymentCommandResult Refused(
        FinanceContext context,
        CommandOutcome outcome,
        params ValidationIssue[] issues) => new ExpensePaymentCommandResult(
            outcome, null, IsReplay: false, context.CorrelationId, issues);

    private static ReadResult<T> ReadFailure<T>(PermissionDecision decision) where T : class =>
        new ReadResult<T>(
            decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied,
            null);

    private static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);
    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static string AuditJson(ExpensePaymentRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        documentNumber = FinanceDocumentNumbering.View(row),
        version = VersionText(row.Version),
        status = ToStatus(row.Status).ToString(),
        sourceKind = ToSourceKind(row.SourceKind).ToString(),
        row.TreasuryAccountId,
        row.ExpenseItemId,
        row.CurrencyId,
        row.OccurredOn,
        row.ValueOn,
        profile = new { row.ProfileId, row.ProfileVersion },
        row.PreparedBy,
        row.ApprovedBy,
        row.RecordedBy,
        row.PaymentConfirmed,
        recordApproval = row.RecordApproval,
        payee = PayeeOf(row),
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
}

/// <summary>
/// FNS-D25: the single "Masraf" expense item. Its identity is fixed so every payment recorded before the expense
/// structure is specified (NEEDS-SPEC) names the same item and can be carried over. The client shows the localized
/// label for <see cref="GeneralExpenseCode"/>.
/// </summary>
public sealed class SingleExpenseItemCatalog : IFinanceExpenseItemCatalog
{
    public const string GeneralExpenseCode = "general-expense";
    public static readonly Guid GeneralExpenseId = Guid.Parse("50c73c05-2987-4eb1-ba65-69342f8acbcf");

    private static readonly IReadOnlyList<ExpenseItemView> Catalog = [new ExpenseItemView(GeneralExpenseId, GeneralExpenseCode)];

    public IReadOnlyList<ExpenseItemView> Items => Catalog;
}

/// <summary>
/// FNS-D11 fail-closed default: no treasury balance source (opening balances, bank and cash movements) is defined
/// yet, so no record can prove the balance covers it. Every final record is refused as unavailable until the slice
/// that owns the balance registers the real guard before this one.
/// </summary>
public sealed class UnavailableTreasuryBalanceGuard : IFinanceTreasuryBalanceGuard
{
    public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(
        FinanceContext context,
        ExpensePaymentSourceKind sourceKind,
        Guid treasuryAccountId,
        MoneyText money,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Unavailable,
            TreasuryBalanceAnswer.UnavailableCode));
    }
}

/// <summary>
/// The cash account passivation balance seam once cash can leave a cash account: a recorded cash expense payment
/// means the balance is no longer provably zero, so the reading is Unavailable (passivation refused) for that
/// account; an account with no recorded cash movement still reads Zero. Only Finance's own rows of the
/// server-resolved company are read.
/// </summary>
public sealed class ExpensePaymentAwareCashAccountBalanceReader(FinanceDbContext dbContext)
    : IFinanceCashAccountBalanceReader
{
    public async Task<CashAccountBalanceState> ReadAsync(
        Guid companyId,
        Guid cashAccountId,
        CancellationToken cancellationToken)
    {
        if (companyId == Guid.Empty || cashAccountId == Guid.Empty) return CashAccountBalanceState.Unavailable;
        var moved = await dbContext.ExpensePayments.AsNoTracking().AnyAsync(row =>
            row.CompanyId == companyId && row.SourceKind == ExpensePaymentSourceKinds.Cash
            && row.TreasuryAccountId == cashAccountId && row.Status == ExpensePaymentStatuses.Recorded,
            cancellationToken);
        return moved ? CashAccountBalanceState.Unavailable : CashAccountBalanceState.Zero;
    }
}
