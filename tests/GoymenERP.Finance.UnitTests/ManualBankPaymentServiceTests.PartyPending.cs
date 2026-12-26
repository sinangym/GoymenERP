using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// KIM-D64 (AG-034) SENTETIK / NOT_ENV: beside a pending cari IBAN change the Cari panel lists the party's manual payments that
/// are prepared or approved but not yet recorded. The read is the payment list's own (same permission and fences) narrowed to
/// one party; it changes nothing.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    [Fact]
    public async Task AG034_a_partys_unrecorded_payments_are_listed_while_recorded_ones_and_other_parties_are_not()
    {
        await using var run = await Run.StartAsync();
        ManualBankPaymentCommandResult draft, approvedDraft, recordedDraft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("pending-draft"), Draft(), CancellationToken.None);
            approvedDraft = await maker.Service.DraftSaveAsync(maker.Context, Key("pending-approved"), Draft(), CancellationToken.None);
            recordedDraft = await maker.Service.DraftSaveAsync(maker.Context, Key("pending-recorded"), Draft(), CancellationToken.None);
        }

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            await checker.Service.ApproveAsync(checker.Context, Key("pending-approve-1"),
                new ApproveManualBankPaymentRequest(approvedDraft.Resource!.Id, approvedDraft.Resource.Version), CancellationToken.None);
            var approved = await checker.Service.ApproveAsync(checker.Context, Key("pending-approve-2"),
                new ApproveManualBankPaymentRequest(recordedDraft.Resource!.Id, recordedDraft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Service.RecordAsync(checker.Context, Key("pending-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, BankResultConfirmed: true),
                CancellationToken.None)).Outcome);
        }

        await using (var reader = run.Scope("reader", new AllowAll()))
        {
            var listed = await reader.PartyPending.ListUnrecordedForPartyAsync(reader.Context, Party, null, CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, listed.Outcome);
            Assert.Equal(new[] { approvedDraft.Resource.Id, draft.Resource!.Id }.Order(),
                listed.Resource!.Items.Select(x => x.Id).Order());
            Assert.All(listed.Resource.Items, x => Assert.NotEqual(ManualBankPaymentStatus.Recorded, x.Status));
            Assert.Empty((await reader.PartyPending.ListUnrecordedForPartyAsync(reader.Context, Guid.NewGuid(), null,
                CancellationToken.None)).Resource!.Items);
            Assert.Equal(ReadOutcome.NotFound, (await reader.PartyPending.ListUnrecordedForPartyAsync(reader.Context, Guid.Empty,
                null, CancellationToken.None)).Outcome);
        }

        await using (var denied = run.Scope("reader", new FixedPermission(PermissionDecision.Denied)))
        {
            var refused = await denied.PartyPending.ListUnrecordedForPartyAsync(denied.Context, Party, null, CancellationToken.None);
            Assert.Equal(ReadOutcome.Denied, refused.Outcome);
            Assert.Null(refused.Resource);
        }
    }
}
