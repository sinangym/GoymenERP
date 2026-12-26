using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S9b: synthetic Finance virman/exchange rejection events serialised from the real Finance contract records with the Finance
/// outbox's own options (web defaults), so the Accounting reader sees the shape Finance publishes.
/// </summary>
internal static class FinanceTransferRejectionEventsV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid Try = Guid.Parse("7a000000-0000-4000-8000-000000000001");
    private static readonly Guid Usd = Guid.Parse("7a000000-0000-4000-8000-000000000002");

    public static CashTransferView Transfer(Guid companyId, Guid transferId, Guid recorder, Guid rejecter, DateOnly rejectionDay,
        bool exchange, string status = "Rejected", string reason = "SENTETIK yanlış hesap")
    {
        var preparation = new CashTransferPreparation(exchange ? CashTransferKind.CurrencyExchange : CashTransferKind.SameCurrency,
            CashTransferAccountKind.Cash, Guid.NewGuid(), new MoneyText("100.00", exchange ? Usd : Try), new ProfileReference("SENTETIK", "1"),
            CashTransferAccountKind.Bank, Guid.NewGuid(), new MoneyText(exchange ? "3500.00" : "100.00", Try),
            new ProfileReference("SENTETIK", "1"), null, rejectionDay.AddDays(-3), null, null, null);
        var approval = new CashTransferApprovalView(Enum.Parse<CashTransferApprovalStatusV1>(status), rejecter.ToString("D"),
            new DateTimeOffset(rejectionDay.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero), reason, rejectionDay);
        return new CashTransferView(transferId, companyId, preparation, recorder.ToString("D"),
            new DateTimeOffset(rejectionDay.AddDays(-3).ToDateTime(new TimeOnly(8, 0)), TimeSpan.Zero), true, "1", Approval: approval);
    }

    public static CashExchangeBookValueViewV1 BookValue(Guid companyId, Guid bookValueId, Guid transferId,
        CashExchangeBookValueStatusV1 status = CashExchangeBookValueStatusV1.Approved) =>
        new(bookValueId, companyId, transferId, "1", new string('a', 64), "3400.00",
            new CashExchangeBookValueEvidenceV1(Guid.NewGuid(), 1, new string('b', 64)), "SENTETIK defter değeri",
            Guid.NewGuid().ToString("D"), DateTimeOffset.Parse("2026-09-18T08:00:00Z"), status, "2", Guid.NewGuid().ToString("D"),
            DateTimeOffset.Parse("2026-09-18T09:00:00Z"), null);

    public static WorkInboxEventV1 Virman(Guid eventId, CashTransferView source) => Envelope(eventId, source.CompanyId,
        AccountingFinanceRejectionReversalInboxV1.CashTransferRejectionReversed,
        JsonSerializer.Serialize(new FinanceCashTransferRejectionReversedV1(eventId, source), Json));

    public static WorkInboxEventV1 Exchange(Guid eventId, CashTransferView source, CashExchangeBookValueViewV1? bookValue) =>
        Envelope(eventId, source.CompanyId, AccountingFinanceRejectionReversalInboxV1.CashExchangeRejectionReversed,
            JsonSerializer.Serialize(new FinanceCashExchangeRejectionReversedV1(eventId, source, bookValue), Json));

    public static WorkInboxEventV1 Envelope(Guid eventId, Guid companyId, string eventType, string json) => new(
        AccountingFinanceRejectionReversalInboxV1.SourceName, eventId, companyId, eventType, 1, json,
        DateTimeOffset.Parse("2026-09-20T09:00:00Z"), "corr-SENTETIK", null);
}
