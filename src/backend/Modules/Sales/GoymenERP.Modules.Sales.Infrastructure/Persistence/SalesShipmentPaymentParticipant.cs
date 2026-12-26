using System.Data;
using System.Data.Common;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// Peşin sevk ödeme kapısı participant (contract: <see cref="ISalesShipmentPaymentParticipantV1"/>). Enlisted on the Logistics
/// shipment transaction; it takes the customer ACCOUNT lock first (account -> order line), reads under it, decides and — for a
/// covered cash shipment — appends one use row in the same transaction, so two vehicles of one customer never spend the same
/// collection. A hold writes nothing. Credit terms take the lock and write nothing (the risk gate decides as today).
/// <para>Not composed: when no <see cref="ISalesCashTermsSourceV1"/> is registered the gate answers NotApplicable (the shipment
/// path is unchanged until the host composes the terms owner), the codebase's "off until composed" pattern. Once composed every
/// unreadable input holds (fail-closed).</para>
/// <para>Known limits (reported): a vehicle's whole value is attributed to the invoices of its first charged shipment for the
/// Finance overdue exclusion; the business date is the UTC date; an order line priced in another unit holds.</para>
/// </summary>
public sealed class SalesShipmentPaymentParticipant : ISalesShipmentPaymentParticipantV1
{
    private const string AcquireStatement =
        "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = N'Exclusive', "
        + "@LockOwner = N'Transaction', @LockTimeout = @timeout; SELECT @result;";

    private readonly SalesDbContext context;
    private readonly SalesStore store;
    private readonly DbConnection connection;
    private readonly DbTransaction transaction;
    private readonly Guid companyId;
    private readonly ISalesCashTermsSourceV1? terms;
    private readonly ISalesCashCoverSourceV1? cover;
    private readonly ISalesCashWeighingCapSourceV1? cap;
    private readonly TimeProvider clock;
    private readonly bool composed;

    private SalesShipmentPaymentParticipant(SalesDbContext context, SalesStore store, DbConnection connection, DbTransaction transaction,
        Guid companyId, ISalesCashTermsSourceV1? terms, ISalesCashCoverSourceV1? cover, ISalesCashWeighingCapSourceV1? cap, TimeProvider clock, bool composed)
    {
        this.context = context;
        this.store = store;
        this.connection = connection;
        this.transaction = transaction;
        this.companyId = companyId;
        this.terms = terms;
        this.cover = cover;
        this.cap = cap;
        this.clock = clock;
        this.composed = composed;
    }

    public static async Task<SalesShipmentPaymentParticipant> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        ISalesCashTermsSourceV1? terms, ISalesCashCoverSourceV1? cover, ISalesCashWeighingCapSourceV1? cap, TimeProvider? clock,
        bool composed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (companyId == Guid.Empty || connection.State != ConnectionState.Open || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new InvalidOperationException("Ödeme kapısı şirket ve sahibin açık işlemini ister.");
        }

        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<SalesDbContext>()
            .UseSqlServer(connection, contextOwnsConnection: false)
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
            .Options;
        var context = new SalesDbContext(options, company);
        try
        {
            await context.Database.UseTransactionAsync(transaction, cancellationToken);
            var effective = clock ?? TimeProvider.System;
            return new SalesShipmentPaymentParticipant(context, new SalesStore(context, company, audit, effective), connection, transaction,
                companyId, terms, cover, cap, effective, composed);
        }
        catch
        {
            await context.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync() => context.DisposeAsync();

    public async Task<SalesShipmentPaymentGateReadV1> StageAsync(SalesShipmentPaymentStageRequestV1 request,
        SalesShipmentPaymentMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (request.CompanyId != companyId || request.ShipmentId == Guid.Empty || request.LoadingInstructionId == Guid.Empty
            || request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty || request.Lines is not { Count: > 0 }
            || request.Lines.All(line => line.InstructionLineId != request.InstructionLineId))
        {
            throw new ArgumentException("Ödeme kapısı isteği bu şirketin bir aracını ve sevk satırını adlandırmalı.", nameof(request));
        }

        await AcquireAccountLockAsync(request.CompanyAccountId, cancellationToken);

        var previous = await context.ShipmentCashUses.AsNoTracking()
            .SingleOrDefaultAsync(row => row.ShipmentId == request.ShipmentId && row.Kind == ShipmentCashUseKinds.Use, cancellationToken);
        if (previous is not null)
        {
            // inceleme: the earlier decision answers only the same vehicle of the same customer account.
            if (previous.PartyId != request.PartyId || previous.CompanyAccountId != request.CompanyAccountId
                || previous.LoadingInstructionId != request.LoadingInstructionId
                // inceleme N3: the same vehicle as decided then — a re-weighed (corrected) or changed vehicle is not a replay.
                || !string.Equals(previous.VehicleHash, VehicleHashOf(request), StringComparison.Ordinal))
            {
                throw new SalesShipmentPaymentConflictException(request.ShipmentId);
            }

            return Answer(request, SalesPaymentTermsV1.Cash, previous.WeighingDebtAmount > 0m
                ? SalesShipmentPaymentResultV1.CoveredWithWeighingDebt : SalesShipmentPaymentResultV1.Covered, null, replayed: true);
        }

        var orderIds = request.Lines.Select(line => line.SalesOrderId).Distinct().Order().ToArray();
        bool converted;
        try
        {
            // SAT-D538: an order converted to cash makes the WHOLE vehicle cash (a mixed vehicle counts wholly as cash), whatever
            // the account's working terms are; read in the shipment's own transaction under the tenant filter. Asked FIRST:
            // a converted order's vehicle is never "not applicable", composed or not.
            converted = await context.DraftCashConversions.AsNoTracking().AnyAsync(conversion => orderIds.Contains(conversion.DraftId), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Hold(request, SalesPaymentTermsV1.Unavailable, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        if (terms is null)
        {
            // Never composed: the shipment path is unchanged — except a converted order, which holds (no silent pass). Composed but
            // the terms owner is missing: hold.
            return composed || converted
                ? Hold(request, converted ? SalesPaymentTermsV1.Cash : SalesPaymentTermsV1.Unavailable, SalesShipmentPaymentHoldReasonV1.SourceUnavailable)
                : Answer(request, SalesPaymentTermsV1.Credit, SalesShipmentPaymentResultV1.NotApplicable, null, false);
        }

        if (converted && !composed)
        {
            // A converted order needs the composed cash gate (cover, cap, ledger); without it the vehicle holds.
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        SalesPaymentTermsV1 applied;
        try
        {
            applied = converted
                ? SalesPaymentTermsV1.Cash
                : await terms.ReadAsync(companyId, request.PartyId, request.CompanyAccountId, orderIds, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            applied = SalesPaymentTermsV1.Unavailable;
        }

        switch (applied)
        {
            case SalesPaymentTermsV1.Credit:
                return Answer(request, applied, SalesShipmentPaymentResultV1.NotApplicable, null, false);
            case SalesPaymentTermsV1.NotSelected:
                return Hold(request, applied, SalesShipmentPaymentHoldReasonV1.TermsNotSelected);
            case SalesPaymentTermsV1.Cash:
                break;
            default:
                return Hold(request, SalesPaymentTermsV1.Unavailable, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        return await StageCashAsync(request, metadata, orderIds, cancellationToken);
    }

    private async Task<SalesShipmentPaymentGateReadV1> StageCashAsync(SalesShipmentPaymentStageRequestV1 request,
        SalesShipmentPaymentMetadataV1 metadata, IReadOnlyList<Guid> orderIds, CancellationToken cancellationToken)
    {
        // The vehicle's value: every line at shipped (this and earlier definite shipments), else loaded (weighed), else planned;
        // and the planned value alone. Both from the orders' APPROVED prices and taxes through the one totals calculator.
        var orders = new Dictionary<Guid, SalesOrderDraft>();
        foreach (var orderId in orderIds)
        {
            if (await store.FindDraftAsync(orderId, cancellationToken) is not { } order || order.CompanyId != companyId
                || order.Header.PartyId != request.PartyId || order.Header.CompanyAccountId != request.CompanyAccountId)
            {
                return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
            }

            orders[orderId] = order;
        }

        var currencies = orders.Values.Select(order => order.Header.CurrencyId).Distinct().ToArray();
        if (currencies.Length != 1)
        {
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        var currencyId = currencies[0];
        var charged = new Dictionary<Guid, Dictionary<Guid, decimal>>();
        var planned = new Dictionary<Guid, Dictionary<Guid, decimal>>();
        var own = new Dictionary<Guid, decimal>();
        SalesShipmentPaymentGateLineV1? shipmentLine = null;
        foreach (var line in request.Lines)
        {
            var orderLine = orders[line.SalesOrderId].Lines.SingleOrDefault(item => item.Id == line.SalesOrderLineId);
            if (orderLine is null || orderLine.OrderUnit.UnitId != line.UnitId
                || !Quantity(line.PlannedQuantity, out var plannedQuantity)
                || !OptionalQuantity(line.LoadedQuantity, out var loaded) || !OptionalQuantity(line.ShippedQuantity, out var shipped))
            {
                return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
            }

            Add(planned, line.SalesOrderId, line.SalesOrderLineId, plannedQuantity);
            Add(charged, line.SalesOrderId, line.SalesOrderLineId, shipped ?? loaded ?? plannedQuantity);
            if (line.InstructionLineId == request.InstructionLineId)
            {
                shipmentLine = line;
            }
        }

        if (!Quantity(request.ShipmentQuantity, out var shipmentQuantity))
        {
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        own[shipmentLine!.SalesOrderLineId] = shipmentQuantity;
        var vehicleValue = Value(orders, charged);
        var plannedValue = Value(orders, planned);
        var shipmentValue = Value(orders, new() { [shipmentLine.SalesOrderId] = own });
        if (vehicleValue is null || plannedValue is null || shipmentValue is null)
        {
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        // What the account and this vehicle already hold (active uses less releases).
        var accountRows = await context.ShipmentCashUses.AsNoTracking()
            .Where(row => row.CompanyAccountId == request.CompanyAccountId).ToListAsync(cancellationToken);
        if (accountRows.Any(row => row.CurrencyId != currencyId))
        {
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        static decimal Held(IEnumerable<ShipmentCashUseRow> rows) => SalesShipmentCashUseLedger.Held(rows);
        var vehicleHeld = Held(accountRows.Where(row => row.LoadingInstructionId == request.LoadingInstructionId));
        var debtBefore = accountRows.Where(row => row.Kind == ShipmentCashUseKinds.Use).Sum(row => row.WeighingDebtAmount);

        // Finance: realized collections, overdue debt with this customer's cash-use invoices excluded up to their use, and each
        // such invoice's allocated collection (that part of the use is closed — never deducted twice).
        var invoiceUses = await SalesShipmentCashUseLedger.InvoicesAsync(context, accountRows, cancellationToken);
        SalesCashCoverV1? finance;
        try
        {
            // SAT-D10: the business day is the Europe/Istanbul calendar day (00.30 TSİ is already the next day); never UTC.
            var asOf = GoymenERP.Modules.Sales.Domain.SalesBusinessDay.DateOf(clock.GetUtcNow());
            finance = cover is null ? null : await cover.ReadAsync(new SalesCashCoverRequestV1(companyId, request.PartyId,
                request.CompanyAccountId, currencyId, asOf, invoiceUses), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            finance = null;
        }

        if (finance is null || finance.CashUseInvoices.Count != invoiceUses.Count)
        {
            return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
        }

        var closed = SalesShipmentCashUseLedger.Closed(invoiceUses, finance.CashUseInvoices);
        var activeUses = Held(accountRows) - closed;
        // S10 inceleme (FNS-D270): a customer refund request reserves its money at request; no vehicle may use it.
        var usable = finance.CollectedAvailable - finance.OverdueDebt - activeUses - finance.ReservedRefunds;
        var openDebt = debtBefore > 0m && usable < 0m;

        var delta = vehicleValue.Amount - vehicleHeld;
        decimal covered;
        decimal debt;
        if (vehicleHeld == 0m)
        {
            // The vehicle's first definite line: the PLANNED value must be fully covered.
            if (usable < plannedValue.Amount)
            {
                // SAT-D549: the amount still missing, shown where it can be computed (never under an open difference larger
                // than the collection: what is "missing" then is the difference's own approval, not a number).
                var held = Hold(request, SalesPaymentTermsV1.Cash, openDebt ? SalesShipmentPaymentHoldReasonV1.OpenWeighingDifference
                    : !finance.HasFinanceActivity ? SalesShipmentPaymentHoldReasonV1.NoCollection
                    : finance.PendingCash > 0m ? SalesShipmentPaymentHoldReasonV1.CashReceiptPendingApproval
                    : SalesShipmentPaymentHoldReasonV1.CashNotCovered);
                return openDebt ? held : held with
                {
                    // What a collection must still add: overdue debt already lowered "usable", so it is counted once. Shown at the
                    // money scale, rounded UP (never down to zero); the decision above used the exact value.
                    ShortfallAmount = ShortfallText(plannedValue.Amount - usable, orders.Values.Max(order => order.Money.Scale)),
                    ShortfallCurrencyId = currencyId,
                };
            }
        }

        if (delta <= 0m)
        {
            (covered, debt) = (0m, 0m);
        }
        else
        {
            covered = Math.Min(Math.Max(usable, 0m), delta);
            debt = delta - covered;
        }

        if (debt > 0m)
        {
            // A weighing difference becomes debt only below the Settings cap (the vehicle's total difference) and only when no
            // earlier difference of this customer is open. The approval band is the over-delivery gate's, read after this.
            if (openDebt || debtBefore > 0m && usable <= 0m)
            {
                return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.OpenWeighingDifference);
            }

            SalesRiskAmount? limit;
            try
            {
                limit = cap is null ? null : await cap.ReadAsync(companyId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                limit = null;
            }

            var difference = vehicleValue.Amount - plannedValue.Amount;
            if (limit is null || limit.CurrencyId != currencyId)
            {
                return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.SourceUnavailable);
            }

            if (difference > limit.Amount)
            {
                return Hold(request, SalesPaymentTermsV1.Cash, SalesShipmentPaymentHoldReasonV1.WeighingDifferenceOverLimit);
            }
        }

        context.ShipmentCashUses.Add(new ShipmentCashUseRow
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ShipmentId = request.ShipmentId, Kind = ShipmentCashUseKinds.Use,
            LoadingInstructionId = request.LoadingInstructionId, PartyId = request.PartyId, CompanyAccountId = request.CompanyAccountId,
            CurrencyId = currencyId, CoveredAmount = covered, WeighingDebtAmount = debt, ShipmentValueAmount = shipmentValue.Amount,
            RecordedAtUtc = clock.GetUtcNow(), RecordedBy = metadata.ActorId, PermissionCode = metadata.PermissionCode,
            CorrelationId = metadata.CorrelationId, IdempotencyKey = metadata.IdempotencyKey, VehicleHash = VehicleHashOf(request),
        });
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 } duplicate
            // inceleme-b: only the shipment's own unique key is this conflict; any other unique key stays the failure it is.
            && duplicate.Message.Contains("UX_ShipmentCashUses_Shipment", StringComparison.Ordinal))
        {
            // inceleme: a concurrent use of the same shipment won the unique key (another account's lock did not serialize it): the
            // typed conflict, never a 500; nothing of this attempt stays tracked.
            context.ChangeTracker.Clear();
            throw new SalesShipmentPaymentConflictException(request.ShipmentId);
        }

        return Answer(request, SalesPaymentTermsV1.Cash, debt > 0m ? SalesShipmentPaymentResultV1.CoveredWithWeighingDebt
            : SalesShipmentPaymentResultV1.Covered, null, false);
    }

    /// <summary>
    /// inceleme N3 / P2-1: the request a use answers, as one SHA-256 (lower-case hex). The vehicle is the loading instruction; the
    /// shipment (<c>ShipmentId</c>) is ONE definite line of it, so the definite line, its quantity and its kilograms are in, beside the
    /// customer, the account and, per line in instruction-line order, the order line, unit, planned and loaded quantity and loaded
    /// kilograms. The other lines' shipped figures are not (they move as the vehicle's other lines ship). Decimals are normalized
    /// (12000.000 = 12000).
    /// </summary>
    internal static string VehicleHashOf(SalesShipmentPaymentStageRequestV1 request)
    {
        var text = new System.Text.StringBuilder()
            .Append("v2|").Append(request.LoadingInstructionId.ToString("N")).Append('|').Append(request.PartyId.ToString("N"))
            .Append('|').Append(request.CompanyAccountId.ToString("N")).Append("|S:").Append(request.InstructionLineId.ToString("N"))
            .Append(',').Append(Normal(request.ShipmentQuantity)).Append(',').Append(Normal(request.ShipmentKg));
        foreach (var line in request.Lines.OrderBy(line => line.InstructionLineId))
        {
            text.Append("|L:").Append(line.InstructionLineId.ToString("N")).Append(',').Append(line.SalesOrderId.ToString("N"))
                .Append(',').Append(line.SalesOrderLineId.ToString("N")).Append(',').Append(line.UnitId.ToString("N"))
                .Append(',').Append(Normal(line.PlannedQuantity)).Append(',').Append(Normal(line.LoadedQuantity)).Append(',')
                .Append(Normal(line.LoadedKg));
        }

        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())));

        // An unparseable text stays as written (it can only make the hash differ, never equal another value).
        static string Normal(string? value) =>
            value is null ? "-"
            // inceleme-a: the business rule's own strict parser (the one the quantities are read with), never a looser one.
            : SalesLinePriceCalculator.TryParseExact(value, out var parsed)
                ? (parsed / 1.0000000000000000000000000000m).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "?" + value;
    }

    public async Task<SalesShipmentPaymentReverseV1> ReverseAsync(SalesShipmentPaymentReverseRequestV1 request,
        SalesShipmentPaymentMetadataV1 metadata, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(metadata);
        if (request.CompanyId != companyId || request.ShipmentId == Guid.Empty)
        {
            throw new ArgumentException("İptal isteği bu şirketin bir sevkini adlandırmalı.", nameof(request));
        }

        var use = await context.ShipmentCashUses.AsNoTracking()
            .SingleOrDefaultAsync(row => row.ShipmentId == request.ShipmentId && row.Kind == ShipmentCashUseKinds.Use, cancellationToken);
        if (use is null)
        {
            return new SalesShipmentPaymentReverseV1(request.ShipmentId, false, false, SalesShipmentPaymentGateContractV1.Version);
        }

        await AcquireAccountLockAsync(use.CompanyAccountId, cancellationToken);
        if (await context.ShipmentCashUses.AsNoTracking()
                .AnyAsync(row => row.ShipmentId == request.ShipmentId && row.Kind == ShipmentCashUseKinds.Reversal, cancellationToken))
        {
            return new SalesShipmentPaymentReverseV1(request.ShipmentId, true, true, SalesShipmentPaymentGateContractV1.Version);
        }

        // Releases the cancelled shipment's own value, never more than its vehicle still holds.
        var vehicle = await context.ShipmentCashUses.AsNoTracking()
            .Where(row => row.LoadingInstructionId == use.LoadingInstructionId).ToListAsync(cancellationToken);
        var held = vehicle.Sum(row => row.Kind == ShipmentCashUseKinds.Use ? row.CoveredAmount + row.WeighingDebtAmount : -row.ReleasedAmount);
        context.ShipmentCashUses.Add(new ShipmentCashUseRow
        {
            Id = Guid.NewGuid(), CompanyId = companyId, ShipmentId = request.ShipmentId, Kind = ShipmentCashUseKinds.Reversal,
            LoadingInstructionId = use.LoadingInstructionId, PartyId = use.PartyId, CompanyAccountId = use.CompanyAccountId,
            CurrencyId = use.CurrencyId, ShipmentValueAmount = use.ShipmentValueAmount,
            ReleasedAmount = Math.Max(0m, Math.Min(use.ShipmentValueAmount, held)), ReversesId = use.Id,
            RecordedAtUtc = clock.GetUtcNow(), RecordedBy = metadata.ActorId, PermissionCode = metadata.PermissionCode,
            CorrelationId = metadata.CorrelationId, IdempotencyKey = metadata.IdempotencyKey,
        });
        await context.SaveChangesAsync(cancellationToken);
        return new SalesShipmentPaymentReverseV1(request.ShipmentId, true, false, SalesShipmentPaymentGateContractV1.Version);
    }

    private async Task AcquireAccountLockAsync(Guid companyAccountId, CancellationToken cancellationToken)
    {
        var resource = SalesShipmentPaymentGateContractV1.AccountLockResource(companyId, companyAccountId);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandType = CommandType.Text;
        command.CommandText = AcquireStatement;
        command.CommandTimeout = (int)Math.Ceiling((SalesOrderLineSerializationLockContractV1.LockTimeout + TimeSpan.FromSeconds(5)).TotalSeconds);
        var name = command.CreateParameter();
        name.ParameterName = "@resource";
        name.DbType = DbType.String;
        name.Size = resource.Length;
        name.Value = resource;
        command.Parameters.Add(name);
        var timeout = command.CreateParameter();
        timeout.ParameterName = "@timeout";
        timeout.DbType = DbType.Int32;
        timeout.Value = (int)SalesOrderLineSerializationLockContractV1.LockTimeout.TotalMilliseconds;
        command.Parameters.Add(timeout);
        if (await command.ExecuteScalarAsync(cancellationToken) is not int result)
        {
            throw new InvalidOperationException("Müşteri hesabı kilidi cevabı okunamadı.");
        }

        if (result < 0)
        {
            // The same busy answer as the order line lock (409, retryable); the account id stands in the line slot.
            throw new SalesOrderLineBusyException(companyAccountId, result);
        }
    }

    private static SalesRiskAmount? Value(IReadOnlyDictionary<Guid, SalesOrderDraft> orders,
        Dictionary<Guid, Dictionary<Guid, decimal>> quantities)
    {
        var total = 0m;
        Guid? currency = null;
        foreach (var (orderId, lines) in quantities)
        {
            if (SalesDraftService.CashShipmentPayable(orders[orderId], lines) is not { } amount)
            {
                return null;
            }

            currency ??= amount.CurrencyId;
            if (currency != amount.CurrencyId)
            {
                return null;
            }

            total += amount.Amount;
        }

        return currency is { } id ? new SalesRiskAmount(id, total) : null;
    }

    /// <summary>A positive shortfall at <paramref name="scale"/> decimals, rounded up (0.001 at scale 2 is "0.01", never "0.00").</summary>
    public static string ShortfallText(decimal shortfall, int scale)
    {
        var factor = 1m;
        for (var i = 0; i < scale; i++)
        {
            factor *= 10m;
        }

        var rounded = Math.Ceiling(shortfall * factor) / factor;
        return rounded.ToString("F" + scale.ToString(System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void Add(Dictionary<Guid, Dictionary<Guid, decimal>> target, Guid orderId, Guid lineId, decimal quantity)
    {
        if (!target.TryGetValue(orderId, out var lines))
        {
            target[orderId] = lines = [];
        }

        lines[lineId] = lines.GetValueOrDefault(lineId) + quantity;
    }

    private static bool Quantity(string? text, out decimal value)
    {
        value = 0m;
        return text is not null && SalesLinePriceCalculator.TryParseExact(text, out value) && value >= 0m;
    }

    private static bool OptionalQuantity(string? text, out decimal? value)
    {
        value = null;
        if (text is null)
        {
            return true;
        }

        if (!Quantity(text, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static SalesShipmentPaymentGateReadV1 Hold(SalesShipmentPaymentStageRequestV1 request, SalesPaymentTermsV1 terms,
        SalesShipmentPaymentHoldReasonV1 reason) => Answer(request, terms, SalesShipmentPaymentResultV1.Hold, reason, false);

    private static SalesShipmentPaymentGateReadV1 Answer(SalesShipmentPaymentStageRequestV1 request, SalesPaymentTermsV1 terms,
        SalesShipmentPaymentResultV1 result, SalesShipmentPaymentHoldReasonV1? reason, bool replayed) =>
        new(request.LoadingInstructionId, request.ShipmentId, terms, result, reason, terms == SalesPaymentTermsV1.Credit, replayed,
            SalesShipmentPaymentGateContractV1.Version);
}

/// <summary>The DI factory: the optional sources come from the host; an absent terms source leaves the gate uncomposed.</summary>
public sealed class SalesShipmentPaymentParticipantFactory(IServiceProvider services) : ISalesShipmentPaymentParticipantFactoryV1
{
    public async Task<ISalesShipmentPaymentParticipantV1> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
        CancellationToken cancellationToken = default) =>
        await SalesShipmentPaymentParticipant.EnlistAsync(connection, transaction, companyId,
            Optional<ISalesCashTermsSourceV1>(), Optional<ISalesCashCoverSourceV1>(), Optional<ISalesCashWeighingCapSourceV1>(),
            services.GetService<TimeProvider>(), services.GetService<SalesCashShipmentGateCompositionV1>() is not null, cancellationToken);

    // An owner that is registered but cannot be built is treated as missing: once composed, missing holds.
    private T? Optional<T>() where T : class
    {
        try
        {
            return services.GetService<T>();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
