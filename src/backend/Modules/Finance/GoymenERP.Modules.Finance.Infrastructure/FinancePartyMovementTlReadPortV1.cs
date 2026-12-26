using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>AG-078 (c): the TL equivalent of a published party movement, read from the event's own money.</summary>
internal sealed class FinancePartyMovementTlReadPortV1(FinanceDbContext database, IFinancePermissionPort permissions)
    : IFinancePartyMovementTlReadPortV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal)
    {
        FinancePartyMovementEventsV1.PartyReceiptRecorded, FinancePartyMovementEventsV1.PartyReceiptReversed,
        FinancePartyMovementEventsV1.PartyPaymentRecorded, FinancePartyMovementEventsV1.PartyPaymentReversed,
        FinancePartyMovementEventsV1.CustomerInstrumentMoved, FinancePartyMovementEventsV1.GivenInstrumentMoved,
        FinancePartyMovementEventsV1.PartyOffsetApproved, FinancePartyMovementEventsV1.PartyOffsetReversalApproved,
    };

    public async Task<FinancePartyMovementTlReadResultV1> ReadAsync(FinanceContext context,
        FinancePartyMovementTlRequestV1 request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        if (context.CompanyId == Guid.Empty || request.SourceId == Guid.Empty || !Types.Contains(request.EventType)
            || !long.TryParse(request.SourceVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
            || version < 1)
            return new(FinancePartyMovementTlReadOutcomeV1.NotFound, null);
        if (await Allowed(context, request, cancellationToken) is { } refusal) return refusal;
        var payload = await database.OutboxMessages.AsNoTracking()
            .Where(row => row.CompanyId == context.CompanyId && row.EventType == request.EventType
                && row.AggregateId == request.SourceId && row.AggregateVersion == version)
            .Select(row => row.PayloadJson).SingleOrDefaultAsync(cancellationToken);
        if (await Allowed(context, request, cancellationToken) is { } after) return after;
        if (payload is null) return new(FinancePartyMovementTlReadOutcomeV1.NotFound, null);
        var fact = JsonSerializer.Deserialize<FinancePartyMovementEventV1>(payload, Json);
        if (fact is null || fact.CompanyId != context.CompanyId || fact.SourceId != request.SourceId)
            return new(FinancePartyMovementTlReadOutcomeV1.Unavailable, null);
        return new(FinancePartyMovementTlReadOutcomeV1.Found,
            FinancePartyMovementOutboxV1.Tl(fact.Money.CurrencyId, fact.Money.Amount));
    }

    private async Task<FinancePartyMovementTlReadResultV1?> Allowed(FinanceContext context,
        FinancePartyMovementTlRequestV1 request, CancellationToken cancellationToken)
    {
        var action = request.EventType switch
        {
            FinancePartyMovementEventsV1.CustomerInstrumentMoved => FinanceAction.ReadCustomerInstrumentAmount,
            FinancePartyMovementEventsV1.GivenInstrumentMoved => FinanceAction.ReadGivenInstrumentAmount,
            // An offset has no read of its own; its amount is a party ledger amount.
            FinancePartyMovementEventsV1.PartyOffsetApproved or FinancePartyMovementEventsV1.PartyOffsetReversalApproved
                => FinanceAction.ReadPartyLedgerAmount,
            _ when request.EventType.StartsWith("finance.party-receipt.", StringComparison.Ordinal) => FinanceAction.ReadAmount,
            _ => FinanceAction.ReadManualBankPayments,
        };
        return await permissions.CheckAsync(context, action, request.SourceId, cancellationToken) switch
        {
            PermissionDecision.Allowed => null,
            PermissionDecision.Denied => new(FinancePartyMovementTlReadOutcomeV1.Denied, null),
            _ => new(FinancePartyMovementTlReadOutcomeV1.Unavailable, null),
        };
    }
}
