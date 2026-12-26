using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Stock events without a voucher rule are kept and wait (SENTETIK facts).</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Stock_events_without_a_voucher_rule_are_kept_once_and_make_no_voucher()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        await OpenVoucherPeriod(run);
        var movement = Guid.NewGuid();
        var recorder = Guid.NewGuid();
        var day = Request(CompanyA).DocumentDate;
        var entry = Event(AccountingWeighingDifferenceEventsV1.Valued, "1200");
        var back = Event(AccountingWeighingDifferenceEventsV1.Reversed, "1200");

        // The taking back may arrive first; each is kept once however often it is delivered.
        await Deliver(back); await Deliver(entry); await Deliver(entry);
        await Deliver(SendBack(AccountingStockEventHoldInboxV1.SentBack, null)); await Deliver(SendBack(AccountingStockEventHoldInboxV1.SendingCancelled, movement));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE CompanyId=@c AND InvoiceId=@m AND FinalizedVersion=1 "
            + "AND Status=1 AND VoucherDraftId IS NULL AND AttemptCount=1 AND ReasonCode='weighing_difference_rule_pending' AND SourceActorId=@r", ("@c", CompanyA), ("@m", movement), ("@r", recorder)));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.stock-event.waiting.v1'"));
        Assert.Equal("stock_event_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            Deliver(entry with { PayloadJson = Body(entry.EventId, entry.EventType, "1201") }))).Code);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT (SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts) + (SELECT COUNT(*) FROM accounting.Journals)"));

        // It is listed as waiting for its own company only, is offered to nobody and is counted in its period.
        var period = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE CompanyId=@c AND StartsOn<=@d AND EndsOn>=@d", ("@c", CompanyA), ("@d", day.ToString("yyyyMMdd")));
        await using var scope = Scope(CompanyA);
        Assert.Equal(["return-send-back", "return-send-back-cancellation", "weighing-difference", "weighing-difference-reversal"], (await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>()
            .ListWithoutRuleAsync()).Select(x => x.DocumentKind).Order(StringComparer.Ordinal));
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IAccountingWaitingSourceDocumentReadV1>().ListAsync());
        var waits = (await scope.ServiceProvider.GetRequiredService<IAccountingPeriodWaitsStoreV1>().ReadAsync(period))!;
        Assert.Equal((4, 0), (waits.DocumentsWithoutVoucher, waits.DocumentsWithoutDay));
        await using var other = Scope(CompanyB);
        Assert.Empty(await other.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListWithoutRuleAsync());

        // 200 older weighing differences do not push the invoice that arrives after them out of the waiting list.
        await run.ExecuteAsync("""
            INSERT INTO accounting.SourceDocumentAdmissions (CompanyId, SourceDocumentId, DocumentKind, InvoiceId, FinalizedVersion, IdempotencyKeyHash, RequestHash,
                SourceActorId, Status, ReasonCode, AttemptCount, FirstAttemptedAtUtc, LastAttemptedAtUtc, CorrelationId, Version, CreatedAtUtc, UpdatedAtUtc, RequestJson)
            SELECT TOP (200) a.CompanyId, NEWID(), a.DocumentKind, NEWID(), a.FinalizedVersion, CONVERT(varchar(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), NEWID())), 2),
                a.RequestHash, a.SourceActorId, a.Status, a.ReasonCode, 1, DATEADD(day, -1, a.FirstAttemptedAtUtc), DATEADD(day, -1, a.LastAttemptedAtUtc), a.CorrelationId, 1,
                a.CreatedAtUtc, a.UpdatedAtUtc, a.RequestJson
            FROM accounting.SourceDocumentAdmissions a CROSS JOIN sys.all_objects WHERE a.DocumentKind = 'weighing-difference';
            INSERT INTO accounting.SourceDocumentAdmissions (CompanyId, SourceDocumentId, DocumentKind, InvoiceId, FinalizedVersion, IdempotencyKeyHash, RequestHash,
                SourceActorId, Status, ReasonCode, AttemptCount, FirstAttemptedAtUtc, LastAttemptedAtUtc, CorrelationId, Version, CreatedAtUtc, UpdatedAtUtc, RequestJson)
            SELECT CompanyId, NEWID(), 'purchase-invoice', NEWID(), 1, CONVERT(varchar(64), HASHBYTES('SHA2_256', 'SENTETIK-fatura'), 2), RequestHash, SourceActorId, 1,
                'mapping_pending', 1, DATEADD(day, 1, FirstAttemptedAtUtc), DATEADD(day, 1, LastAttemptedAtUtc), CorrelationId, 1, CreatedAtUtc, UpdatedAtUtc, RequestJson
            FROM accounting.SourceDocumentAdmissions WHERE DocumentKind = 'return-send-back';
            """);
        await using var full = Scope(CompanyA);
        var store = full.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>();
        Assert.Equal("purchase-invoice", Assert.Single(await store.ListWaitingAsync()).DocumentKind);
        Assert.Equal(AccountingSourceVoucherListV1.MaximumWaiting + 1, (await store.ListWithoutRuleAsync()).Count);

        AsyncServiceScope Scope(Guid company)
        {
            var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            return services;
        }

        async Task Deliver(WorkInboxEventV1 envelope)
        {
            await using var services = Scope(CompanyA);
            await services.ServiceProvider.GetRequiredService<AccountingStockEventHoldInboxConsumerV1>().HandleAsync(envelope, CancellationToken.None);
        }

        WorkInboxEventV1 Event(string type, string amount)
        {
            var id = Guid.NewGuid();
            return new(AccountingWeighingDifferenceEventsV1.SourceName, id, CompanyA, type, 1, Body(id, type, amount), DateTimeOffset.UtcNow, "SENTETIK-kantar", null);
        }

        WorkInboxEventV1 SendBack(string type, Guid? cancelled) => new(AccountingWeighingDifferenceEventsV1.SourceName, Guid.NewGuid(), CompanyA, type, 1, $$"""
            {"companyId":"{{CompanyA:D}}","sendBackId":"{{recorder:D}}","customerReturnId":"{{movement:D}}","sourceShipmentId":"{{movement:D}}",
             "inventoryMovementId":"{{recorder:D}}","returnMovementId":"{{movement:D}}","cancelledMovementId":{{(cancelled is { } id ? $"\"{id:D}\"" : "null")}},
             "quantityKg":"40","tlUnitCostPerKg":null,"tlAmount":null,"occurredAtUtc":"{{day:yyyy-MM-dd}}T09:00:00+00:00","correlationId":"SENTETIK"}
            """, DateTimeOffset.UtcNow, "SENTETIK-iade", null);

        // 40 kg at 30 TL; the amounts are only kept, never posted.
        string Body(Guid id, string type, string amount) => $$"""
            {"eventId":"{{id:D}}","companyId":"{{CompanyA:D}}","entryMovementId":"{{movement:D}}","entryMovementLineNumber":1,"entryVersion":1,
             "shipmentId":"{{movement:D}}","quantityKg":"40","currencyId":"{{SettingsCurrencyIdentitiesV1.TurkishLira:D}}",
             "amountRatio":{"numerator":"{{amount}}","denominator":"1"},
            """ + (type == AccountingWeighingDifferenceEventsV1.Valued ? $$"""
             "productId":"{{movement:D}}","labelId":"{{movement:D}}","unitCostRatio":{"numerator":"{{(amount == "1200" ? "30" : "1201")}}","denominator":"{{(amount == "1200" ? "1" : "40")}}"},
             "saleDate":"{{day:yyyy-MM-dd}}","recordedBy":"{{recorder:D}}"}
            """ : $$"""
             "originalEventId":"{{Guid.NewGuid():D}}","reversalMovementId":"{{Guid.NewGuid():D}}","reversedOn":"{{day:yyyy-MM-dd}}","reversedBy":"{{recorder:D}}"}
            """);
    }
}
