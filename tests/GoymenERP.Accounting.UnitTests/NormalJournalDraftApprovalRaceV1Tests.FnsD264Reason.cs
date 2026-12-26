using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D264 C ("Gerekçe zorunludur") over the real <see cref="AccountingStore"/> (in-memory provider): a manual draft without a
/// supporting document needs a reason at create; one with a support under the limit posts without one; one above the limit
/// without a reason is refused at the manager's approval (400 reason) and nothing is saved. The reason is immutable content.
/// </summary>
public sealed partial class NormalJournalDraftApprovalRaceV1Tests
{
    [Fact]
    public async Task FnsD264_C_a_manual_draft_without_a_supporting_document_and_without_a_reason_is_refused_at_create()
    {
        var book = await Book.CreateAsync();
        var refused = await Assert.ThrowsAsync<AccountingStoreException>(() => book.CreateManualDraftAsync(withSupport: false, reason: null));
        Assert.Equal(NormalJournalDraftStoreCodesV1.ReasonRequired, refused.Code);
        Assert.Equal("reason_required", NormalJournalDraftStoreCodesV1.ReasonRequired);

        var draft = await book.CreateManualDraftAsync(withSupport: false);
        Assert.Equal(Book.SyntheticReason, (await book.DraftRowAsync(draft.Id)).Reason);
        var waiting = await book.ApproveAsync(Checker, draft.Id, "d264c-no-support-manager");
        Assert.Equal(("AwaitingGeneralManager", Book.SyntheticReason), (waiting.Resource!.Status, waiting.Resource.Reason));
    }

    [Fact]
    public async Task FnsD264_C_the_create_route_answers_400_reason_required_and_records_nothing()
    {
        var book = await Book.CreateAsync();
        var draft = book.PrepareDraft(consumer: NormalJournalDraftPublicServiceV1.Consumer, reason: null);
        var command = new NormalJournalPreparedCreateCommandV2(draft.Id, draft.Request.Source.SourceId,
            draft.Request.Dates.TransactionDate, draft.Request.Dates.AccountingDate, draft.Request.Dates.ValueDate, new string('A', 64),
            [.. draft.Request.Lines.Select(line => new NormalJournalPreparedCreateLineV2(line.Account!.Value.AccountId, line.Side, line.Amount!.Value))]);
        await using var scope = book.Open(Preparer);
        var refused = await scope.Lifecycle.CreatePreparedAsync(draft, command, "d264c-create-no-reason");
        Assert.Equal((AccountingApiStatus.Invalid, "reason_required", "reason"), (refused.Status, refused.Code, refused.Field));
        Assert.False(await scope.Db.NormalJournalDrafts.AnyAsync(x => x.Id == draft.Id));
    }

    [Fact]
    public async Task FnsD264_C_a_supported_draft_under_the_limit_posts_without_a_reason_and_the_reason_is_not_on_the_wire()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync(reason: null);
        Assert.Null((await book.DraftRowAsync(draft.Id)).Reason);
        var answer = await book.ApproveAsync(Checker, draft.Id, "d264c-support-manager");
        Assert.Equal((AccountingApiStatus.Ok, "Approved", null), (answer.Status, answer.Resource!.Status, answer.Resource.Reason));
        Assert.DoesNotContain("\"reason\"", System.Text.Json.JsonSerializer.Serialize(answer.Resource,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FnsD264_C_a_supported_draft_above_the_limit_without_a_reason_is_refused_at_the_managers_approval()
    {
        var book = await Book.CreateAsync();
        book.GeneralManagerLimits.Limit = 9.99m;
        var bare = await book.CreateManualDraftAsync(reason: null);
        var refused = await book.ApproveAsync(Checker, bare.Id, "d264c-limit-manager");
        Assert.Equal((AccountingApiStatus.Invalid, NormalJournalDraftStoreCodesV1.ReasonRequired, NormalJournalDraftReasonRulesV1.Field),
            (refused.Status, refused.Code, refused.Field));
        Assert.Equal(((int)NormalJournalDraftStatusV1.Draft, 1L), ((await book.DraftRowAsync(bare.Id)).Status, (await book.DraftRowAsync(bare.Id)).Version));
        Assert.Equal((0, 0), (await book.JournalCountAsync(), await book.NormalGeneralManagerStepCountAsync()));

        var reasoned = await book.CreateManualDraftAsync();
        var waiting = await book.ApproveAsync(Checker, reasoned.Id, "d264c-limit-manager-reasoned");
        Assert.Equal(("AwaitingGeneralManager", Book.SyntheticReason), (waiting.Resource!.Status, waiting.Resource.Reason));
    }

    [Fact]
    public async Task FnsD264_C_the_reason_is_immutable_content_and_is_trimmed_and_bounded()
    {
        var book = await Book.CreateAsync();
        var draft = await book.CreateManualDraftAsync();
        var hash = (await book.DraftRowAsync(draft.Id)).ContentHash;
        await using (var scope = book.Open(Preparer))
        {
            var changed = await Assert.ThrowsAsync<AccountingStoreException>(() => scope.Store.CreateNormalDraftAsync(
                ReplaceSupport(draft, Book.SyntheticSupport).WithReason("SENTETIK baska gerekce"), static _ => Task.CompletedTask, Metadata()));
            Assert.Equal(NormalJournalDraftStoreCodesV1.ContentConflict, changed.Code);
        }
        Assert.Equal(hash, (await book.DraftRowAsync(draft.Id)).ContentHash);

        Assert.True(NormalJournalDraftReasonRulesV1.TryNormalize("  SENTETIK  ", out var trimmed));
        Assert.Equal("SENTETIK", trimmed);
        Assert.True(NormalJournalDraftReasonRulesV1.TryNormalize("   ", out var blank));
        Assert.Null(blank);
        Assert.True(NormalJournalDraftReasonRulesV1.TryNormalize(new string('x', 500), out _));
        Assert.False(NormalJournalDraftReasonRulesV1.TryNormalize(new string('x', 501), out _));
    }
}
