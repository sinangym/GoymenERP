using GoymenERP.Modules.Printing.Domain;

namespace GoymenERP.Printing.UnitTests;

/// <summary>AG-112 domain rules. Written in the belge-yazdirma slice; NOT RUN there (no dotnet in that environment).</summary>
public sealed class PrintJobDomainTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Document = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid OtherDocument = Guid.Parse("44444444-4444-4444-8444-444444444444");

    [Theory]
    [InlineData(PrintJobStatus.Queued, PrintJobStatus.Sent, true)]
    [InlineData(PrintJobStatus.Queued, PrintJobStatus.Failed, true)]
    [InlineData(PrintJobStatus.Sent, PrintJobStatus.Printed, true)]
    [InlineData(PrintJobStatus.Sent, PrintJobStatus.Failed, true)]
    [InlineData(PrintJobStatus.Failed, PrintJobStatus.Queued, true)]
    [InlineData(PrintJobStatus.Queued, PrintJobStatus.Cancelled, true)]
    [InlineData(PrintJobStatus.Sent, PrintJobStatus.Cancelled, false)]
    [InlineData(PrintJobStatus.Cancelled, PrintJobStatus.Queued, false)]
    [InlineData(PrintJobStatus.Queued, PrintJobStatus.Printed, false)]
    [InlineData(PrintJobStatus.Printed, PrintJobStatus.Queued, false)]
    [InlineData(PrintJobStatus.Printed, PrintJobStatus.Failed, false)]
    [InlineData(PrintJobStatus.Sent, PrintJobStatus.Queued, false)]
    [InlineData(PrintJobStatus.Failed, PrintJobStatus.Printed, false)]
    public void Queued_is_never_printed_and_printed_is_terminal(PrintJobStatus from, PrintJobStatus to, bool allowed) =>
        Assert.Equal(allowed, PrintJobTransitions.IsAllowed(from, to));

    [Theory]
    [InlineData(PrintJobStatus.Failed, false, true)]
    [InlineData(PrintJobStatus.Queued, true, true)]
    [InlineData(PrintJobStatus.Queued, false, false)]
    [InlineData(PrintJobStatus.Sent, false, false)]
    [InlineData(PrintJobStatus.Printed, false, false)]
    public void Only_a_failed_or_an_unanswered_queued_job_is_retryable(PrintJobStatus status, bool claimed, bool retryable) =>
        Assert.Equal(retryable, PrintJobTransitions.CanRetry(status, claimed));

    [Theory]
    [InlineData(PrintJobStatus.Queued, false, true)]
    [InlineData(PrintJobStatus.Queued, true, false)]
    [InlineData(PrintJobStatus.Sent, false, false)]
    [InlineData(PrintJobStatus.Failed, false, false)]
    [InlineData(PrintJobStatus.Printed, false, false)]
    public void Only_a_queued_never_claimed_job_is_stopped(PrintJobStatus status, bool claimed, bool cancellable) =>
        Assert.Equal(cancellable, PrintJobTransitions.CanCancel(status, claimed));

    [Theory]
    [InlineData(PrintJobStatus.Queued, true)]
    [InlineData(PrintJobStatus.Sent, true)]
    [InlineData(PrintJobStatus.Printed, false)]
    [InlineData(PrintJobStatus.Failed, false)]
    [InlineData(PrintJobStatus.Cancelled, false)]
    public void A_queued_or_unconfirmed_sent_job_blocks_another_print_of_the_document(PrintJobStatus status, bool blocks) =>
        Assert.Equal(blocks, PrintJobTransitions.BlocksAnotherPrint(status));

    [Fact]
    public void The_trigger_key_is_the_same_for_the_same_company_trigger_and_document_only()
    {
        var key = PrintTriggerKey.For(Company, PrintTriggers.ReceiptSubmittedForApproval, Document);

        Assert.Equal(PrintTriggerKey.Length, key.Length);
        Assert.Equal(key, PrintTriggerKey.For(Company, PrintTriggers.ReceiptSubmittedForApproval, Document));
        Assert.NotEqual(key, PrintTriggerKey.For(OtherCompany, PrintTriggers.ReceiptSubmittedForApproval, Document));
        Assert.NotEqual(key, PrintTriggerKey.For(Company, PrintTriggers.ReceiptSubmittedForApproval, OtherDocument));
        Assert.Equal(key.ToLowerInvariant(), key);
    }

    [Theory]
    [InlineData("finance.invoice.submitted-for-approval")]
    [InlineData("logistics.dispatch-note.created")]
    [InlineData("")]
    public void Another_document_kind_or_event_has_no_trigger(string trigger)
    {
        Assert.False(PrintTriggers.IsKnown(trigger));
        Assert.Throws<ArgumentException>(() => PrintTriggerKey.For(Company, trigger, Document));
    }

    [Fact]
    public void The_trigger_key_needs_a_company_and_a_document()
    {
        Assert.Throws<ArgumentException>(() => PrintTriggerKey.For(Guid.Empty, PrintTriggers.ReceiptSubmittedForApproval, Document));
        Assert.Throws<ArgumentException>(() => PrintTriggerKey.For(Company, PrintTriggers.ReceiptSubmittedForApproval, Guid.Empty));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("ab", null)]
    [InlineData("  Kâğıt sıkıştı  ", "Kâğıt sıkıştı")]
    [InlineData("satır\nsonu", null)]
    public void A_reprint_names_a_reason(string? given, string? expected) =>
        Assert.Equal(expected, PrintReprintReason.Normalize(given));

    [Fact]
    public void A_reprint_reason_is_at_most_five_hundred_characters()
    {
        Assert.NotNull(PrintReprintReason.Normalize(new string('a', PrintReprintReason.MaximumLength)));
        Assert.Null(PrintReprintReason.Normalize(new string('a', PrintReprintReason.MaximumLength + 1)));
    }

    [Fact]
    public void The_only_content_mode_is_the_original_document() =>
        Assert.Equal(new[] { PrintContentMode.OriginalOnly }, Enum.GetValues<PrintContentMode>());
}
