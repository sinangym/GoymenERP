using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// K-05 / AG-113 (written in the belge-yazdirma slice; NOT RUN there — no dotnet in that environment). The manual bank
/// payment draft publishes the dekont event in its own save, only behind the switch, only for a newly named document,
/// never on a replay or a refused save. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    private static readonly Guid SecondDocument = Guid.Parse("88888888-8888-4888-8888-888888888888");

    /// <summary>The written candidate point; NOT the selected one (OPEN-PRINT-03).</summary>
    private static readonly FinanceReceiptAutoPrintOptionsV1 Candidate =
        new(true, FinanceReceiptAutoPrintTriggerV1.ManualBankPaymentDraftDocumentNamed);

    [Fact]
    public async Task Candidate_point_publishes_one_event_when_the_preparer_first_names_a_dekont()
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(),
            new DocumentPort(ManualBankPaymentDocumentValidationOutcome.Found, "3"),
            receiptAutoPrint: Candidate);

        var unlinked = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-unlinked"), Draft(),
            CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, unlinked.Outcome);
        await using (var none = run.Context())
        {
            Assert.Empty(await ReceiptEvents(none));
        }

        var linked = Draft(new ManualBankPaymentLinkedDocumentRequest(Document, "3"));
        var named = new ManualBankPaymentDraftSaveRequest(unlinked.Resource!.Id, unlinked.Resource.Version,
            linked.Preparation, linked.LinkedDocument);
        var saved = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-linked"), named, CancellationToken.None);
        var replay = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-linked"), named, CancellationToken.None);
        var resaved = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-resaved"),
            new ManualBankPaymentDraftSaveRequest(saved.Resource!.Id, saved.Resource.Version, linked.Preparation,
                linked.LinkedDocument), CancellationToken.None);

        Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
        Assert.True(replay.IsReplay);
        Assert.Equal(CommandOutcome.Succeeded, resaved.Outcome);
        await using var verify = run.Context();
        var single = Assert.Single(await ReceiptEvents(verify));
        Assert.Equal(FinanceReceiptDocumentEventsV1.SchemaVersion, single.SchemaVersion);
        Assert.Equal(saved.Resource.Id, single.AggregateId);
        Assert.Equal(long.Parse(saved.Resource.Version, System.Globalization.CultureInfo.InvariantCulture), single.AggregateVersion);
        var payload = JsonSerializer.Deserialize<FinanceReceiptDocumentSubmittedV1>(single.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(single.Id, payload.EventId);
        Assert.Equal(Company, payload.CompanyId);
        Assert.Equal(FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind, payload.SourceKind);
        Assert.Equal(saved.Resource.Id, payload.SourceId);
        Assert.Equal(saved.Resource.Version, payload.SourceVersion);
        Assert.Equal(Document, payload.DocumentId);
        Assert.Equal("3", payload.DocumentVersion);
        Assert.Equal("maker", payload.SubmittedBy);
        // The event names the record and its document only: no amount, IBAN or party leaves Finance.
        Assert.DoesNotContain("1250", single.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain("TR33", single.PayloadJson, StringComparison.Ordinal);
        Assert.DoesNotContain(Party.ToString("D"), single.PayloadJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Candidate_point_publishes_again_only_for_a_different_document()
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(),
            new DocumentPort(ManualBankPaymentDocumentValidationOutcome.Found, "1"),
            receiptAutoPrint: Candidate);

        var first = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-first"),
            Draft(new ManualBankPaymentLinkedDocumentRequest(Document, "1")), CancellationToken.None);
        var second = Draft(new ManualBankPaymentLinkedDocumentRequest(SecondDocument, "1"));
        var replaced = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-second"),
            new ManualBankPaymentDraftSaveRequest(first.Resource!.Id, first.Resource.Version, second.Preparation,
                second.LinkedDocument), CancellationToken.None);

        Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
        Assert.Equal(CommandOutcome.Succeeded, replaced.Outcome);
        await using var verify = run.Context();
        var events = await ReceiptEvents(verify);
        Assert.Equal(2, events.Count);
        var documents = events.Select(row => JsonSerializer.Deserialize<FinanceReceiptDocumentSubmittedV1>(
            row.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.DocumentId).ToArray();
        Assert.Contains(Document, documents);
        Assert.Contains(SecondDocument, documents);
    }

    public static TheoryData<FinanceReceiptAutoPrintOptionsV1?> SwitchedOff => new()
    {
        null,
        new FinanceReceiptAutoPrintOptionsV1(false, FinanceReceiptAutoPrintTriggerV1.ManualBankPaymentDraftDocumentNamed),
        // Enabled without a chosen trigger point (the default until OPEN-PRINT-03 is decided) publishes nothing.
        new FinanceReceiptAutoPrintOptionsV1(true),
        new FinanceReceiptAutoPrintOptionsV1(true, FinanceReceiptAutoPrintTriggerV1.None),
    };

    [Theory]
    [MemberData(nameof(SwitchedOff))]
    public async Task Receipt_auto_print_switched_off_or_without_a_chosen_point_publishes_nothing(
        FinanceReceiptAutoPrintOptionsV1? options)
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(),
            new DocumentPort(ManualBankPaymentDocumentValidationOutcome.Found, "1"),
            receiptAutoPrint: options);

        var saved = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-off"),
            Draft(new ManualBankPaymentLinkedDocumentRequest(Document, "1")), CancellationToken.None);

        Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
        await using var verify = run.Context();
        Assert.Empty(await ReceiptEvents(verify));
    }

    [Theory]
    [InlineData(ManualBankPaymentDocumentValidationOutcome.NotFound)]
    [InlineData(ManualBankPaymentDocumentValidationOutcome.Denied)]
    [InlineData(ManualBankPaymentDocumentValidationOutcome.VersionConflict)]
    [InlineData(ManualBankPaymentDocumentValidationOutcome.Unavailable)]
    public async Task Candidate_point_publishes_nothing_when_the_dekont_is_refused(
        ManualBankPaymentDocumentValidationOutcome refusal)
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(), new DocumentPort(refusal),
            receiptAutoPrint: Candidate);

        var saved = await maker.Service.DraftSaveAsync(maker.Context, Key("auto-print-refused"),
            Draft(new ManualBankPaymentLinkedDocumentRequest(Document, "expected-v7")), CancellationToken.None);

        Assert.NotEqual(CommandOutcome.Succeeded, saved.Outcome);
        await using var verify = run.Context();
        Assert.Empty(await ReceiptEvents(verify));
        Assert.Empty(await verify.ManualBankPayments.ToListAsync());
    }

    private static Task<List<GoymenERP.Modules.Finance.Infrastructure.Persistence.FinanceOutboxRow>> ReceiptEvents(
        GoymenERP.Modules.Finance.Infrastructure.Persistence.FinanceDbContext context) =>
        context.OutboxMessages.AsNoTracking()
            .Where(row => row.EventType == FinanceReceiptDocumentEventsV1.SubmittedForApproval)
            .OrderBy(row => row.AggregateVersion).ToListAsync();
}
