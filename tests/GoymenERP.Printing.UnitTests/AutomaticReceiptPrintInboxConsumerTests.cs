using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;
using GoymenERP.Modules.Printing.Infrastructure.Inbox;

namespace GoymenERP.Printing.UnitTests;

/// <summary>
/// AG-113 consumer: strict decode, the Finance producer/consumer contract pin, and "one intake + one dispatch" per event.
/// Written in the belge-yazdirma slice; NOT RUN there (no dotnet in that environment).
/// </summary>
public sealed class AutomaticReceiptPrintInboxConsumerTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Document = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Payment = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid EventId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void The_consumer_copy_matches_the_finance_producer_contract()
    {
        Assert.Equal(FinanceReceiptDocumentEventsV1.SourceName, PrintingReceiptInboxContractV1.SourceName);
        Assert.Equal(FinanceReceiptDocumentEventsV1.SubmittedForApproval, PrintingReceiptInboxContractV1.EventType);
        Assert.Equal(FinanceReceiptDocumentEventsV1.SchemaVersion, PrintingReceiptInboxContractV1.Version);
        Assert.Equal(new[] { FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind },
            PrintingReceiptInboxContractV1.SourceKinds.ToArray());
        var producer = typeof(FinanceReceiptDocumentSubmittedV1).GetProperties().Select(p => (p.Name, p.PropertyType)).ToArray();
        var consumer = typeof(PrintingReceiptSubmittedPayloadV1).GetProperties().Select(p => (p.Name, p.PropertyType)).ToArray();
        Assert.Equal(producer, consumer);
        var subscription = Assert.Single(PrintingReceiptInboxContractV1.Subscriptions);
        Assert.Equal(new WorkInboxSubscriptionV1(FinanceReceiptDocumentEventsV1.SourceName,
            FinanceReceiptDocumentEventsV1.SubmittedForApproval, FinanceReceiptDocumentEventsV1.SchemaVersion), subscription);
    }

    [Fact]
    public void A_finance_payload_decodes_to_the_same_values()
    {
        var produced = Produced();

        var decoded = AutomaticReceiptPrintInboxConsumerV1.Read(Envelope(JsonSerializer.Serialize(produced, Json)), Context(Company));

        Assert.Equal(produced.EventId, decoded.EventId);
        Assert.Equal(produced.SourceId, decoded.SourceId);
        Assert.Equal(produced.DocumentId, decoded.DocumentId);
        Assert.Equal(produced.DocumentVersion, decoded.DocumentVersion);
        Assert.Equal(produced.SubmittedBy, decoded.SubmittedBy);
    }

    public static TheoryData<string> Poison => new()
    {
        "{}",
        "not json",
        JsonSerializer.Serialize(Produced() with { SourceKind = "finance.official-sales-invoice" }, Json),
        JsonSerializer.Serialize(Produced() with { SourceKind = "logistics.dispatch-note" }, Json),
        JsonSerializer.Serialize(Produced() with { CompanyId = Guid.NewGuid() }, Json),
        JsonSerializer.Serialize(Produced() with { EventId = Guid.NewGuid() }, Json),
        JsonSerializer.Serialize(Produced() with { DocumentId = Guid.Empty }, Json),
        JsonSerializer.Serialize(Produced() with { SourceVersion = "0" }, Json),
        JsonSerializer.Serialize(Produced() with { SourceVersion = "01" }, Json),
        JsonSerializer.Serialize(Produced() with { DocumentVersion = " 4" }, Json),
        JsonSerializer.Serialize(Produced() with { SubmittedBy = "" }, Json),
        JsonSerializer.Serialize(Produced(), Json).Replace("}", ",\"amount\":\"1250.50\"}", StringComparison.Ordinal),
    };

    [Theory]
    [MemberData(nameof(Poison))]
    public void An_event_that_breaks_the_contract_is_poison_and_never_a_job(string payload) =>
        Assert.Throws<OutboxPermanentFailureException>(() =>
            AutomaticReceiptPrintInboxConsumerV1.Read(Envelope(payload), Context(Company)));

    [Fact]
    public void Another_event_type_version_or_company_is_poison()
    {
        var payload = JsonSerializer.Serialize(Produced(), Json);
        Assert.Throws<OutboxPermanentFailureException>(() => AutomaticReceiptPrintInboxConsumerV1.Read(
            Envelope(payload) with { EventType = "finance.expense-payment.recorded.v1" }, Context(Company)));
        Assert.Throws<OutboxPermanentFailureException>(() => AutomaticReceiptPrintInboxConsumerV1.Read(
            Envelope(payload) with { Version = 2 }, Context(Company)));
        Assert.Throws<OutboxPermanentFailureException>(() => AutomaticReceiptPrintInboxConsumerV1.Read(
            Envelope(payload) with { SourceName = "sales.outbox.v1" }, Context(Company)));
        Assert.Throws<OutboxPermanentFailureException>(() => AutomaticReceiptPrintInboxConsumerV1.Read(
            Envelope(payload), Context(Guid.Parse("99999999-9999-4999-8999-999999999999"))));
    }

    [Fact]
    public async Task One_event_is_one_intake_of_the_receipt_trigger_and_one_dispatch_attempt()
    {
        var intake = new RecordingIntake();
        var consumer = new AutomaticReceiptPrintInboxConsumerV1(Context(Company), intake);

        await consumer.HandleAsync(Envelope(JsonSerializer.Serialize(Produced(), Json)), CancellationToken.None);

        var request = Assert.Single(intake.Requests);
        Assert.Equal(PrintTriggers.ReceiptSubmittedForApproval, request.Trigger);
        Assert.Equal(Document, request.DocumentId);
        Assert.Equal(Payment, request.SourceId);
        Assert.Equal(EventId, request.SourceEventId);
        Assert.Equal(new[] { intake.JobId }, intake.Dispatched.ToArray());
    }

    [Fact]
    public async Task A_busy_document_gets_no_automatic_job_and_nothing_is_sent()
    {
        var intake = new RecordingIntake { Outcome = AutomaticPrintIntakeOutcomeV1.DocumentBusy };
        var consumer = new AutomaticReceiptPrintInboxConsumerV1(Context(Company), intake);

        await consumer.HandleAsync(Envelope(JsonSerializer.Serialize(Produced(), Json)), CancellationToken.None);

        Assert.Single(intake.Requests);
        Assert.Empty(intake.Dispatched);
    }

    private static FinanceReceiptDocumentSubmittedV1 Produced() => new(EventId, Company,
        FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind, Payment, "2", Document, "4", "maker",
        new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

    private static WorkInboxEventV1 Envelope(string payload) => new(PrintingReceiptInboxContractV1.SourceName, EventId,
        Company, PrintingReceiptInboxContractV1.EventType, PrintingReceiptInboxContractV1.Version, payload,
        new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero), "corr-receipt", null);

    private static CompanyContext Context(Guid companyId)
    {
        var context = new CompanyContext();
        context.Set(companyId);
        return context;
    }

    private sealed class RecordingIntake : IAutomaticPrintIntakeV1
    {
        public Guid JobId { get; } = Guid.NewGuid();

        public List<AutomaticPrintRequestV1> Requests { get; } = [];

        public List<Guid> Dispatched { get; } = [];

        public AutomaticPrintIntakeOutcomeV1 Outcome { get; init; } = AutomaticPrintIntakeOutcomeV1.Queued;

        public Task<AutomaticPrintIntakeResultV1> EnqueueAsync(AutomaticPrintRequestV1 request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new AutomaticPrintIntakeResultV1(Outcome, JobId));
        }

        public Task<bool> DispatchIfQueuedAsync(Guid jobId, string actorId, string correlationId, string? causationId,
            CancellationToken cancellationToken)
        {
            Dispatched.Add(jobId);
            return Task.FromResult(true);
        }

        public Task<CancelQueuedPrintResultV1> CancelQueuedForSourceAsync(CancelQueuedPrintRequestV1 request,
            CancellationToken cancellationToken) => Task.FromResult(new CancelQueuedPrintResultV1(0, 0));
    }
}
