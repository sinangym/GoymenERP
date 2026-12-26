using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D310 S7: Finance's answers to the opening voucher, read by Finance's own tenant-filtered context on the caller's
/// connection and SERIALIZABLE transaction. It writes nothing. Any failure but a cancellation or a deadlock (whose
/// transaction the caller must run again) is the separate Unavailable answer, never an empty list.
/// </summary>
internal sealed class FinanceOpeningVoucherSourceReadPortV1(ICompanyContext company) : IFinanceOpeningVoucherSourceReadPortV1
{
    private const int Approved = 2;

    private static readonly FinanceOpeningPendingLinesAnswerV1 LinesUnavailable = new(FinanceOpeningVoucherSourceStatusV1.Unavailable, []);
    private static readonly FinanceOpeningOpenItemAmountsAnswerV1 AmountsUnavailable =
        new(FinanceOpeningVoucherSourceStatusV1.Unavailable, null, [], []);
    private static readonly FinanceOpeningInstrumentAmountsAnswerV1 InstrumentsUnavailable =
        new(FinanceOpeningVoucherSourceStatusV1.Unavailable, null, []);

    public Task<FinanceOpeningPendingLinesAnswerV1> ReadPendingLinesAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, CancellationToken cancellationToken = default) =>
        ReadAsync(connection, transaction, companyId, LinesUnavailable, async database =>
        {
            var openItems = await (
                    from batch in database.OpenItemOpeningBatches.AsNoTracking()
                    join line in database.OpenItemOpeningBatchLines.AsNoTracking() on batch.Id equals line.BatchId
                    where batch.Status == Approved && !line.Released && !database.OpenItems.Any(item => item.Id == line.OpenItemId)
                    select new { batch.Id, line.LineNumber, Number = line.DocumentNumber, Amount = line.OutstandingAmountText,
                        line.CurrencyId, line.CurrencyCode, batch.ApplyFailureCode })
                .ToListAsync(cancellationToken);
            var instruments = await (
                    from batch in database.InstrumentOpeningBatches.AsNoTracking()
                    join line in database.InstrumentOpeningBatchLines.AsNoTracking() on batch.Id equals line.BatchId
                    where batch.Status == Approved && !line.Released
                        && !database.CustomerInstruments.Any(item => item.Id == line.InstrumentId)
                        && !database.GivenInstruments.Any(item => item.Id == line.InstrumentId)
                    select new { batch.Id, line.LineNumber, Number = line.SerialNumber, Amount = line.AmountText,
                        line.CurrencyId, line.CurrencyCode, batch.ApplyFailureCode })
                .ToListAsync(cancellationToken);
            var lines = openItems.Select(line => new FinanceOpeningPendingLineV1(FinanceOpeningLateLedgerFormatV1.OpenItems, line.Id,
                    line.LineNumber, line.Number, line.Amount, line.CurrencyId, line.CurrencyCode,
                    line.ApplyFailureCode ?? FinanceOpeningPendingLineV1.NotApplied))
                .Concat(instruments.Select(line => new FinanceOpeningPendingLineV1(FinanceOpeningLateLedgerFormatV1.Instruments, line.Id,
                    line.LineNumber, line.Number, line.Amount, line.CurrencyId, line.CurrencyCode,
                    line.ApplyFailureCode ?? FinanceOpeningPendingLineV1.NotApplied)))
                .OrderBy(line => line.BatchKind, StringComparer.Ordinal).ThenBy(line => line.BatchId).ThenBy(line => line.LineNumber);
            return new FinanceOpeningPendingLinesAnswerV1(FinanceOpeningVoucherSourceStatusV1.Read, [.. lines]);
        });

    public Task<FinanceOpeningOpenItemAmountsAnswerV1> ReadOpenItemAmountsAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default) =>
        ReadAsync(connection, transaction, companyId, AmountsUnavailable, async database =>
        {
            // The opening amount is what the item started with; a later payment does not change the opening voucher.
            var items = await database.OpenItems.AsNoTracking().Where(item => item.LedgerOn == cutoff)
                .Select(item => new Item(item.Id, item.SourceKind, item.Direction, item.PartyId, item.CompanyAccountId, item.CurrencyId,
                    item.OriginalAmountText, item.ExchangeRateText)).ToListAsync(cancellationToken);
            return Amounts(cutoff, items) ?? AmountsUnavailable;
        });

    public Task<FinanceOpeningInstrumentAmountsAnswerV1> ReadInstrumentAmountsAsync(DbConnection connection, DbTransaction transaction,
        Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default) =>
        ReadAsync(connection, transaction, companyId, InstrumentsUnavailable, async database =>
        {
            const int customerReversed = (int)CustomerInstrumentStatus.OpeningReversed;
            const int givenReversed = (int)GivenInstrumentStatus.OpeningReversed;
            // The line, not the instrument, holds the approved rate and TL value; the instrument tells its opening day.
            var lines = await database.InstrumentOpeningBatchLines.AsNoTracking()
                .Where(line => database.CustomerInstruments.Any(item => item.Id == line.InstrumentId && item.OpeningOn == cutoff
                        && item.Status != customerReversed)
                    || database.GivenInstruments.Any(item => item.Id == line.InstrumentId && item.OpeningOn == cutoff
                        && item.Status != givenReversed))
                .OrderBy(line => line.Direction).ThenBy(line => line.InstrumentId).ToListAsync(cancellationToken);
            return new FinanceOpeningInstrumentAmountsAnswerV1(FinanceOpeningVoucherSourceStatusV1.Read, cutoff,
                [.. lines.Select(line => new FinanceOpeningInstrumentAmountV1(line.InstrumentId,
                    line.Direction == FinanceInstrumentOpeningBatchService.ReceivedDirection ? FinanceInstrumentOpeningBatchFormatV1.Received
                        : FinanceInstrumentOpeningBatchFormatV1.Given,
                    line.StatusText, line.PartyId, line.CompanyAccountId, line.EndorseeCompanyAccountId, line.BankAccountId, line.CurrencyId,
                    line.AmountText, line.ExchangeRateText,
                    line.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? line.AmountText : line.FunctionalAmountText))]);
        });

    internal sealed record Item(Guid Id, string SourceKind, int Direction, Guid PartyId, Guid CompanyAccountId, Guid CurrencyId,
        string Amount, string? ExchangeRate);

    /// <summary>
    /// The groups of the voucher (YOL-D103, YOL-D105): each foreign-currency item is valued on its own at its own rate and
    /// rounded to kurus before it is added; a TL item is its own amount. Null when a stored amount cannot be read exactly.
    /// </summary>
    internal static FinanceOpeningOpenItemAmountsAnswerV1? Amounts(DateOnly cutoff, IReadOnlyCollection<Item> items)
    {
        var amounts = new List<FinanceOpeningOpenItemAmountV1>();
        var missing = new List<FinanceOpeningMissingRateV1>();
        foreach (var group in items.GroupBy(item => (item.SourceKind, item.Direction, item.PartyId, item.CompanyAccountId, item.CurrencyId,
                     Rate: RateKey(item.ExchangeRate)))
                     .OrderBy(group => group.Key.SourceKind, StringComparer.Ordinal).ThenBy(group => group.Key.CompanyAccountId)
                     .ThenBy(group => group.Key.CurrencyId).ThenBy(group => group.Key.Rate, StringComparer.Ordinal))
        {
            FinanceExactDecimalText.TryParseNonNegative("0", out var total);
            var local = total;
            var valued = true;
            foreach (var item in group.OrderBy(item => item.Id))
            {
                if (!FinanceExactDecimalText.TryParsePositive(item.Amount, out var amount)) return null;
                total = total.Add(amount);
                if (item.CurrencyId == SettingsCurrencyIdentitiesV1.TurkishLira)
                {
                    local = local.Add(amount);
                    continue;
                }

                if (item.ExchangeRate is null)
                {
                    valued = false;
                    missing.Add(new FinanceOpeningMissingRateV1(item.Id, item.SourceKind, item.CompanyAccountId, item.CurrencyId, item.Amount));
                    continue;
                }

                if (FinanceFunctionalAmountCalculator.TlValue(item.Amount, item.ExchangeRate) is not { } value
                    || !FinanceExactDecimalText.TryParseNonNegative(value, out var parsed)) return null;
                local = local.Add(parsed);
            }

            if (!Enum.IsDefined((FinanceOpenItemDirectionV1)group.Key.Direction)) return null;
            amounts.Add(new FinanceOpeningOpenItemAmountV1(group.Key.SourceKind, (FinanceOpenItemDirectionV1)group.Key.Direction,
                group.Key.PartyId, group.Key.CompanyAccountId, group.Key.CurrencyId, group.Key.Rate, group.Count(), total.Text,
                valued ? local.Text : null));
        }

        return new FinanceOpeningOpenItemAmountsAnswerV1(FinanceOpeningVoucherSourceStatusV1.Read, cutoff, amounts, missing);
    }

    /// <summary>"40" and "40.00" are one rate: the text without trailing fraction zeros.</summary>
    private static string? RateKey(string? rate) =>
        rate is null || !rate.Contains('.', StringComparison.Ordinal) ? rate : rate.TrimEnd('0').TrimEnd('.');

    private async Task<T> ReadAsync<T>(DbConnection connection, DbTransaction transaction, Guid companyId, T unavailable,
        Func<FinanceDbContext, Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty) throw new ArgumentException("A company id is required.", nameof(companyId));
        // A weaker transaction would let a line be recorded, or a batch approved, between this answer and the voucher.
        if (!company.IsResolved || company.CompanyId != companyId || connection.State != ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection) || transaction.IsolationLevel != IsolationLevel.Serializable)
            return unavailable;
        try
        {
            await using var database = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(connection, contextOwnsConnection: false).Options, company);
            await database.Database.UseTransactionAsync(transaction);
            return await read(database);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !FinanceOpeningLedgerDay.IsDeadlock(exception))
        {
            return unavailable;
        }
    }
}
