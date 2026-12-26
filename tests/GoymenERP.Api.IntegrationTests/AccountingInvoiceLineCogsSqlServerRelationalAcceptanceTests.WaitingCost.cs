using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The real host, dispatcher, Sales outbox and SQL; only the cost reader is synthetic. Inventory does not publish the completion event
    /// yet, so that event alone is handed to the host's own registered consumer.
    /// </summary>
    [SqlServerFact]
    public async Task A_sale_without_a_stock_cost_waits_visibly_while_the_two_sales_behind_it_are_processed_and_its_completed_cost_makes_one_journal()
    {
        var costs = new WaitingCosts();
        await using var run = await Run.Start(services =>
        {
            services.RemoveAll<IAccountingInventoryCostSourceReaderV1>();
            services.AddSingleton<IAccountingInventoryCostSourceReaderV1>(costs);
        });
        var period = await run.Period();
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(Company);
            await scope.ServiceProvider.GetRequiredService<SalesDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<WorkDbContext>().Database.MigrateAsync();
        }

        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        var facts = run.Source.Facts;
        costs.Unknown.Add(facts.ShipmentId);
        await PublishSale(run, 1, SalePayload(facts));
        foreach (var sequence in new[] { 2, 3 }) await PublishSale(run, sequence, SalePayload(OtherSale(facts)));
        var backoff = TimeSpan.FromMilliseconds(1);
        var dispatcher = new WorkOutboxDispatcher(run.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new WorkOutboxDispatcherOptions
            {
                Enabled = false, BatchSize = 10, MaxAttempts = 2, InitialBackoff = backoff, MaxBackoff = backoff, PollInterval = backoff,
            }), TimeProvider.System, NullLogger<WorkOutboxDispatcher>.Instance);

        var round = await dispatcher.RunOnceAsync(default);

        Assert.Equal((0, 0), (round.Retrying, round.Poisoned));
        Assert.Equal(3, await run.Scalar("SELECT COUNT(*) FROM work.OutboxDeliveries WHERE ConsumerName = N'accounting.inventory-cost-proposals' AND Status = 1"));
        Assert.Equal(2, await run.Count("accounting.InventoryCostSources"));
        var held = Assert.Single(await WaitingCostRows(run));
        Assert.Equal((facts.InvoiceId, facts.FinalizedVersion, AccountingWaitingInventoryCostV1.CostUnavailable, 1L),
            (held.InvoiceId, held.FinalizedVersion, held.ReasonCode, (long)held.AttemptCount));

        // Another shipment's completion and the same one of a sale still without a cost change nothing but the attempt facts.
        await Complete(run, Guid.NewGuid());
        Assert.Equal(1, Assert.Single(await WaitingCostRows(run)).AttemptCount);
        await Complete(run, facts.ShipmentId);
        Assert.Equal(2, Assert.Single(await WaitingCostRows(run)).AttemptCount);
        Assert.Equal(2, await run.Count("accounting.InventoryCostSources"));

        costs.Unknown.Clear();
        await Complete(run, facts.ShipmentId);
        await Complete(run, facts.ShipmentId);
        await run.Execute("DELETE FROM work.OutboxSourceCursors; DELETE FROM work.OutboxDeliveries");
        var replay = await dispatcher.RunOnceAsync(default);

        Assert.Equal((0, 0), (replay.Retrying, replay.Poisoned));
        Assert.Empty(await WaitingCostRows(run));
        Assert.Equal(3, await run.Count("accounting.InventoryCostSources"));
        await using (var scope = run.Open())
        {
            var store = Costs(scope, costs);
            var proposal = Assert.Single(await store.ListAsync(AccountingInventoryCostKindV1.SalesInvoicedShipment), x => x.InvoiceId == facts.InvoiceId);
            await store.PrepareAsync(proposal.ProposalId, proposal.Kind, CostPreparation(period), Maker, Fence, Metadata(Maker));
            Assert.Equal("Posted", (await store.ApproveAsync(proposal.ProposalId, proposal.Kind, 2, Checker, Fence, Metadata(Checker))).Status);
        }

        Assert.Equal(1, await run.Count("accounting.Journals"));
    }

    [SqlServerFact]
    public async Task A_cost_completed_while_the_sale_was_being_held_is_not_missed_and_a_person_can_offer_a_held_sale_again()
    {
        await using var run = await Run.Start();
        var facts = run.Source.Facts;
        var other = OtherSale(facts);
        var costs = new WaitingCosts { UnknownOnFirstRead = facts.ShipmentId };
        costs.Unknown.Add(other.ShipmentId);
        await using var scope = run.Open();
        var store = Costs(scope, costs);

        await store.AcceptAsync(SaleEvent(facts));
        Assert.Equal(2, costs.Reads);
        Assert.Equal(1, await run.Count("accounting.InventoryCostSources"));

        await store.AcceptAsync(SaleEvent(other));
        var id = AccountingWaitingInventoryCostV1.DocumentId(other.InvoiceId, other.FinalizedVersion);
        Assert.Equal(new(false, AccountingWaitingInventoryCostV1.CostUnavailable), await store.OfferAsync(id));
        await using (var foreign = run.Open(TestCompanyIds.CompanyB)) Assert.Null(await Costs(foreign, costs).OfferAsync(id));
        costs.Unknown.Clear();
        Assert.Equal(new(true, AccountingWaitingInventoryCostV1.Proposed), await store.OfferAsync(id));
        Assert.Null(await store.OfferAsync(id));
        Assert.Equal(2, await run.Count("accounting.InventoryCostSources"));
        Assert.Equal(0, await run.Count("accounting.Journals"));
    }

    /// <summary>A sale cancelled while its cost was unknown needs no cost voucher: it leaves the list and neither a person nor a later cost offers it.</summary>
    [SqlServerFact]
    public async Task A_sale_cancelled_while_it_waited_for_its_cost_leaves_the_list_and_is_never_offered_again()
    {
        var costs = new WaitingCosts();
        await using var run = await Run.Start(services =>
        {
            services.RemoveAll<IAccountingInventoryCostSourceReaderV1>();
            services.AddSingleton<IAccountingInventoryCostSourceReaderV1>(costs);
        });
        var facts = run.Source.Facts;
        var other = OtherSale(facts);
        costs.Unknown.UnionWith([facts.ShipmentId, other.ShipmentId]);
        await using var scope = run.Open();
        var store = Costs(scope, costs);
        foreach (var sale in new[] { facts, other }) await store.AcceptAsync(SaleEvent(sale));
        Assert.Equal(2, (await WaitingCostRows(run)).Count);
        await run.Execute($"INSERT accounting.SourceInvoiceCancellations (CompanyId, SourceDocumentId, CancellationId, DocumentKind, InvoiceId, "
            + $"FinalizedVersion, CancelledBy, Reason, CancelledAtUtc, RecordedAtUtc, CorrelationId, RequestHash) VALUES ('{Company}', '{facts.FinalizationAdmissionId}', "
            + $"NEWID(), 'sales-invoice', '{facts.InvoiceId}', {facts.FinalizedVersion}, '{Maker}', N'SENTETIK', SYSUTCDATETIME(), "
            + "SYSUTCDATETIME(), N'SENTETIK', REPLICATE('b', 64))");
        costs.Unknown.Clear();

        Assert.Equal(other.InvoiceId, Assert.Single(await WaitingCostRows(run)).InvoiceId);
        Assert.Null(await store.OfferAsync(AccountingWaitingInventoryCostV1.DocumentId(facts.InvoiceId, facts.FinalizedVersion)));
        foreach (var sale in new[] { facts, other }) await Complete(run, sale.ShipmentId);
        Assert.Equal(0, await run.Scalar($"SELECT COUNT(*) FROM accounting.InventoryCostSources WHERE InvoiceId = '{facts.InvoiceId}'"));
        Assert.Equal((1, 1), (await run.Count("accounting.InventoryCostSources"), await run.Count("accounting.InventoryCostProposals")));
        Assert.Empty(await WaitingCostRows(run));
    }

    /// <summary>
    /// The person's way out while Inventory writes no completion event: the real endpoint, session, permission and SQL. No event is
    /// published here; only the cost reader is synthetic.
    /// </summary>
    [SqlServerFact]
    public async Task A_person_releases_a_waiting_sale_over_HTTP_once_its_cost_is_known_without_any_completion_event()
    {
        var costs = new WaitingCosts();
        await using var run = await Run.Start(services =>
        {
            services.RemoveAll<IAccountingInventoryCostSourceReaderV1>();
            services.AddSingleton<IAccountingInventoryCostSourceReaderV1>(costs);
        });
        var facts = run.Source.Facts;
        costs.Unknown.Add(facts.ShipmentId);
        await using (var scope = run.Open()) await Costs(scope, costs).AcceptAsync(SaleEvent(facts));
        var id = AccountingWaitingInventoryCostV1.DocumentId(facts.InvoiceId, facts.FinalizedVersion);
        Assert.Equal(id, Assert.Single(await WaitingCostRows(run)).SourceDocumentId);
        using var person = run.Factory.CreateClientFor(TestUsers.CompanyA, Company);
        using (var refused = await Retry(person, "SENTETIK-no-permission")) Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        await run.Grant(TestUsers.CompanyA, NormalJournalPermissionNamesV1.DraftCreate);

        Assert.Equal((AccountingWaitingSourceDocumentRetryResultV1.Waiting, AccountingWaitingInventoryCostV1.CostUnavailable), await Answer("SENTETIK-early"));
        Assert.Equal(0, await run.Count("accounting.InventoryCostSources"));
        costs.Unknown.Clear();
        Assert.Equal((AccountingWaitingSourceDocumentRetryResultV1.CostProposed, AccountingWaitingInventoryCostV1.Proposed), await Answer("SENTETIK-known"));
        Assert.Equal((AccountingWaitingSourceDocumentRetryResultV1.CostProposed, AccountingWaitingInventoryCostV1.Proposed), await Answer("SENTETIK-known"));

        Assert.Empty(await WaitingCostRows(run));
        Assert.Equal(1, await run.Count("accounting.InventoryCostSources"));
        Assert.Equal(0, await run.Count("accounting.Journals"));
        // Two offers and one replay: the person is named twice, before each offer, and the offers themselves stay the system's.
        const string asked = "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.source-voucher.waiting-retry-requested.v1'";
        Assert.Equal(2, await run.Scalar(asked));
        Assert.Equal(2, await run.Scalar(asked + $" AND ActorType = N'User' AND EntityId = N'{id:D}' "
            + "AND ActorId COLLATE DATABASE_DEFAULT IN (SELECT ActorId COLLATE DATABASE_DEFAULT FROM accounting.Commands WHERE CommandName = N'accounting.source-voucher.waiting-retry.v1')"));
        using (var gone = await Retry(person, "SENTETIK-again")) Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(2, await run.Scalar(asked));

        async Task<HttpResponseMessage> Retry(HttpClient client, string key)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounting/source-vouchers/waiting/{id:D}/retry");
            request.Headers.Add("Idempotency-Key", key);
            return await client.SendAsync(request);
        }

        async Task<(string, string)> Answer(string key)
        {
            using var response = await Retry(person, key);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var answer = (await response.Content.ReadFromJsonAsync<AccountingWaitingSourceDocumentRetryResultV1>(Json))!;
            return (answer.Outcome, answer.ReasonCode);
        }
    }

    [SqlServerFact]
    public async Task A_sale_that_misses_another_proof_is_still_retried_and_never_held_as_a_missing_cost()
    {
        await using var run = await Run.Start();
        await using var scope = run.Open();
        var refusal = await Assert.ThrowsAsync<AccountingInvoiceJournalRetryException>(() =>
            Costs(scope, new WaitingCosts { Reason = "sales_cost_logistics_proof_unavailable" }).AcceptAsync(SaleEvent(run.Source.Facts)));

        Assert.Equal("sales_cost_logistics_proof_unavailable", refusal.Reason);
        Assert.Equal(0, await run.Count("accounting.SourceDocumentAdmissions"));
    }

    private static FinalizedInvoiceLineSourceV1 OtherSale(FinalizedInvoiceLineSourceV1 facts) => facts with
    {
        InvoiceId = Guid.NewGuid(), InvoiceLineId = Guid.NewGuid(), FinalizationAdmissionId = Guid.NewGuid(), ShipmentId = Guid.NewGuid(),
        DispatchNoteId = Guid.NewGuid(), OfficialInvoiceNumber = "SENTETIK-" + Guid.NewGuid().ToString("N"),
    };

    private static async Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> WaitingCostRows(Run run)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(Company);
        return [.. (await scope.ServiceProvider.GetRequiredService<IAccountingSourceVoucherStoreV1>().ListWaitingAsync())
            .Where(x => x.DocumentKind == AccountingWaitingInventoryCostV1.DocumentKind)];
    }

    private static async Task Complete(Run run, Guid shipment)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(Company);
        var id = Guid.NewGuid();
        await scope.ServiceProvider.GetRequiredService<AccountingInventoryCostInboxConsumerV1>().HandleAsync(new(
            AccountingInventoryCostInboxV1.InventorySourceName, id, Company, AccountingWaitingInventoryCostV1.ShipmentCostCompletedEventType, 1,
            JsonSerializer.Serialize(new { eventId = id, companyId = Company, shipmentId = shipment, movementId = Guid.NewGuid(), completionId = Guid.NewGuid() }),
            At, "SENTETIK-completed-cost", null), default);
    }

    private static WorkInboxEventV1 SaleEvent(FinalizedInvoiceLineSourceV1 facts) => new(AccountingInventoryCostInboxV1.SalesSourceName, Guid.NewGuid(),
        Company, AccountingInventoryCostInboxV1.SalesEventType, 1, SalePayload(facts), At, "SENTETIK-waiting-cost", null);

    private static async Task PublishSale(Run run, int sequence, string payload)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(Company);
        var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
        sales.OutboxMessages.Add(new SalesOutboxRow
        {
            Id = Guid.NewGuid(), CompanyId = Company, EventType = AccountingInventoryCostInboxV1.SalesEventType, SchemaVersion = 1,
            SourceOperation = "SENTETIK", AggregateType = "SENTETIK", AggregateId = Guid.NewGuid(), AggregateVersion = 1, Sequence = sequence,
            PayloadJson = payload, OccurredAtUtc = At, CorrelationId = "SENTETIK-waiting-cost", RecordedAtUtc = At,
        });
        await sales.SaveChangesAsync();
    }

    private static string SalePayload(FinalizedInvoiceLineSourceV1 facts) => JsonSerializer.Serialize(new
    {
        invoiceId = facts.InvoiceId, documentNo = facts.OfficialInvoiceNumber, version = facts.FinalizedVersion, admissionId = facts.FinalizationAdmissionId,
        partyId = Checker, companyAccountId = Checker, currencyId = Currency, rate = (decimal?)null, payable = 120m, companyId = Company,
        businessDate = facts.InvoiceDate, net = 100m, vat = 20m, withholding = 0m, invoiceDate = facts.InvoiceDate, finalizedBy = Maker,
        lines = new[]
        {
            new
            {
                lineId = facts.InvoiceLineId, lineNo = facts.InvoiceLineNo, itemType = "Goods", buyerSituation = "Normal", vatPercent = 20m,
                net = 100m, vat = 20m, withholding = 0m,
                shipmentSource = new
                {
                    shipmentId = facts.ShipmentId, dispatchNoteId = facts.DispatchNoteId, dispatchNoteLineNo = facts.DispatchNoteLineNo,
                    salesOrderId = Checker, salesOrderLineId = Checker, priceBasisRevision = 0, productId = facts.ProductId, unitId = Checker,
                    invoicedQuantity = "3",
                },
            },
        },
    });

    private sealed class WaitingCosts : IAccountingInventoryCostSourceReaderV1
    {
        public HashSet<Guid> Unknown { get; } = [];
        public Guid UnknownOnFirstRead { get; init; }
        public string? Reason { get; init; }
        public int Reads { get; private set; }

        public Task<AccountingInventoryCostSourceV1> ReadAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default)
        {
            var sale = AccountingWaitingInventoryCostV1.ReadSale(envelope);
            var line = sale.Lines![0]!;
            var shipment = line.ShipmentSource!.ShipmentId;
            if (Reason is not null || Unknown.Contains(shipment) || ++Reads == 1 && UnknownOnFirstRead == shipment)
                throw new AccountingInvoiceJournalRetryException(Reason ?? AccountingWaitingInventoryCostV1.CostUnavailable, "SENTETIK");
            const string proof = "{\"syntheticOwnerProof\":true}";
            return Task.FromResult(new AccountingInventoryCostSourceV1(Company, envelope.EventId, AccountingInventoryCostKindV1.SalesInvoicedShipment,
                sale.InvoiceId, sale.Version, sale.AdmissionId, sale.InvoiceDate!.Value, sale.OfficialInvoiceNo, Maker,
                AccountingInventoryCostSourceValidationV1.Sha256(envelope.PayloadJson),
                [new(AccountingInventoryCostTraceV1.SalesComponent(line.LineId), line.ShipmentSource.ProductId, line.LineId, line.LineNo, null,
                    new("10001", "100"), proof, AccountingInventoryCostSourceValidationV1.Sha256(proof))]));
        }
    }
}
