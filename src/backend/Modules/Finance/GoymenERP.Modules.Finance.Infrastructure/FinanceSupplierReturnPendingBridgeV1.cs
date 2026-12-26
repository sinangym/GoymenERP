using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-080 bridge (R6, Q-06): the pending return value Finance caps a supplier payment with, composed from the producer's
/// answer and Finance's OWN acceptances. Purchasing stops counting a return document only once it has learned of Finance's
/// acceptance; in between, the accepted credit has already reduced the invoice's open payable, so the document's value would
/// be taken off twice. Finance therefore takes off, once per document, the accepted amount of every distinct return document
/// the producer still lists. Only Finance's acceptance ends the hold: a cancelled document or a refused acceptance does not.
/// <para>
/// Read order, which the caller completes by reading the open payable LAST: the producer, then Finance's acceptances. An
/// acceptance that lands after the acceptance read has already lowered the payable the caller reads next and is still
/// counted as pending, so a race can only hold back too much, never pay a returned good.
/// </para>
/// <para>
/// State mapping: None is zero; Amount is the producer's value less the accepted documents, never below zero;
/// AmountUnavailable leaves the invoice unanswered (closed for payment), never zero. The producer is asked in parts of
/// <see cref="IFinanceSupplierReturnSourcePortV1.MaximumInvoices"/>; any part that fails makes the whole answer unavailable.
/// </para>
/// </summary>
internal sealed class FinanceSupplierReturnPendingBridgeV1(IFinanceSupplierReturnSourcePortV1 source, FinanceDbContext database)
    : IFinanceSupplierReturnPendingPortV1
{
    private static readonly FinanceSupplierReturnPendingResultV1 Unavailable = new(false, []);

    public async Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoiceIds);
        var asked = invoiceIds.Distinct().ToArray();
        if (companyId == Guid.Empty || asked.Contains(Guid.Empty)) return Unavailable;
        if (asked.Length == 0) return new(true, []);

        var answers = new List<FinanceSupplierReturnSourceAnswerV1>(asked.Length);
        foreach (var part in asked.Chunk(IFinanceSupplierReturnSourcePortV1.MaximumInvoices))
        {
            IReadOnlyList<FinanceSupplierReturnSourceAnswerV1> read;
            try
            {
                read = await source.ReadAsync(companyId, part, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                return Unavailable;
            }
            if (read is null || read.Count != part.Length || read.Select(x => x.InvoiceId).Except(part).Any()
                || read.Select(x => x.InvoiceId).Distinct().Count() != part.Length)
                return Unavailable;
            answers.AddRange(read);
        }

        // After the producer: Finance's own acceptances of the documents it still lists (each document once).
        var documents = answers.Where(x => x.State == FinanceSupplierReturnSourceStatesV1.Amount)
            .SelectMany(x => x.ReturnInvoiceIds ?? []).Distinct().ToArray();
        var accepted = new List<(Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)>();
        foreach (var part in documents.Chunk(IFinanceSupplierReturnSourcePortV1.MaximumInvoices))
        {
            var rows = await database.CustomerReturnCredits.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.SourceKind == FinanceCustomerReturnCreditRules.SupplierSourceKind
                    && part.Contains(x.DocumentId))
                .Select(x => new { x.DocumentId, x.OriginalInvoiceId, x.CurrencyId, x.AmountText })
                .ToListAsync(cancellationToken);
            accepted.AddRange(rows.Select(x => (x.DocumentId, x.OriginalInvoiceId, x.CurrencyId, x.AmountText)));
        }
        if (accepted.GroupBy(x => x.DocumentId).Any(group => group.Count() != 1)) return Unavailable;
        var byDocument = accepted.ToDictionary(x => x.DocumentId);

        var invoices = new List<FinanceSupplierReturnPendingV1>(answers.Count);
        foreach (var answer in answers)
        {
            if (Map(answer, byDocument) is { } mapped) invoices.Add(mapped);
        }
        return new(true, invoices);
    }

    /// <summary>The rule, free of the database. Null: the invoice is not answered (closed for payment).</summary>
    internal static FinanceSupplierReturnPendingV1? Map(FinanceSupplierReturnSourceAnswerV1 answer,
        IReadOnlyDictionary<Guid, (Guid DocumentId, Guid InvoiceId, Guid CurrencyId, string AmountText)> accepted)
    {
        if (answer.CurrencyId is not { } currency || currency == Guid.Empty || answer.InvoiceVersion is not { } version)
            return null;
        var versionText = version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        switch (answer.State)
        {
            case FinanceSupplierReturnSourceStatesV1.None:
                return new(answer.InvoiceId, currency, "0", versionText);
            case FinanceSupplierReturnSourceStatesV1.Amount:
                if (!FinanceExactDecimalText.TryParseNonNegative(answer.PendingPayable, out var pending)) return null;
                foreach (var documentId in (answer.ReturnInvoiceIds ?? []).Distinct())
                {
                    if (!accepted.TryGetValue(documentId, out var credit)) continue;
                    // A credit of another invoice or currency is not this invoice's document: not understood, so closed.
                    if (credit.InvoiceId != answer.InvoiceId || credit.CurrencyId != currency
                        || !FinanceExactDecimalText.TryParseNonNegative(credit.AmountText, out var amount))
                        return null;
                    pending = pending.CompareTo(amount) <= 0 ? Zero() : pending.Subtract(amount);
                }
                return new(answer.InvoiceId, currency, pending.Text, versionText);
            default:
                // AmountUnavailable, or a state this contract does not know: never zero.
                return null;
        }
    }

    private static FinanceExactDecimalText Zero()
    {
        FinanceExactDecimalText.TryParseNonNegative("0", out var zero);
        return zero;
    }
}

/// <summary>AG-080 bridge registration: the host calls it once it has composed <see cref="IFinanceSupplierReturnSourcePortV1"/>.</summary>
public static class FinanceSupplierReturnPendingBridgeRegistrationV1
{
    public static IServiceCollection AddFinanceSupplierReturnPendingBridgeV1(this IServiceCollection services)
    {
        services.AddScoped<IFinanceSupplierReturnPendingPortV1>(provider => new FinanceSupplierReturnPendingBridgeV1(
            provider.GetRequiredService<IFinanceSupplierReturnSourcePortV1>(), provider.GetRequiredService<FinanceDbContext>()));
        return services;
    }
}
