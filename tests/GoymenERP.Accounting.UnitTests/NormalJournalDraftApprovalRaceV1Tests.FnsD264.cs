using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D264 A4 over the real <see cref="AccountingStore"/> (in-memory provider, not race proof): a manual normal draft without a
/// supporting document always waits for the General Manager, whatever its amount; one with a support (type, number and date,
/// or an in-app reference) keeps the amount rule. The book's default synthetic limit is far above the draft's 10 debit.
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    [Fact]
    public async Task FnsD264_a_manual_draft_without_a_supporting_document_below_the_limit_waits_and_its_preparer_never_approves()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync(withSupport: false);
        Assert.Null(AccountingStore.NormalDraftSupport(await book.DraftRowAsync(draft.Id)));

        // FNS-D264 C: the preparer cannot approve their own draft (ROL-D14, 403).
        await using (var scope = book.Open(Preparer))
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => scope.Store.ApproveAndPostNormalDraftAsync(
                draft.Id, 1, book.September, Preparer, static _ => Task.CompletedTask, Metadata()));
            Assert.Equal(NormalJournalDraftStoreCodesV1.SelfApproval, refused.Code);
        }

        var answer = await book.ApproveAsync(Checker, draft.Id, "d264-no-support-manager");

        Assert.Equal((AccountingApiStatus.Ok, "AwaitingGeneralManager"), (answer.Status, answer.Resource!.Status));
        Assert.Null(answer.Resource.SupportingDocument);
        Assert.Equal(0, await book.JournalCountAsync());
        var step = await book.NormalGeneralManagerStepAsync(draft.Id);
        Assert.True(step.TotalDebit < step.LimitTl);
        AssertNormalExcluded(await book.GeneralManagerApproveAsync(Preparer, draft.Id, 2, "d264-no-support-gm-self"), "excluded_actor:proposer");
        AssertNormalExcluded(await book.GeneralManagerApproveAsync(Checker, draft.Id, 2, "d264-no-support-gm-first"),
            "excluded_actor:first_approver");
        var approved = await book.GeneralManagerApproveAsync(GeneralManager, draft.Id, 2, "d264-no-support-gm");
        Assert.Equal(("Approved", draft.Id), (approved.Resource!.Draft.Status, approved.Resource.Draft.PostedJournalId!.Value));
        Assert.Equal(1, await book.JournalCountAsync());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FnsD264_a_manual_draft_with_a_supporting_document_below_the_limit_posts_with_the_manager_alone(
        bool documentFacts, bool attachment)
    {
        var book = await Book.CreateAsync();
        var support = new NormalJournalSupportingDocumentV1(documentFacts ? "SENTETIK fatura" : null,
            documentFacts ? "SENTETIK-0002" : null, documentFacts ? new DateOnly(2026, 9, 21) : null,
            attachment ? Guid.Parse("d2640000-0000-4000-8000-0000000000a1") : null);
        var draft = await book.CreateManualDraftAsync(support: support);

        var answer = await book.ApproveAsync(Checker, draft.Id, "d264-support-manager");

        Assert.Equal((AccountingApiStatus.Ok, "Approved"), (answer.Status, answer.Resource!.Status));
        // The approver saw the support in the draft it approved.
        Assert.Equal(support, answer.Resource.SupportingDocument);
        Assert.Equal(support, AccountingStore.NormalDraftSupport(await book.DraftRowAsync(draft.Id)));
        await book.AssertPostedOnceAsync(draft, Checker);
        Assert.Equal(0, await book.NormalGeneralManagerStepCountAsync());
    }

    [Fact]
    public async Task FnsD264_a_supported_manual_draft_exactly_at_the_limit_posts_alone_and_one_kurus_above_waits()
    {
        foreach (var (limit, waits) in new[] { (10m, false), (9.99m, true) })
        {
            var book = await Book.CreateAsync();
            book.GeneralManagerLimits.Limit = limit;
            var draft = await book.CreateManualDraftAsync();
            var answer = await book.ApproveAsync(Checker, draft.Id, $"d264-limit-{limit}");
            Assert.Equal(waits ? "AwaitingGeneralManager" : "Approved", answer.Resource!.Status);
        }
    }

    [Fact]
    public async Task FnsD264_the_supporting_document_is_immutable_content_another_one_under_the_same_draft_id_is_a_conflict()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync();
        var hash = (await book.DraftRowAsync(draft.Id)).ContentHash;

        // The approval binds the draft's content: the same draft with another or no support is a content conflict, never a
        // silent change, so a support cannot change after (or before) the manager's approval without a new draft and approval.
        foreach (var changed in new NormalJournalSupportingDocumentV1?[]
                 {
                     Book.SyntheticSupport with { DocumentNumber = "SENTETIK-0003" }, null,
                     Book.SyntheticSupport with { AttachmentId = Guid.Parse("d2640000-0000-4000-8000-0000000000a2") },
                 })
        {
            await using var scope = book.Open(Preparer);
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => scope.Store.CreateNormalDraftAsync(
                ReplaceSupport(draft, changed), static _ => Task.CompletedTask, Metadata()));
            Assert.Equal(NormalJournalDraftStoreCodesV1.ContentConflict, refused.Code);
        }

        Assert.Equal(hash, (await book.DraftRowAsync(draft.Id)).ContentHash);
        Assert.Equal(Book.SyntheticSupport, AccountingStore.NormalDraftSupport(await book.DraftRowAsync(draft.Id)));
        Assert.Equal("Approved", (await book.ApproveAsync(Checker, draft.Id, "d264-immutable-manager")).Resource!.Status);
    }

    [Fact]
    public async Task FnsD264_the_virman_journal_below_the_limit_posts_with_the_manager_alone_without_a_supporting_document()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateDraftAsync(purpose: FinanceNormalJournalRulePlanV1.CashTransferPurpose,
            consumer: NormalJournalDraftPublicServiceV1.Consumer);
        await book.SeedVirmanSourceAsync(draft.Request.Source.SourceId, Guid.NewGuid().ToString("D"));

        Assert.Equal("Approved", (await book.ApproveAsync(Checker, draft.Id, "d264-virman-manager")).Resource!.Status);
        Assert.Equal(0, await book.NormalGeneralManagerStepCountAsync());
    }

    [Theory]
    [InlineData("SENTETIK fatura", null, null, false)]
    [InlineData("belge yok", "  ", null, false)]
    [InlineData(null, "SENTETIK-1", "2026-09-20", false)]
    [InlineData("SENTETIK fatura", "SENTETIK-1", "2026-09-20", true)]
    public void FnsD264_type_number_and_date_come_together_and_a_free_text_alone_is_never_a_support(string? type, string? number,
        string? date, bool valid)
    {
        var request = new NormalJournalSupportingDocumentRequestV1(type, number, date is null ? null : DateOnly.Parse(date,
            System.Globalization.CultureInfo.InvariantCulture), null);

        Assert.Equal(valid, NormalJournalSupportingDocumentRulesV1.TryNormalize(request, out var support));
        Assert.Equal(valid, support is { IsSupport: true });
        Assert.True(NormalJournalSupportingDocumentRulesV1.TryNormalize(null, out var none));
        Assert.Null(none);
        Assert.True(NormalJournalSupportingDocumentRulesV1.TryNormalize(new(" ", "", null, null), out var blank));
        Assert.Null(blank);
        Assert.False(NormalJournalSupportingDocumentRulesV1.TryNormalize(new(null, null, null, Guid.Empty), out _));
        Assert.False(NormalJournalSupportingDocumentRulesV1.TryNormalize(new(new string('x', 101), "SENTETIK-1",
            new DateOnly(2026, 9, 20), null), out _));
    }

    private static NormalJournalDraftV1 ReplaceSupport(NormalJournalDraftV1 draft, NormalJournalSupportingDocumentV1? support)
    {
        var bare = Assert.IsType<NormalJournalDraftV1>(NormalJournalDraftV1.Prepare(draft.Kind, draft.Request, draft.Version,
            draft.PreparedByUserId, draft.Rule.Mirror, draft.Rule).Draft);
        return bare.WithSupportingDocument(support).WithReason(draft.Reason);
    }

    private static void AssertNormalExcluded(AccountingApiResult<NormalJournalDraftGeneralManagerDecisionViewV1> refused, string code) =>
        Assert.Equal((AccountingApiStatus.Unprocessable, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, code),
            (refused.Status, refused.Code, refused.Field));
}
