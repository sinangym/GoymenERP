using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// AG-113 (Sinan R6, OPEN-PRINT-03): the dekont event writer and the switch. No Finance command calls the writer yet — no
/// flow has a verified "sent to approval" transition — so these tests pin the writer and the defaults only. SENTETIK /
/// NOT_ENV. Written in the belge-yazdirma slice; NOT compiled or run there.
/// </summary>
public sealed class FinanceReceiptDocumentOutboxV1Tests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Source = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Document = Guid.Parse("77777777-7777-4777-8777-777777777777");

    [Fact]
    public async Task The_writer_stages_one_event_naming_only_the_record_and_its_original_document()
    {
        await using var database = Database();
        var at = new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

        FinanceReceiptDocumentOutboxV1.Submitted(database, Context(), FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind,
            Source, 3, Company, new ManualBankPaymentLinkedDocument(Document, "4"), at);
        await database.SaveChangesAsync();

        var row = Assert.Single(await database.OutboxMessages.AsNoTracking().ToListAsync());
        Assert.Equal(FinanceReceiptDocumentEventsV1.SubmittedForApproval, row.EventType);
        Assert.Equal(FinanceReceiptDocumentEventsV1.SchemaVersion, row.SchemaVersion);
        Assert.Equal(Source, row.AggregateId);
        Assert.Equal(3, row.AggregateVersion);
        var payload = JsonSerializer.Deserialize<FinanceReceiptDocumentSubmittedV1>(row.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(new FinanceReceiptDocumentSubmittedV1(row.Id, Company, FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind,
            Source, "3", Document, "4", "SENTETIK-maker", at), payload);
        using var json = JsonDocument.Parse(row.PayloadJson);
        Assert.Equal(9, json.RootElement.EnumerateObject().Count());
    }

    [Fact]
    public async Task The_writer_refuses_another_company_an_unknown_record_kind_or_a_missing_document()
    {
        await using var database = Database();
        var at = DateTimeOffset.UtcNow;
        var dekont = new ManualBankPaymentLinkedDocument(Document, "4");

        Assert.Throws<InvalidOperationException>(() => FinanceReceiptDocumentOutboxV1.Submitted(database, Context(),
            FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind, Source, 3, Guid.NewGuid(), dekont, at));
        Assert.Throws<InvalidOperationException>(() => FinanceReceiptDocumentOutboxV1.Submitted(database, Context(),
            "finance.official-sales-invoice", Source, 3, Company, dekont, at));
        Assert.Throws<InvalidOperationException>(() => FinanceReceiptDocumentOutboxV1.Submitted(database, Context(),
            FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind, Source, 3, Company,
            new ManualBankPaymentLinkedDocument(Guid.Empty, "4"), at));
        Assert.Empty(database.ChangeTracker.Entries());
        Assert.Empty(await database.OutboxMessages.ToListAsync());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("true", null)]
    [InlineData("true", "None")]
    [InlineData("false", "None")]
    public void The_switch_publishes_nothing_while_no_trigger_point_exists(string? enabled, string? trigger)
    {
        var options = Options(enabled, trigger);

        Assert.Equal(FinanceReceiptAutoPrintTriggerV1.None, options.Trigger);
        Assert.False(options.Publishes(FinanceReceiptAutoPrintTriggerV1.None));
        Assert.Equal(new[] { FinanceReceiptAutoPrintTriggerV1.None }, Enum.GetValues<FinanceReceiptAutoPrintTriggerV1>());
    }

    [Theory]
    [InlineData("yes", null)]
    [InlineData("true", "ManualBankPaymentDraftDocumentNamed")]
    [InlineData("true", "1")]
    [InlineData("true", "none")]
    public void An_invalid_switch_or_an_unknown_trigger_point_fails_start(string? enabled, string? trigger) =>
        Assert.Throws<InvalidOperationException>(() => Options(enabled, trigger));

    private static FinanceReceiptAutoPrintOptionsV1 Options(string? enabled, string? trigger)
    {
        var values = new Dictionary<string, string?>
        {
            [FinanceReceiptAutoPrintOptionsV1.EnabledKey] = enabled,
            [FinanceReceiptAutoPrintOptionsV1.TriggerKey] = trigger,
        };
        var configuration = new FlatConfiguration(values);
        var services = new ServiceCollection().AddFinanceReceiptAutoPrint(configuration);
        using var provider = services.BuildServiceProvider();
        return FinanceReceiptAutoPrintRegistration.Resolve(provider)!;
    }

    /// <summary>Indexer-only configuration (the registration reads nothing else); avoids a configuration package.</summary>
    private sealed class FlatConfiguration(IReadOnlyDictionary<string, string?> values) : IConfiguration
    {
        public string? this[string key]
        {
            get => values.TryGetValue(key, out var value) ? value : null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => throw new NotSupportedException();

        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => throw new NotSupportedException();

        public IConfigurationSection GetSection(string key) => throw new NotSupportedException();
    }

    private static FinanceContext Context() => new(Company, "SENTETIK-maker", "corr-receipt", null);

    private static FinanceDbContext Database()
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase($"finance-receipt-outbox-{Guid.NewGuid():N}").Options, company);
    }
}
