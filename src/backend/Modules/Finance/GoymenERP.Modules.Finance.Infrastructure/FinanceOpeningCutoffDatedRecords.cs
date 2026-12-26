using System.Linq.Expressions;
using System.Reflection;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: the stored Finance records a NEW cut-off day would leave behind it — every row of a
/// <see cref="FinanceOpeningCutoffCatalog.RowClass.Dated"/> type with a book date on or before that day. The types and their
/// dates come only from the catalog, so a row type added there is counted without a change here; a type this read cannot
/// date throws and the caller answers "not known".
/// <list type="bullet">
/// <item>Not counted: what an opening produced (an open item with a ledger day, an instrument of an opening batch line and
/// its movement on the line's as-of day), and official invoices with their cancellations, which the invoice count of the
/// same answer judges by its own rule.</item>
/// <item>A reversed record and its reversal are both counted: nothing is netted here.</item>
/// <item>A row of a type that must carry a date but has none (written before the date was kept) is counted: it cannot be
/// shown to be after the new day.</item>
/// <item>A draft or proposal outside the dated types is not counted: the guard judges the row its approval writes.</item>
/// </list>
/// </summary>
internal static class FinanceOpeningCutoffDatedRecords
{
    private static readonly MethodInfo ReadTypeMethod =
        typeof(FinanceOpeningCutoffDatedRecords).GetMethod(nameof(ReadTypeAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    internal static async Task<(int Count, DateOnly? Earliest, DateOnly? Latest)> ReadAsync(FinanceDbContext database, Guid companyId, DateOnly newCutoff,
        CancellationToken cancellationToken)
    {
        if (!FinanceBusinessDay.TryStartOf(newCutoff.AddDays(1), out var dayAfter))
            throw new InvalidOperationException("The business day could not be resolved.");
        var total = 0;
        DateOnly? earliest = null;
        DateOnly? latest = null;
        foreach (var (type, rule) in FinanceOpeningCutoffCatalog.Rules)
        {
            if (rule.Class != FinanceOpeningCutoffCatalog.RowClass.Dated || type == typeof(FinanceInvoiceCancellationRow)) continue;
            var (count, first, last) = await (Task<(int, DateOnly?, DateOnly?)>)ReadTypeMethod.MakeGenericMethod(type)
                .Invoke(null, [database, rule, companyId, newCutoff, dayAfter, cancellationToken])!;
            total = checked(total + count);
            if (first is { } day && (earliest is null || day < earliest)) earliest = day;
            if (last is { } end && (latest is null || end > latest)) latest = end;
        }

        return (total, earliest, latest);
    }

    /// <summary>
    /// The approved openings still in force, whatever their day: open-item and instrument opening batches with a line that was
    /// neither excluded nor reversed, and approved opening balances. They were approved as of the cut-off in force then.
    /// </summary>
    internal static async Task<int> ApprovedOpeningsAsync(FinanceDbContext database, Guid companyId, CancellationToken cancellationToken)
    {
        const int approvedBatch = 2;
        var itemLines = database.Set<FinanceOpenItemOpeningBatchLineRow>();
        var instrumentLines = database.Set<FinanceInstrumentOpeningBatchLineRow>();
        var items = await database.Set<FinanceOpenItemOpeningBatchRow>().AsNoTracking().CountAsync(batch => batch.CompanyId == companyId
            && batch.Status == approvedBatch
            && itemLines.Any(line => line.CompanyId == companyId && line.BatchId == batch.Id && !line.Released), cancellationToken);
        var instruments = await database.Set<FinanceInstrumentOpeningBatchRow>().AsNoTracking().CountAsync(batch =>
            batch.CompanyId == companyId && batch.Status == approvedBatch
            && instrumentLines.Any(line => line.CompanyId == companyId && line.BatchId == batch.Id && !line.Released), cancellationToken);
        var balances = await database.Set<OpeningBalanceRow>().AsNoTracking().CountAsync(opening => opening.CompanyId == companyId
            && opening.Status == FinanceOpeningBalanceService.Approved, cancellationToken);
        return checked(items + instruments + balances);
    }

    private static async Task<(int Count, DateOnly? Earliest, DateOnly? Latest)> ReadTypeAsync<T>(FinanceDbContext database,
        FinanceOpeningCutoffCatalog.Rule rule, Guid companyId, DateOnly newCutoff, DateTimeOffset dayAfter,
        CancellationToken cancellationToken) where T : class, IFinanceTenantRow
    {
        string[] dates = rule.Today
            ? [rule.SavedAt ?? throw new InvalidOperationException($"{typeof(T).Name} names no stored day.")]
            : [.. rule.Dates];
        if (dates.Length == 0) throw new InvalidOperationException($"{typeof(T).Name} names no date.");

        var row = Expression.Parameter(typeof(T), "row");
        Expression? onOrBefore = null;
        Expression? undated = null;
        foreach (var date in dates)
        {
            var on = OnOrBefore(Expression.Property(row, date), newCutoff, dayAfter);
            onOrBefore = onOrBefore is null ? on : Expression.OrElse(onOrBefore, on);
            var none = IsNull(Expression.Property(row, date));
            undated = undated is null ? none : Expression.AndAlso(undated, none);
        }

        var match = rule.DateRequired ? Expression.OrElse(onOrBefore!, undated!) : onOrBefore!;
        var rows = NotFromAnOpening(database, database.Set<T>().AsNoTracking().Where(item => item.CompanyId == companyId))
            .Where(Expression.Lambda<Func<T, bool>>(match, row));
        var count = await rows.CountAsync(cancellationToken);
        if (count == 0) return (0, null, null);

        DateOnly? earliest = null;
        DateOnly? latest = null;
        foreach (var date in dates)
        {
            // Of a row with two dates only the ones behind the new cut-off are named.
            var property = Expression.Property(row, date);
            var behind = rows.Where(Expression.Lambda<Func<T, bool>>(OnOrBefore(property, newCutoff, dayAfter), row));
            DateOnly? first, last;
            if (Underlying(property.Type) == typeof(DateOnly))
            {
                var day = Expression.Lambda<Func<T, DateOnly?>>(Expression.Convert(property, typeof(DateOnly?)), row);
                (first, last) = (await behind.MinAsync(day, cancellationToken), await behind.MaxAsync(day, cancellationToken));
            }
            else
            {
                var instant = Expression.Lambda<Func<T, DateTimeOffset?>>(Expression.Convert(property, typeof(DateTimeOffset?)), row);
                if (!FinanceOpeningCutoffCatalog.TryDateOf(await behind.MinAsync(instant, cancellationToken), out first)
                    || !FinanceOpeningCutoffCatalog.TryDateOf(await behind.MaxAsync(instant, cancellationToken), out last))
                    throw new InvalidOperationException("The business day could not be resolved.");
            }

            if (first is { } start && (earliest is null || start < earliest)) earliest = start;
            if (last is { } end && (latest is null || end > latest)) latest = end;
        }

        return (count, earliest, latest);
    }

    /// <summary>A day on or before the new cut-off; an instant before the start of the business day after it.</summary>
    private static Expression OnOrBefore(MemberExpression property, DateOnly newCutoff, DateTimeOffset dayAfter)
    {
        var type = Underlying(property.Type);
        if (type == typeof(DateOnly))
            return Expression.LessThanOrEqual(Expression.Convert(property, typeof(DateOnly?)), Expression.Constant(newCutoff, typeof(DateOnly?)));
        if (type == typeof(DateTimeOffset))
            return Expression.LessThan(Expression.Convert(property, typeof(DateTimeOffset?)), Expression.Constant(dayAfter, typeof(DateTimeOffset?)));
        throw new InvalidOperationException($"{property.Member.DeclaringType?.Name}.{property.Member.Name} is not a date.");
    }

    private static Expression IsNull(MemberExpression property) => Nullable.GetUnderlyingType(property.Type) is null
        ? Expression.Constant(false)
        : Expression.Equal(property, Expression.Constant(null, property.Type));

    private static Type Underlying(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    private static IQueryable<T> NotFromAnOpening<T>(FinanceDbContext database, IQueryable<T> rows) where T : class
    {
        var lines = database.Set<FinanceInstrumentOpeningBatchLineRow>();
        return rows switch
        {
            IQueryable<FinanceOpenItemRow> items => (IQueryable<T>)items.Where(item => item.LedgerOn == null
                && item.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                && item.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment),
            IQueryable<CustomerInstrumentRow> received => (IQueryable<T>)received.Where(instrument =>
                !lines.Any(line => line.CompanyId == instrument.CompanyId && line.InstrumentId == instrument.Id)),
            IQueryable<GivenInstrumentRow> given => (IQueryable<T>)given.Where(instrument =>
                !lines.Any(line => line.CompanyId == instrument.CompanyId && line.InstrumentId == instrument.Id)),
            IQueryable<CustomerInstrumentMovementRow> steps => (IQueryable<T>)steps.Where(step => !lines.Any(line =>
                line.CompanyId == step.CompanyId && line.InstrumentId == step.InstrumentId && line.AsOfDate == step.OccurredOn)),
            IQueryable<GivenInstrumentMovementRow> steps => (IQueryable<T>)steps.Where(step => !lines.Any(line =>
                line.CompanyId == step.CompanyId && line.InstrumentId == step.InstrumentId && line.AsOfDate == step.OccurredOn)),
            _ => rows,
        };
    }
}
