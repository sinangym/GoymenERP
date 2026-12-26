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

/// <summary>The Settings money operation a given instrument's face value is judged by (the manual bank payment's).</summary>
public sealed record GivenInstrumentBinding(string? MoneyOperation);

/// <summary>The ADR-009 envelopes of the three register commands, each with the roles of its own permission.</summary>
public sealed record GivenInstrumentAuditEnvelopes(
    FinanceAuditEnvelope Issue,
    FinanceAuditEnvelope Pay,
    FinanceAuditEnvelope StatusChange);

/// <summary>
/// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 items 3 and 8; YOL-D53): the company's own (given) cheque / promissory
/// note register.
/// <list type="bullet">
/// <item><b>Issue</b> stores the instrument <c>Issued</c> with its first movement — the ONE fact that closes the
/// supplier's debt (a party debit at the face value). The payee account must carry the Supplier role and be active, the
/// own bank account approved, money-movement eligible and of the instrument's currency, the face value within the
/// Settings profile's scale, the period of the issue date open, and no live (issued or paid) instrument may hold the
/// same bank account, kind and serial. No bank movement.</item>
/// <item><b>Pay</b> is the one bank outflow: in ONE SERIALIZABLE save the instrument turns <c>Paid</c> and its second
/// movement is written; the bank account's balance must cover it (FNS-D87), a verified bank transaction is claimed
/// once (<see cref="FinanceBankSourceV1.GivenInstrumentPayment"/>), the period of the payment date must be open. No
/// party effect: the supplier's debt closed at the issue.</item>
/// <item><b>Return / Cancel</b> reverse the issue's debt effect with one movement (the supplier's debt reopens). The
/// cancellation is treated exactly like a return (SINAN-CEVAP 7561807776, #1189).</item>
/// </list>
/// Authority, idempotency and disclosure follow <see cref="CustomerInstrumentService"/>: each command's narrow action is
/// measured before anything is read, after every owner read and right before the save, replay included; the same key,
/// payload and actor replays with its first correlation, anything else under the key is a conflict; a missing
/// instrument and a stale version are terminal (ADR-011 §7); the loser of a race reads the key (§8). Every amount is
/// shown only with a fresh <c>ReadGivenInstrumentAmount</c>.
/// </summary>
public sealed class GivenInstrumentService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinancePartyAccountPortV2 parties,
    ISettingsPrerequisiteProvider settings,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector auditEvents,
    GivenInstrumentBinding binding,
    GivenInstrumentAuditEnvelopes envelopes,
    TimeProvider timeProvider,
    IFinanceTreasuryBalanceGuard balanceGuard,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceBankTransactionEvidenceV1? bankEvidence = null,
    IFinancePurchaseOrderReadPortV1? purchaseOrders = null) : IGivenInstrumentService
{
    public const string IssueCommand = "finance.given-instrument.issue";
    public const string PayCommand = "finance.given-instrument.pay";
    public const string StatusChangeCommand = "finance.given-instrument.status-change";

    private const string EntityType = "Finance.GivenInstrument";
    private const int ApprovedBankAccountStatus = 2;
    private const int IdentityMaximumLength = 128;
    internal const int ListPageSize = 50;

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private static readonly JsonSerializerOptions AuditJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    /// <summary>
    /// Pasif cari çekirdeği: an instrument given to a passive supplier account is measured and written in one SERIALIZABLE
    /// transaction (its account lock held to the commit); so is one given as an advance, or to a supplier that may owe
    /// a refund (FNS-D253). Every other issue runs exactly as before.
    /// </summary>
    public async Task<GivenInstrumentCommandResult> IssueAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentIssueRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        var advance = dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null
            && (request.Purpose == FinanceOutgoingPurposeV1.SupplierAdvance
                || await FinanceSupplierRefundDebt.MayOweAsync(dbContext, context.CompanyId, request.PartyId, cancellationToken));
        if (!advance && !await PassiveTransactionNeededAsync(context, request.PartyId, request.CompanyAccountId, cancellationToken))
        {
            return await IssueCoreAsync(context, metadata, request, cancellationToken);
        }

        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                // The payee account's lock is the transaction's first step, before the command reads any range.
                if (!await FinancePassivePartyGate.LockAccountAsync(dbContext, context.CompanyId, request.CompanyAccountId,
                        request.Money?.CurrencyId ?? Guid.Empty, cancellationToken))
                    return Refused(context, CommandOutcome.Unavailable,
                        Issue("money.amount", FinancePassivePartyGate.UnavailableCode));
                var result = await IssueCoreAsync(context, metadata, request, cancellationToken);
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, FinanceAction.IssueGivenInstrument, null, cancellationToken) ?? result
                    : result;
            },
            async () => await FenceAsync(context, FinanceAction.IssueGivenInstrument, null, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable,
                    Issue("money.amount", FinancePassivePartyGate.UnavailableCode)),
            auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    /// <summary>
    /// True when a relational store has no transaction open and the payee account is passive; a read that does not answer
    /// Found says false (the command reads the account again and refuses as it always did). Nothing read here is returned.
    /// </summary>
    private async Task<bool> PassiveTransactionNeededAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        if (!dbContext.Database.IsRelational() || dbContext.Database.CurrentTransaction is not null) return false;
        if (partyId == Guid.Empty || companyAccountId == Guid.Empty) return false;
        try
        {
            var read = await parties.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
            return read is { Outcome: ReadOutcome.Found, Resource: { } party }
                && FinancePassivePartyGate.IsPassive(party.IsActive, party.IsPartyActive);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<GivenInstrumentCommandResult> IssueCoreAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentIssueRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.IssueGivenInstrument;
        if (await StartAsync(context, metadata, action, null, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(IssueCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, IssueCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (GivenInstrumentRules.ValidateShape(request) is { Count: > 0 } shape)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. shape]);
        }

        if (string.IsNullOrWhiteSpace(binding.MoneyOperation))
        {
            return Refused(context, CommandOutcome.Unavailable, Issue("profile", "finance_operation_mapping_unavailable"));
        }

        var operation = binding.MoneyOperation;
        if (await SupplierAsync(context, action, request.PartyId, request.CompanyAccountId, cancellationToken,
                request.Money) is { } partyRefusal)
        {
            return partyRefusal;
        }

        // FNS-D253 / FNS-D289: while the supplier owes a refund, no cheque or note is given as an advance.
        if (await FinanceSupplierRefundDebt.InstrumentRefusalAsync(dbContext, purchaseOrders, context.CompanyId,
                request.PartyId, request.CompanyAccountId, request.Money, request.Purpose, cancellationToken) is { } refundDebt)
        {
            return await FenceAsync(context, action, null, cancellationToken) ?? Refused(context, refundDebt.Outcome, refundDebt.Issue);
        }

        if (await BankAsync(context, action, null, request.BankAccountId, request.Money.CurrencyId, cancellationToken)
            is { } bankRefusal)
        {
            return bankRefusal;
        }

        var profile = await ProfileAsync(context, action, null, request.Money.CurrencyId, operation, request.IssuedOn,
            cancellationToken);
        if (profile.Refusal is { } profileRefusal)
        {
            return profileRefusal;
        }

        if (GivenInstrumentRules.ValidateMoney(request, context.CompanyId, profile.Profile, operation) is { Count: > 0 } money)
        {
            return Refused(context, CommandOutcome.ValidationFailed, [.. money]);
        }

        // Item 8: a live instrument (issued or paid) already holds this bank account, kind and serial. Not terminal: a
        // corrected request under the same key is measured again. The filtered unique index decides a race.
        var kind = (int)request.Kind;
        if (await dbContext.GivenInstruments.AsNoTracking().AnyAsync(row => row.BankAccountId == request.BankAccountId
                && row.Kind == kind && row.SerialNumber == request.SerialNumber
                && (row.Status == (int)GivenInstrumentStatus.Issued || row.Status == (int)GivenInstrumentStatus.Paid),
                cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("serialNumber", GivenInstrumentRules.SerialClash));
        }

        if (await FenceAsync(context, action, null, cancellationToken) is { } afterSerial)
        {
            return afterSerial;
        }

        var now = timeProvider.GetUtcNow();
        if (await PeriodAsync(context, action, null, request.IssuedOn, null, "issuedOn", now, cancellationToken)
            is { } periodRefusal)
        {
            return periodRefusal;
        }

        var reference = GivenInstrumentRules.Reference(profile.Profile!);
        var row = new GivenInstrumentRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            Version = 1,
            Kind = kind,
            Status = (int)GivenInstrumentStatus.Issued,
            PartyId = request.PartyId,
            CompanyAccountId = request.CompanyAccountId,
            BankAccountId = request.BankAccountId,
            SerialNumber = request.SerialNumber,
            DueOn = request.DueOn,
            IssuedOn = request.IssuedOn,
            CurrencyId = request.Money.CurrencyId,
            AmountText = request.Money.Amount,
            ProfileId = reference.ProfileId,
            ProfileVersion = reference.Version,
            Description = request.Description,
            // FNS-D166: the chosen purpose and the part it puts in the supplier advance, frozen at issue.
            Purpose = (int)request.Purpose!.Value,
            AdvanceAmountText = FinanceAdvanceAllocationOutboxV1.Outgoing(request.Purpose.Value, request.Money.Amount),
            StatusChangedOn = request.IssuedOn,
            IssuedBy = context.ActorId,
            IssuedAtUtc = now,
            UpdatedBy = context.ActorId,
            UpdatedAtUtc = now,
        };
        dbContext.GivenInstruments.Add(row);
        AddMovement(context, row, Movement(context, row, null, request.IssuedOn, null, null, now));

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, IssueCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Issue, row.Id, "finance.given-instrument.issued.v1", "Issue", null, row.Version,
            "{}", InstrumentAudit(row),
            row.Kind == (int)GivenInstrumentKind.Cheque
                ? "Kendi çekimiz tedarikçiye verildi (tedarikçi borcu kapandı; banka çıkışı vadede)"
                : "Kendi senedimiz tedarikçiye verildi (tedarikçi borcu kapandı; banka çıkışı vadede)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, IssueCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    public Task<GivenInstrumentCommandResult> PayAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentPayRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        return FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                var result = await PayCoreAsync(context, metadata, request, cancellationToken);
                return result.Outcome == CommandOutcome.Succeeded
                    ? await FenceAsync(context, FinanceAction.PayGivenInstrument, request.InstrumentId, cancellationToken) ?? result
                    : result;
            },
            async () => await FenceAsync(context, FinanceAction.PayGivenInstrument, request.InstrumentId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("bankAccountId", TreasuryBalanceAnswer.UnavailableCode)),
            auditOwner, cancellationToken, result => result.Outcome == CommandOutcome.Succeeded);
    }

    private async Task<GivenInstrumentCommandResult> PayCoreAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentPayRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.PayGivenInstrument;
        if (await StartAsync(context, metadata, action, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(PayCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, PayCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (request.InstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedVersion)
            || request.PaidOn == default)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", "instrument_identity_invalid"));
        }

        var row = await dbContext.GivenInstruments.SingleOrDefaultAsync(candidate => candidate.Id == request.InstrumentId,
            cancellationToken);
        if (await FenceAsync(context, action, request.InstrumentId, cancellationToken) is { } afterRead)
        {
            return afterRead;
        }

        if (row is null)
        {
            return await TerminalAsync(context, PayCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", GivenInstrumentRules.NotFound)),
                cancellationToken);
        }

        if (!string.Equals(VersionText(row.Version), request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, PayCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        }

        var from = (GivenInstrumentStatus)row.Status;
        if (!GivenInstrumentRules.CanPay(from))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("instrumentId", GivenInstrumentRules.TransitionNotAllowed));
        }

        if (request.PaidOn < row.StatusChangedOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("paidOn", GivenInstrumentRules.DateBeforePrevious));
        }

        // The own bank account is read again: still approved, money-movement eligible and of the instrument's currency.
        if (await BankAsync(context, action, row.Id, row.BankAccountId, row.CurrencyId, cancellationToken) is { } bankRefusal)
        {
            return bankRefusal;
        }

        var now = timeProvider.GetUtcNow();
        if (await PeriodAsync(context, action, row.Id, request.PaidOn, request.ValueOn, "paidOn", now, cancellationToken)
            is { } periodRefusal)
        {
            return periodRefusal;
        }

        // FNS-D87: the bank account's CURRENT balance must cover the payment; insufficient or unknown is refused.
        TreasuryBalanceAnswer? balance;
        try
        {
            balance = await balanceGuard.CheckOutgoingAsync(context, ExpensePaymentSourceKind.Bank, row.BankAccountId,
                new MoneyText(row.AmountText, row.CurrencyId), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            balance = null;
        }

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBalance)
        {
            return afterBalance;
        }

        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
        {
            return Refused(context, CommandOutcome.Unavailable,
                Issue("bankAccountId", TreasuryBalanceAnswer.UnavailableCode));
        }

        if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("money.amount", TreasuryBalanceAnswer.InsufficientCode));
        }

        var facts = new FinanceBankTransactionRequestV1(context.CompanyId, row.BankAccountId, row.CurrencyId,
            row.AmountText, request.PaidOn, FinanceBankDirectionV1.Outgoing, FinanceBankSourceV1.GivenInstrumentPayment, row.Id);
        var claim = await FinanceBankTransactionClaimV1.VerifyAndStageAsync(dbContext, bankEvidence, context, facts,
            async () => await FenceAsync(context, action, row.Id, cancellationToken) is null, cancellationToken);
        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } afterBankProof)
        {
            return afterBankProof;
        }

        if (claim != FinanceBankClaimOutcomeV1.Staged)
        {
            return Refused(context,
                FinanceBankTransactionClaimV1.OutcomeOf(claim),
                Issue("bankAccountId", FinanceBankTransactionClaimV1.CodeOf(claim)));
        }

        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        row.Status = (int)GivenInstrumentStatus.Paid;
        row.StatusChangedOn = request.PaidOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        AddMovement(context, row, Movement(context, row, from, request.PaidOn, request.ValueOn, null, now));

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, PayCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Pay, row.Id, "finance.given-instrument.paid.v1", "Pay", versionBefore,
            row.Version, before, InstrumentAudit(row),
            "Verilen çek/senet vadede bankadan ödendi (tek banka çıkışı; tedarikçi borcuna ikinci etki yok)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, PayCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    public async Task<GivenInstrumentCommandResult> ChangeStatusAsync(FinanceContext context, CommandMetadata metadata,
        GivenInstrumentStatusChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        const FinanceAction action = FinanceAction.ChangeGivenInstrumentStatus;
        if (await StartAsync(context, metadata, action, request.InstrumentId, cancellationToken) is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(StatusChangeCommand, request);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        if (await PriorAsync(context, StatusChangeCommand, action, keyHash, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        if (request.InstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(request.ExpectedVersion)
            || request.OccurredOn == default)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", "instrument_identity_invalid"));
        }

        if (!Enum.IsDefined(request.Transition))
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("transition", GivenInstrumentRules.TransitionInvalid));
        }

        if (!GivenInstrumentRules.IsValidNote(request.Note))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("note", GivenInstrumentRules.ValueDoesNotFit));
        }

        var row = await dbContext.GivenInstruments.SingleOrDefaultAsync(candidate => candidate.Id == request.InstrumentId,
            cancellationToken);
        if (await FenceAsync(context, action, request.InstrumentId, cancellationToken) is { } afterRead)
        {
            return afterRead;
        }

        if (row is null)
        {
            return await TerminalAsync(context, StatusChangeCommand, action, keyHash, payloadHash, null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("instrumentId", GivenInstrumentRules.NotFound)),
                cancellationToken);
        }

        if (!string.Equals(VersionText(row.Version), request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, StatusChangeCommand, action, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        }

        var from = (GivenInstrumentStatus)row.Status;
        if (GivenInstrumentRules.Target(from, request.Transition) is not { } to)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("transition", GivenInstrumentRules.TransitionNotAllowed));
        }

        if (request.OccurredOn < row.StatusChangedOn)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", GivenInstrumentRules.DateBeforePrevious));
        }

        // The reversal is a party fact of its own date: the period of that date must be open, like the issue's.
        var now = timeProvider.GetUtcNow();
        if (await PeriodAsync(context, action, row.Id, request.OccurredOn, null, "occurredOn", now, cancellationToken)
            is { } periodRefusal)
        {
            return periodRefusal;
        }

        var versionBefore = row.Version;
        var before = InstrumentAudit(row);
        row.Status = (int)to;
        row.StatusChangedOn = request.OccurredOn;
        row.UpdatedBy = context.ActorId;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        AddMovement(context, row, Movement(context, row, from, request.OccurredOn, null, request.Note, now));

        var amountDecision = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, row.Id,
            cancellationToken);
        var result = Succeeded(context, row);
        AddCommand(context, StatusChangeCommand, keyHash, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.StatusChange, row.Id,
            to == GivenInstrumentStatus.Returned ? "finance.given-instrument.returned.v1" : "finance.given-instrument.cancelled.v1",
            request.Transition.ToString(), versionBefore, row.Version, before, InstrumentAudit(row),
            to == GivenInstrumentStatus.Returned
                ? "Verilen çek/senet iade alındı (tedarikçi borcu yeniden açıldı; banka etkisi yok)"
                : "Verilen çek/senet iptal edildi (tedarikçi borcu yeniden açıldı; banka etkisi yok)");

        if (await FenceAsync(context, action, row.Id, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return beforeSave;
        }

        if (await SaveAsync(context, StatusChangeCommand, action, keyHash, payloadHash, cancellationToken) is { } lost)
        {
            return lost;
        }

        return Disclose(result, amountDecision);
    }

    public async Task<ReadResult<GivenInstrumentPage>> ListAuthorizedAsync(FinanceContext context, string? cursor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<GivenInstrumentPage>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstruments, null, cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<GivenInstrumentPage>(ReadRefusal(read), null);
        }

        var query = dbContext.GivenInstruments.AsNoTracking();
        if (cursor is not null)
        {
            if (DraftListCursor.Decode(cursor, context.CompanyId, DraftListCursor.GivenInstrumentOrdering) is not { } after)
            {
                return new ReadResult<GivenInstrumentPage>(ReadOutcome.NotFound, null);
            }

            var afterIssuedAtUtc = after.CreatedAtUtc;
            var afterId = after.Id;
            query = query.Where(row => row.IssuedAtUtc < afterIssuedAtUtc
                || (row.IssuedAtUtc == afterIssuedAtUtc && row.Id.CompareTo(afterId) < 0));
        }

        var rows = await query
            .OrderByDescending(row => row.IssuedAtUtc).ThenByDescending(row => row.Id)
            .Take(ListPageSize + 1)
            .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, null, cancellationToken);
        var again = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstruments, null, cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<GivenInstrumentPage>(ReadRefusal(again), null);
        }

        var page = rows.Take(ListPageSize).ToList();
        var next = rows.Count > ListPageSize
            ? DraftListCursor.Encode(context.CompanyId, page[^1].IssuedAtUtc, page[^1].Id,
                DraftListCursor.GivenInstrumentOrdering)
            : null;
        return new ReadResult<GivenInstrumentPage>(ReadOutcome.Found, new GivenInstrumentPage(context.CompanyId,
            [.. page.Select(row => View(row, Disclosure(amount)))], next));
    }

    public async Task<ReadResult<GivenInstrumentDetail>> DetailAuthorizedAsync(FinanceContext context,
        Guid instrumentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context))
        {
            return new ReadResult<GivenInstrumentDetail>(ReadOutcome.Denied, null);
        }

        var read = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstruments, instrumentId,
            cancellationToken);
        if (read != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<GivenInstrumentDetail>(ReadRefusal(read), null);
        }

        var row = await dbContext.GivenInstruments.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == instrumentId, cancellationToken);
        var movements = row is null
            ? new List<GivenInstrumentMovementRow>()
            : await dbContext.GivenInstrumentMovements.AsNoTracking()
                .Where(movement => movement.InstrumentId == row.Id)
                .OrderBy(movement => movement.Version)
                .ToListAsync(cancellationToken);
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, instrumentId,
            cancellationToken);
        // What this actor may do NEXT: the state's steps, each only with its own fresh grant (never a guess).
        var mayPay = await permissions.CheckAsync(context, FinanceAction.PayGivenInstrument, instrumentId,
            cancellationToken) == PermissionDecision.Allowed;
        var mayChange = await permissions.CheckAsync(context, FinanceAction.ChangeGivenInstrumentStatus, instrumentId,
            cancellationToken) == PermissionDecision.Allowed;
        var again = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstruments, instrumentId,
            cancellationToken);
        if (again != PermissionDecision.Allowed || !SameContext(context))
        {
            return new ReadResult<GivenInstrumentDetail>(ReadRefusal(again), null);
        }

        if (row is null)
        {
            return new ReadResult<GivenInstrumentDetail>(ReadOutcome.NotFound, null);
        }

        var actions = GivenInstrumentRules.StateActions((GivenInstrumentStatus)row.Status)
            .Where(candidate => candidate == GivenInstrumentAction.Pay ? mayPay : mayChange)
            .ToList();
        return new ReadResult<GivenInstrumentDetail>(ReadOutcome.Found, new GivenInstrumentDetail(
            View(row, Disclosure(amount)),
            [.. movements.Select(MovementView)],
            actions));
    }

    /// <summary>The canonical content of a command: its name and the exact contract JSON of the request.</summary>
    internal static string PayloadHash<T>(string commandName, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            commandName + "\n" + JsonSerializer.Serialize(request, Json)))).ToLowerInvariant();

    internal static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>Context, the action's first fence, and the key and context lengths — before anything is read.</summary>
    private async Task<GivenInstrumentCommandResult?> StartAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, Guid? instrumentId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } denied)
        {
            return denied;
        }

        var key = metadata.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key) || !string.Equals(key, key.Trim(), StringComparison.Ordinal)
            || key.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        }

        return context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength
            ? Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"))
            : null;
    }

    /// <summary>
    /// Item 8: the payee is an active company account of an active party that carries the Supplier role (the V2 port's
    /// roles, mapped flag by flag by the host); anything else is refused before any write.
    /// </summary>
    private async Task<GivenInstrumentCommandResult?> SupplierAsync(FinanceContext context, FinanceAction action,
        Guid partyId, Guid companyAccountId, CancellationToken cancellationToken, MoneyText money)
    {
        ReadResult<PartyAccountEligibilityV2> read;
        try
        {
            read = await parties.GetAuthorizedAsync(context, partyId, companyAccountId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            read = new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Unavailable, null);
        }

        if (await FenceAsync(context, action, null, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return read.Outcome switch
        {
            ReadOutcome.Denied => Refused(context, CommandOutcome.Denied),
            ReadOutcome.NotFound => Refused(context, CommandOutcome.ValidationFailed,
                Issue("companyAccountId", "party_account_ineligible")),
            ReadOutcome.Found when read.Resource is { } party =>
                party.CompanyId != context.CompanyId || party.PartyId != partyId
                || party.CompanyAccountId != companyAccountId
                    ? Refused(context, CommandOutcome.ValidationFailed, Issue("companyAccountId", "party_account_ineligible"))
                    : !party.IsSupplier
                        ? Refused(context, CommandOutcome.ValidationFailed,
                            Issue("companyAccountId", GivenInstrumentRules.PayeeNotSupplier))
                        : FinancePassivePartyGate.IsPassive(party.IsActive, party.IsPartyActive)
                            ? await PassivePayeeAsync(context, action, party, money, cancellationToken)
                            : null,
            _ => Refused(context, CommandOutcome.Unavailable, Issue("companyAccountId", "party_account_unavailable")),
        };
    }

    /// <summary>
    /// Pasif cari çekirdeği: a passive supplier account is given an instrument only within what the company owes it
    /// (<see cref="FinancePassivePartyGate"/>, outgoing), measured under its account lock in the issue's transaction.
    /// </summary>
    private async Task<GivenInstrumentCommandResult?> PassivePayeeAsync(FinanceContext context, FinanceAction action,
        PartyAccountEligibilityV2 party, MoneyText money, CancellationToken cancellationToken)
    {
        var refusal = await FinancePassivePartyGate.RefusalAsync(dbContext, context.CompanyId, party.PartyId,
            party.CompanyAccountId, money.CurrencyId, money.Amount, FinancePassivePartyGate.Direction.Outgoing,
            "money.amount", null, cancellationToken);
        if (await FenceAsync(context, action, null, cancellationToken) is { } fenced) return fenced;
        return refusal is { } found ? Refused(context, found.Outcome, found.Issue) : null;
    }

    /// <summary>The own bank account: approved, money-movement eligible, with an IBAN and in the instrument's currency.</summary>
    private async Task<GivenInstrumentCommandResult?> BankAsync(FinanceContext context, FinanceAction action,
        Guid? instrumentId, Guid bankAccountId, Guid currencyId, CancellationToken cancellationToken)
    {
        var bank = await dbContext.BankAccounts.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == bankAccountId, cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return bank is null || bank.Status != ApprovedBankAccountStatus || bank.MoneyMovementEligible != true
            || bank.CurrencyId != currencyId || string.IsNullOrWhiteSpace(bank.Iban)
                ? Refused(context, CommandOutcome.ValidationFailed, Issue("bankAccountId", "bank_account_ineligible"))
                : null;
    }

    /// <summary>Settings' approved money profile for the currency on the date; its owner's codes kept as they are.</summary>
    private async Task<(GivenInstrumentCommandResult? Refusal, MoneyProfileV1? Profile)> ProfileAsync(
        FinanceContext context, FinanceAction action, Guid? instrumentId, Guid currencyId, string operation,
        DateOnly effectiveOn, CancellationToken cancellationToken)
    {
        MoneyProfileV1? profile;
        try
        {
            profile = await settings.GetMoneyProfileAsync(currencyId, operation, effectiveOn, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
            {
                return (fenced, null);
            }

            return (exception.Code switch
            {
                "settings_access_denied" => Refused(context, CommandOutcome.Denied),
                SettingsPrerequisiteCodesV1.MoneyProfileNotFound =>
                    Refused(context, CommandOutcome.ValidationFailed, Issue("money.currencyId", exception.Code)),
                _ => Refused(context, CommandOutcome.Unavailable, Issue("profile", exception.Code)),
            }, null);
        }

        return await FenceAsync(context, action, instrumentId, cancellationToken) is { } after
            ? (after, null)
            : (null, profile);
    }

    /// <summary>Ö5 / K1: an OPEN period for the fact's business date, decided by the host's rule, before any write.</summary>
    private async Task<GivenInstrumentCommandResult?> PeriodAsync(FinanceContext context, FinanceAction action,
        Guid? instrumentId, DateOnly occurredOn, DateOnly? valueOn, string field, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var period = await periodRule.CheckAsync(context, occurredOn, valueOn, now, cancellationToken);
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return period.Outcome switch
        {
            RecordPeriodOutcome.Open => null,
            RecordPeriodOutcome.NotOpen => Refused(context, CommandOutcome.ValidationFailed,
                Issue(field, period.Code ?? RecordPeriodAnswer.PeriodNotOpenCode)),
            _ => Refused(context, CommandOutcome.ValidationFailed,
                Issue("period", period.Code ?? RecordPeriodAnswer.RuleUnavailableCode)),
        };
    }

    private async Task<GivenInstrumentCommandResult?> PriorAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
        var prior = await dbContext.GivenInstrumentCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == commandName && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<GivenInstrumentCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı komut sonucu okunamadı.");
        var amount = await permissions.CheckAsync(context, FinanceAction.ReadGivenInstrumentAmount, prior.InstrumentId,
            cancellationToken);
        if (await FenceAsync(context, action, prior.InstrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return Disclose(stored with { IsReplay = true }, amount);
    }

    private async Task<GivenInstrumentCommandResult?> SaveAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, CancellationToken cancellationToken)
    {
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
            if (await PriorAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) is { } winner)
            {
                return winner;
            }

            // A serial raced to the live unique index is the item-8 refusal, not an opaque conflict.
            return exception.InnerException is SqlException sql && sql.Message.Contains(
                    "UX_GivenInstruments_LiveSerial", StringComparison.Ordinal)
                ? Refused(context, CommandOutcome.ValidationFailed, Issue("serialNumber", GivenInstrumentRules.SerialClash))
                : Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
    }

    private async Task<GivenInstrumentCommandResult> TerminalAsync(FinanceContext context, string commandName,
        FinanceAction action, string keyHash, string payloadHash, Guid? instrumentId, GivenInstrumentCommandResult refusal,
        CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, instrumentId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        AddCommand(context, commandName, keyHash, payloadHash, instrumentId, refusal, timeProvider.GetUtcNow());
        return await SaveAsync(context, commandName, action, keyHash, payloadHash, cancellationToken) ?? refusal;
    }

    private void AddCommand(FinanceContext context, string commandName, string keyHash, string payloadHash,
        Guid? instrumentId, GivenInstrumentCommandResult result, DateTimeOffset now) =>
        dbContext.GivenInstrumentCommands.Add(new GivenInstrumentCommandRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            InstrumentId = instrumentId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private async Task<GivenInstrumentCommandResult?> FenceAsync(FinanceContext context, FinanceAction action,
        Guid? instrumentId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await permissions.CheckAsync(context, action, instrumentId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue("permission", "finance_permission_mapping_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    /// <summary>AG-078: every step is written with its party movement event, in the same save.</summary>
    private void AddMovement(FinanceContext context, GivenInstrumentRow row, GivenInstrumentMovementRow movement)
    {
        dbContext.GivenInstrumentMovements.Add(movement);
        FinancePartyMovementOutboxV1.GivenInstrumentMoved(dbContext, context, row, movement);
    }

    private static GivenInstrumentMovementRow Movement(FinanceContext context, GivenInstrumentRow row,
        GivenInstrumentStatus? from, DateOnly occurredOn, DateOnly? valueOn, string? note, DateTimeOffset now) =>
        new GivenInstrumentMovementRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            InstrumentId = row.Id,
            Version = row.Version,
            FromStatus = from is null ? null : (int)from,
            ToStatus = row.Status,
            PartyId = row.PartyId,
            CompanyAccountId = row.CompanyAccountId,
            BankAccountId = row.BankAccountId,
            CurrencyId = row.CurrencyId,
            AmountText = row.AmountText,
            OccurredOn = occurredOn,
            ValueOn = valueOn,
            Note = note,
            RecordedBy = context.ActorId,
            RecordedAtUtc = now,
            CorrelationId = context.CorrelationId,
        };

    private static GivenInstrumentView View(GivenInstrumentRow row, AmountDisclosure disclosure) => new GivenInstrumentView(
        row.Id, row.CompanyId, VersionText(row.Version), (GivenInstrumentKind)row.Kind, (GivenInstrumentStatus)row.Status,
        row.PartyId, row.CompanyAccountId, row.BankAccountId, row.SerialNumber, row.DueOn, row.IssuedOn, row.CurrencyId,
        disclosure == AmountDisclosure.Visible
            ? new AmountView(AmountDisclosure.Visible, new MoneyText(row.AmountText, row.CurrencyId))
            : new AmountView(disclosure, null),
        row.Description, row.StatusChangedOn, row.IssuedBy, row.IssuedAtUtc);

    private static GivenInstrumentMovementView MovementView(GivenInstrumentMovementRow row) => new GivenInstrumentMovementView(
        VersionText(row.Version), row.FromStatus is { } from ? (GivenInstrumentStatus)from : null,
        (GivenInstrumentStatus)row.ToStatus, row.OccurredOn, row.Note, row.RecordedBy, row.RecordedAtUtc);

    private static GivenInstrumentCommandResult Succeeded(FinanceContext context, GivenInstrumentRow row) =>
        new GivenInstrumentCommandResult(
            CommandOutcome.Succeeded, View(row, AmountDisclosure.Visible), IsReplay: false, context.CorrelationId, []);

    /// <summary>A FRESH amount decision on a result: no amount of the resource survives without the grant.</summary>
    private static GivenInstrumentCommandResult Disclose(GivenInstrumentCommandResult result, PermissionDecision amount)
    {
        if (result.Resource is not { } resource || amount == PermissionDecision.Allowed)
        {
            return result;
        }

        return result with { Resource = resource with { Amount = new AmountView(Disclosure(amount), null) } };
    }

    private static AmountDisclosure Disclosure(PermissionDecision decision) => decision switch
    {
        PermissionDecision.Allowed => AmountDisclosure.Visible,
        PermissionDecision.Denied => AmountDisclosure.Redacted,
        _ => AmountDisclosure.Unavailable,
    };

    private static ReadOutcome ReadRefusal(PermissionDecision decision) =>
        decision == PermissionDecision.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied;

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, Guid entityId,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            eventType,
            EntityType,
            entityId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            after,
            reason,
            ApprovalContextJson: null,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));

    /// <summary>The instrument's identities, dates and status; the face value is never copied into audit JSON.</summary>
    private static string InstrumentAudit(GivenInstrumentRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        version = VersionText(row.Version),
        kind = ((GivenInstrumentKind)row.Kind).ToString(),
        status = ((GivenInstrumentStatus)row.Status).ToString(),
        row.PartyId,
        row.CompanyAccountId,
        row.BankAccountId,
        row.SerialNumber,
        row.DueOn,
        row.IssuedOn,
        row.CurrencyId,
        row.StatusChangedOn,
    }, AuditJson);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static GivenInstrumentCommandResult Refused(FinanceContext context, CommandOutcome outcome,
        params ValidationIssue[] issues) =>
        new GivenInstrumentCommandResult(outcome, null, IsReplay: false, context.CorrelationId, issues);
}
