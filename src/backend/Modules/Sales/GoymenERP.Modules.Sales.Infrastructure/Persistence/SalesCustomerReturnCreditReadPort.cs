using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.CustomerReturns;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// KT-16 / SAT-D545: <see cref="ISalesCustomerReturnCreditReadPortV1"/> over the stored returns. A shipment-linked return names its
/// shipment on the header; its lines carry the product, the shipment and the quantity in the invoice line's unit.
/// KT-16 v2: a key (shipment, product, unit) is credited only by the finalised return lines of exactly that key — the shipment on the
/// header AND on the line, the product and the unit identity — when they sum to at least what entered. Nothing is converted.
/// </summary>
public sealed class SalesCustomerReturnCreditReadPort(SalesDbContext context, ICompanyContext companyContext) : ISalesCustomerReturnCreditReadPortV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record StoredQuantity(Guid ShipmentId, Guid ProductId, Guid UnitId, decimal Quantity);

    public async Task<IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> ReadAsync(Guid companyId,
        IReadOnlyCollection<SalesReturnCreditQueryV1> queries, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queries);
        if (queries.Count > SalesReturnCreditContractV1.MaximumQueries)
        {
            throw new ArgumentOutOfRangeException(nameof(queries), "Bir okumada en fazla 500 sevk sorulur.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || companyContext.CompanyId != companyId)
        {
            return null;
        }

        try
        {
            var shipments = queries.Select(query => query.ShipmentId).Distinct().ToArray();
            if (shipments.Length == 0)
            {
                return new Dictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>();
            }

            var returns = await context.CustomerReturns.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.ShipmentId != null && shipments.Contains(row.ShipmentId.Value))
                .Select(row => new { row.ShipmentId, row.State, row.CreatedAtUtc, row.Id, row.LinesJson })
                .ToListAsync(cancellationToken);

            var documents = returns.Select(row => (Row: row, Lines: (JsonSerializer.Deserialize<List<StoredQuantity>>(row.LinesJson, Json) ?? [])
                .Where(line => line.ShipmentId == row.ShipmentId).ToList())).ToList();
            var answer = new Dictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>();
            foreach (var asked in queries.GroupBy(query => query.Key))
            {
                var key = asked.Key;
                var own = documents.Where(document => document.Row.ShipmentId == key.ShipmentId
                    && document.Lines.Any(line => line.ProductId == key.ProductId)).ToList();
                if (own.Count == 0)
                {
                    continue;
                }

                var latest = own.OrderByDescending(document => document.Row.CreatedAtUtc).ThenByDescending(document => document.Row.Id).First().Row;
                var status = Enum.IsDefined(typeof(SalesCustomerReturnState), latest.State)
                    ? ((SalesCustomerReturnState)latest.State).ToString()
                    : throw new InvalidOperationException("Kayıtlı iade durumu tanımsız.");
                var finalised = own.Where(document => document.Row.State == (int)SalesCustomerReturnState.Finalized)
                    .SelectMany(document => document.Lines)
                    .Where(line => line.ProductId == key.ProductId && line.UnitId == key.UnitId).Sum(line => line.Quantity);
                var credited = asked.All(query => query.EnteredQuantity > 0m) && finalised >= asked.Sum(query => query.EnteredQuantity);
                answer[key] = new SalesReturnCreditV1(credited ? nameof(SalesCustomerReturnState.Finalized) : status, credited);
            }

            return answer;
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or ArgumentOutOfRangeException))
        {
            return null;
        }
    }
}
