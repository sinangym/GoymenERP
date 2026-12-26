using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// Reads one journal source under an exclusive row lock. Every reversal and rejection of these records reads the original row inside its own
/// serializable transaction, so it waits for this lock, and this lock waits for one already running; what is read after it is settled.
/// An expense payment, a transfer and an exchange stay a source after their rejection: the counter fact has its own journal.
/// </summary>
internal sealed class FinanceJournalSourceHoldPortV1(FinanceDbContext db, ICompanyContext company) : IFinanceJournalSourceHoldPortV1
{
    // Below the command timeout: a longer wait answers "unreadable" instead of holding the caller's transaction.
    private const string LockTimeout = "SET LOCK_TIMEOUT 5000;";
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();
    private const string DefaultLockTimeout = "SET LOCK_TIMEOUT -1;";

    public async Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (!Current(companyId) || expected.SourceId == Guid.Empty || db.Database.CurrentTransaction is not null) return new Hold(null, default);
        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(LockTimeout, cancellationToken);
            var answer = await ReadAsync(companyId, expected, cancellationToken);
            await db.Database.ExecuteSqlRawAsync(DefaultLockTimeout, cancellationToken);
            if (answer.State == FinanceJournalSourceHoldStateV1.Matches && Current(companyId))
            {
                var held = new Hold(transaction, answer);
                transaction = null;
                return held;
            }

            return new Hold(null, Current(companyId) ? answer : default);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is DbException or JsonException or InvalidOperationException { InnerException: DbException })
        {
            return new Hold(null, default);
        }
        finally
        {
            if (transaction is not null) await transaction.DisposeAsync();
        }
    }

    public async Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid transferId, CancellationToken cancellationToken = default)
    {
        if (!Current(companyId)) return null;
        try
        {
            var recorder = await db.CashTransfers.AsNoTracking().Where(row => row.CompanyId == companyId && row.Id == transferId && row.TransferConfirmed)
                .Select(row => row.RecordedBy).SingleOrDefaultAsync(cancellationToken);
            return Guid.TryParse(recorder, CultureInfo.InvariantCulture, out var person) && person != Guid.Empty ? person : null;
        }
        catch (DbException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private Task<Answer> ReadAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken) => expected.Kind switch
    {
        FinanceJournalSourceHoldKindV1.BankReceipt => ReceiptAsync(companyId, expected, cancellationToken),
        FinanceJournalSourceHoldKindV1.ExpensePayment => ExpenseAsync(companyId, expected, cancellationToken),
        FinanceJournalSourceHoldKindV1.CashTransfer => TransferAsync(companyId, expected, cancellationToken),
        FinanceJournalSourceHoldKindV1.CashExchangeBookValue => ExchangeAsync(companyId, expected, cancellationToken),
        FinanceJournalSourceHoldKindV1.CreditMovement => CreditAsync(companyId, expected, cancellationToken),
        _ => Task.FromResult(default(Answer)),
    };

    private async Task<Answer> ReceiptAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken)
    {
        var row = await db.ReceiptDrafts.FromSql(
                $"SELECT * FROM [finance].[ReceiptDrafts] WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {expected.SourceId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is not { Stage: ReceiptStages.Recorded, TreasuryKind: TreasuryKinds.Bank, RecordedAtUtc: not null }
            || await db.ReversalProposals.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.Status == ReversalProposalStatuses.Approved
                && (x.OriginalSourceId == row.Id || x.ReversalSourceId == row.Id), cancellationToken)
            || await db.ReceiptRejections.AsNoTracking().AnyAsync(x => x.CompanyId == companyId
                && (x.OriginalSourceId == row.Id || x.ReversalSourceId == row.Id), cancellationToken)) return Withdrawn;
        if (!Same(row.AmountText, expected.Amount) || row.CurrencyId != expected.CurrencyId) return Changed;
        // A POS split the draft books must be the recorded one; a recorded split that does not total the gross books nothing.
        if (row.PosBankNetAmountText is { } net)
        {
            if (!FinanceExactDecimalText.TryParsePositive(net, out var bank) || !FinanceExactDecimalText.TryParsePositive(row.AmountText, out var gross)
                || !FinanceExactDecimalText.TryParseNonNegative(row.PosCommissionAmountText, out var commission)
                || !FinanceExactDecimalText.Equal(bank.Add(commission).Text, gross.Text)) return default;
        }

        // Without a recorded split the bank received the whole amount.
        if (expected.BankNet is not null && !Same(row.PosBankNetAmountText ?? row.AmountText, expected.BankNet)
            || expected.Commission is not null && !Same(row.PosCommissionAmountText ?? "0", expected.Commission)) return Changed;
        return Matches(row.Version, row.ProfileId, row.ProfileVersion);
    }

    private async Task<Answer> ExpenseAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken)
    {
        var row = await db.ExpensePayments.FromSql(
                $"SELECT * FROM [finance].[ExpensePayments] WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {expected.SourceId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is not { Status: ExpensePaymentStatuses.Recorded, PaymentConfirmed: true }) return Withdrawn;
        return Same(row.AmountText, expected.Amount) && row.CurrencyId == expected.CurrencyId
            ? Matches(row.Version, row.ProfileId, row.ProfileVersion) : Changed;
    }

    private async Task<Answer> TransferAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken)
    {
        var row = await LockTransferAsync(companyId, expected.SourceId, cancellationToken);
        if (row is not { Kind: CashTransferKinds.SameCurrency, TransferConfirmed: true }) return Withdrawn;
        return Same(row.SourceAmountText, expected.Amount) && Same(row.TargetAmountText, expected.Amount)
            && row.SourceCurrencyId == expected.CurrencyId && row.TargetCurrencyId == expected.CurrencyId
            ? Matches(row.Version, row.SourceProfileId, row.SourceProfileVersion) : Changed;
    }

    private async Task<Answer> ExchangeAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken)
    {
        var proposal = await db.CashExchangeBookValueProposals.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == expected.SourceId, cancellationToken);
        if (proposal is null || await LockTransferAsync(companyId, proposal.TransferId, cancellationToken)
                is not { Kind: CashTransferKinds.CurrencyExchange, TransferConfirmed: true } transfer
            || !await db.CashExchangeBookValueDecisions.AsNoTracking().AnyAsync(x => x.CompanyId == companyId && x.ProposalId == proposal.Id
                && x.TransferId == transfer.Id && x.Approved, cancellationToken)) return Withdrawn;
        // The approved value is version 2 of its proposal; its amounts are the published fact's.
        return await PublishedAsync(companyId, expected, FinanceFinancialMovementEventsV1.CashExchangeBookValueApproved, cancellationToken) is not null
            ? Matches(2, transfer.SourceProfileId, transfer.SourceProfileVersion) : Changed;
    }

    private async Task<Answer> CreditAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, CancellationToken cancellationToken)
    {
        if (await PublishedAsync(companyId, expected, FinanceCreditMovementEventsV1.Recorded, cancellationToken) is not { } published) return Changed;
        var row = await db.CreditMovements.FromSql(
                $"SELECT * FROM [finance].[CreditMovements] WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {published.AggregateId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is not { Status: (int)CreditMovementStatusV1.Approved, ReversedByMovementId: null }) return Withdrawn;
        return row.CurrencyId == expected.CurrencyId && row.Version == published.AggregateVersion
            && JsonSerializer.Deserialize<CreditPlanToleranceSnapshotV1>(row.MoneyProfileJson, Json) is { } profile
            ? Matches(row.Version, profile.ProfileId.ToString("D"), profile.ProfileVersion.ToString(CultureInfo.InvariantCulture)) : Changed;
    }

    private Task<CashTransferRow?> LockTransferAsync(Guid companyId, Guid transferId, CancellationToken cancellationToken) =>
        db.CashTransfers.FromSql(
                $"SELECT * FROM [finance].[CashTransfers] WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {transferId}")
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    /// <summary>The fact Finance itself published under the event the caller holds, only when its content is byte for byte the same.</summary>
    private async Task<FinanceOutboxRow?> PublishedAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected, string eventType,
        CancellationToken cancellationToken)
    {
        if (expected.EventId is not { } eventId) return null;
        var row = await db.OutboxMessages.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == eventId && x.EventType == eventType, cancellationToken);
        return row is not null && string.Equals(CashExchangeBookValueServiceV1.Hash(row.PayloadJson), expected.EventSha256, StringComparison.OrdinalIgnoreCase)
            ? row : null;
    }

    private bool Current(Guid companyId) => companyId != Guid.Empty && company.IsResolved && company.CompanyId == companyId;

    private static bool Same(string? recorded, decimal? expected) => recorded is not null && expected is { } amount
        && FinanceExactDecimalText.Equal(recorded, amount.ToString(CultureInfo.InvariantCulture));

    private static readonly Answer Withdrawn = new Answer(FinanceJournalSourceHoldStateV1.Withdrawn);
    private static readonly Answer Changed = new Answer(FinanceJournalSourceHoldStateV1.Changed);

    private static Answer Matches(long version, string profileId, string profileVersion) => new Answer(FinanceJournalSourceHoldStateV1.Matches,
        version.ToString(CultureInfo.InvariantCulture), new ProfileReference(profileId, profileVersion));

    private readonly record struct Answer(FinanceJournalSourceHoldStateV1 State, string? Version = null, ProfileReference? Profile = null);

    private sealed class Hold(IDbContextTransaction? transaction, Answer answer) : IFinanceJournalSourceHoldV1
    {
        public FinanceJournalSourceHoldStateV1 State => answer.State;
        public string? Version => answer.Version;
        public ProfileReference? Profile => answer.Profile;

        // Nothing was written: the end of the transaction only gives the lock back.
        public ValueTask DisposeAsync() => transaction?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
