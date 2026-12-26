using System.Data;
using System.Data.Common;
using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>
/// The opening gate's two Finance reads over Finance's own contract; no Finance table is read here. Within the approval they run on its
/// connection and transaction, after it took the opening release lock. Without one (difference report, preparation) they run in a
/// serializable read of their own that is rolled back. A host without Finance's port, another cutoff day or an unreadable figure is
/// Unavailable, never "none".
/// </summary>
public sealed class FinanceAccountingOpeningReadPortV1(AccountingDbContext db, ICompanyContext company,
    IFinanceOpeningVoucherSourceReadPortV1? finance = null) : IAccountingOpeningForeignItemsReadPortV1, IAccountingOpeningPendingLinesReadPortV1
{
    private const int DeadlockVictim = 1205;

    public Task<AccountingOpeningPendingLinesAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
        WithinAsync(companyId, AccountingOpeningPendingLinesAnswerV1.Unavailable(), async (port, connection, transaction) =>
        {
            var answer = await port.ReadPendingLinesAsync(connection, transaction, companyId, cancellationToken);
            return answer.Status != FinanceOpeningVoucherSourceStatusV1.Read ? AccountingOpeningPendingLinesAnswerV1.Unavailable()
                : new AccountingOpeningPendingLinesAnswerV1(AccountingOpeningPendingLinesStatusV1.Read,
                [
                    .. answer.Lines.Select(line => new AccountingOpeningPendingLineV1(BatchKind: line.BatchKind, BatchId: line.BatchId,
                        LineNumber: line.LineNumber, DocumentNumber: line.DocumentNumber, Amount: line.Amount, CurrencyId: line.CurrencyId,
                        ReasonCode: line.ReasonCode)),
                ]);
        }, cancellationToken);

    public Task<AccountingOpeningForeignItemsAnswerV1> ReadAsync(Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default) =>
        WithinAsync(companyId, AccountingOpeningForeignItemsAnswerV1.Unavailable(), async (port, connection, transaction) =>
        {
            var items = await port.ReadOpenItemAmountsAsync(connection, transaction, companyId, cutoff, cancellationToken);
            if (items.Status != FinanceOpeningVoucherSourceStatusV1.Read) return AccountingOpeningForeignItemsAnswerV1.Unavailable();
            var instruments = await port.ReadInstrumentAmountsAsync(connection, transaction, companyId, cutoff, cancellationToken);
            return Foreign(items, instruments, cutoff);
        }, cancellationToken);

    /// <summary>
    /// The foreign figures of both answers, one row for each currency, rate and side. A received cheque or note still held is an asset
    /// (debit) and one the company gave is a debt (credit). What an endorsed, bounced or protested one is in the opening is not decided
    /// (<c>ASSUMPTION-ACL3-2</c>): it is counted and stops the opening instead of being placed by a guess.
    /// </summary>
    public static AccountingOpeningForeignItemsAnswerV1 Foreign(FinanceOpeningOpenItemAmountsAnswerV1 items,
        FinanceOpeningInstrumentAmountsAnswerV1 instruments, DateOnly cutoff)
    {
        if (items.Status != FinanceOpeningVoucherSourceStatusV1.Read || instruments.Status != FinanceOpeningVoucherSourceStatusV1.Read
            || items.CutoffDate != cutoff || instruments.CutoffDate != cutoff)
        {
            return AccountingOpeningForeignItemsAnswerV1.Unavailable();
        }

        var read = new List<AccountingOpeningForeignItemsV1>();
        var (unrated, unruled) = (0, 0);
        if (Sides(items) is not { } sides) return AccountingOpeningForeignItemsAnswerV1.Unavailable();
        foreach (var item in items.Amounts.Where(item => item.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira))
        {
            PostingSide? side = item.Direction switch
            {
                FinanceOpenItemDirectionV1.Receivable => PostingSide.Debit,
                FinanceOpenItemDirectionV1.Payable => PostingSide.Credit,
                _ => null,
            };
            if (side is null || item.Items < 1) return AccountingOpeningForeignItemsAnswerV1.Unavailable();
            if (item.ExchangeRate is null || item.LocalAmount is null) unrated += item.Items;
            else if (Row(side.Value, item.CurrencyId, item.ExchangeRate, item.Amount, item.LocalAmount, item.Items) is { } row) read.Add(row);
            else return AccountingOpeningForeignItemsAnswerV1.Unavailable();
        }

        // An item without a rate is named in one list and leaves its group without a TL amount in the other; it is counted once.
        unrated = Math.Max(unrated, items.MissingRates.Count);
        foreach (var paper in instruments.Instruments.Where(paper => paper.CurrencyId != SettingsCurrencyIdentitiesV1.TurkishLira))
        {
            PostingSide? side = (paper.Direction, paper.Status) switch
            {
                ("Received", "InPortfolio" or "AtBank") => PostingSide.Debit,
                ("Given", "Issued") => PostingSide.Credit,
                _ => null,
            };
            if (side is null) unruled++;
            else if (paper.ExchangeRate is null || paper.LocalAmount is null) unrated++;
            else if (Row(side.Value, paper.CurrencyId, paper.ExchangeRate, paper.Amount, paper.LocalAmount, 1) is { } row) read.Add(row);
            else return AccountingOpeningForeignItemsAnswerV1.Unavailable();
        }

        return new AccountingOpeningForeignItemsAnswerV1(AccountingOpeningForeignItemsStatusV1.Read,
        [
            .. read.GroupBy(row => (row.CurrencyId, row.Rate, row.Side)).Select(group => new AccountingOpeningForeignItemsV1(group.Key.Side,
                group.Key.CurrencyId, group.Key.Rate, group.Sum(row => row.Amount), group.Sum(row => row.LocalAmount), group.Sum(row => row.Count))),
        ], unrated, unruled) { PartySides = unrated == 0 && items.MissingRates.Count == 0 ? sides : null };
    }

    /// <summary>Both sides of the open items in TL (a TL item is its own TL); null when a figure cannot be read. An item without a TL amount adds nothing: its answer states no sides.</summary>
    private static AccountingOpeningPartySidesV1? Sides(FinanceOpeningOpenItemAmountsAnswerV1 items)
    {
        var (receivable, payable) = (0m, 0m);
        foreach (var item in items.Amounts)
        {
            if ((item.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? item.Amount : item.LocalAmount) is not { } text) continue;
            if (Read(text) is not { } lira) return null;
            if (item.Direction == FinanceOpenItemDirectionV1.Receivable) receivable += lira;
            else payable += lira;
        }

        return new AccountingOpeningPartySidesV1(receivable, payable);
    }

    private static AccountingOpeningForeignItemsV1? Row(PostingSide side, Guid currency, string rate, string amount, string local, int items) =>
        Read(rate) is { } known && Read(amount) is { } foreign && Read(local) is { } lira
            ? new AccountingOpeningForeignItemsV1(side, currency, known, foreign, lira, items) : null;

    private static decimal? Read(string text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) && value > 0m ? value : null;

    private async Task<T> WithinAsync<T>(Guid companyId, T unavailable,
        Func<IFinanceOpeningVoucherSourceReadPortV1, DbConnection, DbTransaction, Task<T>> read, CancellationToken cancellationToken)
    {
        if (finance is not { } port || companyId == Guid.Empty || !company.IsResolved || company.CompanyId != companyId) return unavailable;
        try
        {
            if (db.Database.CurrentTransaction is { } current)
            {
                return current.GetDbTransaction() is { Connection: { } connection } joined ? await read(port, connection, joined) : unavailable;
            }

            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
            {
                await using var own = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
                var transaction = own.GetDbTransaction();
                var answer = await read(port, transaction.Connection!, transaction);
                await own.RollbackAsync(token);
                return answer;
            }, cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == DeadlockVictim && db.Database.CurrentTransaction is not null)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange, "The opening approval lost to a concurrent Finance change.", exception);
        }
    }
}
