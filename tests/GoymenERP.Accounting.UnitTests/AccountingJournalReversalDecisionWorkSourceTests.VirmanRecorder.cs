using GoymenERP.Modules.Settings.Application.Contracts.V1;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using GoymenERP.Modules.Finance.Contracts;
using Kit = GoymenERP.Accounting.UnitTests.AccountingWorkInboxTestKit;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D248: the person who recorded a cash transfer in Finance never approves its virman journal. The
/// recorder is the received Finance fact (no new column); both Onaylarım kinds (the Accounting Manager's normal draft and the
/// General Manager step) name the recorder among the excluded deciders, so the follow-up reminders skip them too. SYNTHETIC rows.
/// </summary>
public sealed partial class AccountingJournalReversalDecisionWorkSourceTests
{
    private static readonly Guid VirmanRecorder = Guid.Parse("0e000000-0000-4000-8000-00000000d248");

    [Fact]
    public void FNS_D248_the_recorder_is_read_from_the_received_finance_source()
    {
        var transfer = Guid.NewGuid();
        var row = VirmanRecorderSources.Row(Kit.Company, transfer, VirmanRecorder.ToString("D"));
        Assert.Equal(new AccountingStore.CashTransferRecorderV1(true, VirmanRecorder), AccountingStore.CashTransferRecorder(transfer, [row]));
        // proje kuralı (S26c): a virman without a received source is unavailable, never "no recorder".
        Assert.Equal(new AccountingStore.CashTransferRecorderV1(false, null), AccountingStore.CashTransferRecorder(transfer, []));
        Assert.False(AccountingStore.CashTransferRecorder(Guid.NewGuid(), [row]).Available);
        row.SourceJson += " ";
        Assert.False(AccountingStore.CashTransferRecorder(transfer, [row]).Available);
    }

    [Fact]
    public async Task FNS_D248_the_general_manager_virman_item_excludes_the_finance_recorder_on_the_screen_and_the_follow_up()
    {
        await using var kit = new Kit();
        var virman = AwaitingDraft(Kit.Start);
        virman.PostingPurpose = FinanceNormalJournalRulePlanV1.CashTransferPurpose;
        var manual = AwaitingDraft(Kit.Start.AddMinutes(-30));
        var managerAt = Kit.Start.AddHours(1).ToUniversalTime();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(virman, manual);
            db.NormalJournalDraftGeneralManagerSteps.AddRange(DraftGmStep(virman.Id, managerAt), DraftGmStep(manual.Id, managerAt.AddMinutes(5)));
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, virman.SourceId, VirmanRecorder.ToString("D")));
        });
        var fence = kit.Fence(authority: new Kit.FixedAuthority(true, true));
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([virman.Id, manual.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal([GeneralManagerStepManager.ToString("D"), VirmanRecorder.ToString("D")], followUp.Items![0].ExcludedDeciders);
        Assert.True(followUp.Items[0].Excludes(VirmanRecorder.ToString("D")));
        // Party/manual drafts keep exactly today's exclusions.
        Assert.Equal([GeneralManagerStepManager.ToString("D")], followUp.Items[1].ExcludedDeciders);
    }

    /// <summary>
    /// inceleme: one virman whose recorder source cannot be read no longer makes the General Manager's Onaylarım list
    /// unavailable. Its row stays listed beside the two good rows (screen = follow-up), and its decision read is unavailable (the
    /// Work host answers 503); the good rows keep their exclusions and decision reads.
    /// </summary>
    [Theory]
    [InlineData("SENTETIK-not-a-person")]
    [InlineData("second-recorder")]
    [InlineData("no-source")]
    public async Task FNS_D248_a_general_manager_virman_whose_recorder_cannot_be_read_stays_listed_and_only_its_decision_is_unavailable(string scenario)
    {
        await using var kit = new Kit();
        var bad = AwaitingDraft(Kit.Start);
        bad.PostingPurpose = FinanceNormalJournalRulePlanV1.CashTransferPurpose;
        var goodVirman = AwaitingDraft(Kit.Start.AddMinutes(1));
        goodVirman.PostingPurpose = FinanceNormalJournalRulePlanV1.CashTransferPurpose;
        var manual = AwaitingDraft(Kit.Start.AddMinutes(2));
        var managerAt = Kit.Start.AddHours(1).ToUniversalTime();
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(bad, goodVirman, manual);
            db.NormalJournalDraftGeneralManagerSteps.AddRange(DraftGmStep(bad.Id, managerAt), DraftGmStep(goodVirman.Id, managerAt.AddMinutes(1)),
                DraftGmStep(manual.Id, managerAt.AddMinutes(2)));
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, goodVirman.SourceId, VirmanRecorder.ToString("D")));
            if (scenario != "no-source")
                db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, bad.SourceId,
                    scenario == "second-recorder" ? VirmanRecorder.ToString("D") : scenario));
            if (scenario == "second-recorder")
                db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, bad.SourceId, Guid.NewGuid().ToString("D"), "2"));
        });
        var fence = kit.Fence(authority: new Kit.FixedAuthority(true, true));
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([bad.Id, goodVirman.Id, manual.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal([GeneralManagerStepManager.ToString("D")], followUp.Items![0].ExcludedDeciders);
        Assert.Equal([GeneralManagerStepManager.ToString("D"), VirmanRecorder.ToString("D")], followUp.Items[1].ExcludedDeciders);
        Assert.Equal([GeneralManagerStepManager.ToString("D")], followUp.Items[2].ExcludedDeciders);
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.ReadDecisionAsync(Kit.Context(), bad.Id, default));
        Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(Kit.Context(), goodVirman.Id, default));
        Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(Kit.Context(), manual.Id, default));
    }

    [Fact]
    public async Task FNS_D248_the_manager_virman_item_excludes_the_finance_recorder_and_other_drafts_are_unchanged()
    {
        await using var kit = new Kit();
        var virman = AwaitingDraft(Kit.Start);
        (virman.Status, virman.Version, virman.PostingPurpose) =
            ((int)NormalJournalDraftStatusV1.Draft, 1, FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var ownVirman = AwaitingDraft(Kit.Start.AddMinutes(5));
        (ownVirman.Status, ownVirman.Version, ownVirman.PostingPurpose) =
            ((int)NormalJournalDraftStatusV1.Draft, 1, FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var other = AwaitingDraft(Kit.Start.AddMinutes(10));
        (other.Status, other.Version) = ((int)NormalJournalDraftStatusV1.Draft, 1);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(virman, ownVirman, other);
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, virman.SourceId, VirmanRecorder.ToString("D")));
            // The preparer also recorded this transfer: they stay the maker only (no duplicate exclusion).
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, ownVirman.SourceId, Kit.Maker.ToString("D")));
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([virman.Id, ownVirman.Id, other.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Equal([VirmanRecorder.ToString("D")], followUp.Items![0].ExcludedDeciders);
        Assert.True(followUp.Items[0].Excludes(VirmanRecorder.ToString("D")));
        Assert.False(followUp.Items[0].Excludes(Kit.CallerText));
        Assert.Null(followUp.Items[1].ExcludedDeciders);
        Assert.Null(followUp.Items[2].ExcludedDeciders);
    }

    /// <summary>
    /// inceleme: a manager virman whose recorder source cannot be read stays listed beside the good rows (screen = follow-up)
    /// with no recorder to exclude; its decision read is unavailable (NormalJournalDraftApprovalRaceV1Tests: 503, nothing posted).
    /// </summary>
    [Fact]
    public async Task FNS_D248_a_manager_virman_without_a_readable_recorder_stays_listed_beside_the_good_rows()
    {
        await using var kit = new Kit();
        var unreceived = AwaitingDraft(Kit.Start);
        (unreceived.Status, unreceived.Version, unreceived.PostingPurpose) =
            ((int)NormalJournalDraftStatusV1.Draft, 1, FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var virman = AwaitingDraft(Kit.Start.AddMinutes(1));
        (virman.Status, virman.Version, virman.PostingPurpose) =
            ((int)NormalJournalDraftStatusV1.Draft, 1, FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var other = AwaitingDraft(Kit.Start.AddMinutes(2));
        (other.Status, other.Version) = ((int)NormalJournalDraftStatusV1.Draft, 1);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(unreceived, virman, other);
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, virman.SourceId, VirmanRecorder.ToString("D")));
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([unreceived.Id, virman.Id, other.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.Null(followUp.Items![0].ExcludedDeciders);
        Assert.Equal([VirmanRecorder.ToString("D")], followUp.Items[1].ExcludedDeciders);
        Assert.Null(followUp.Items[2].ExcludedDeciders);
    }

    /// <summary>
    /// inceleme + FNS-D259: one valid TL draft beside one sourceless virman and one USD virman (a foreign draft that waits on the
    /// TL brake) keeps the whole manager page and its follow-up (reminders): every row is listed and screen = follow-up.
    /// </summary>
    [Fact]
    public async Task Review_D_P2_a_sourceless_and_a_USD_virman_do_not_drop_the_manager_page_or_its_follow_up()
    {
        await using var kit = new Kit();
        var valid = AwaitingDraft(Kit.Start);
        (valid.Status, valid.Version) = ((int)NormalJournalDraftStatusV1.Draft, 1);
        var sourceless = AwaitingDraft(Kit.Start.AddMinutes(1));
        (sourceless.Status, sourceless.Version, sourceless.PostingPurpose) =
            ((int)NormalJournalDraftStatusV1.Draft, 1, FinanceNormalJournalRulePlanV1.CashTransferPurpose);
        var usd = AwaitingDraft(Kit.Start.AddMinutes(2));
        (usd.Status, usd.Version, usd.PostingPurpose, usd.CurrencyId) = ((int)NormalJournalDraftStatusV1.Draft, 1,
            FinanceNormalJournalRulePlanV1.CashTransferPurpose, SettingsCurrencyIdentitiesV1.UnitedStatesDollar);
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(valid, sourceless, usd);
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, usd.SourceId, VirmanRecorder.ToString("D")));
        });
        var fence = kit.Fence();
        var source = new AccountingNormalJournalDraftWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([valid.Id, sourceless.Id, usd.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.All(followUp.Items!, item => Assert.Equal(Kit.Maker.ToString("D"), item.PreparedBy));
        // The manager decision itself (valid posts once, sourceless answers Unavailable) is NormalJournalDraftApprovalRaceV1Tests'.
    }

    /// <summary>inceleme + FNS-D259 on the General Manager list: the same three rows keep the page and its follow-up.</summary>
    [Fact]
    public async Task Review_D_P2_a_sourceless_and_a_USD_virman_do_not_drop_the_general_manager_page_or_its_follow_up()
    {
        await using var kit = new Kit();
        var valid = AwaitingDraft(Kit.Start);
        var sourceless = AwaitingDraft(Kit.Start.AddMinutes(1));
        sourceless.PostingPurpose = FinanceNormalJournalRulePlanV1.CashTransferPurpose;
        var usd = AwaitingDraft(Kit.Start.AddMinutes(2));
        (usd.PostingPurpose, usd.CurrencyId) = (FinanceNormalJournalRulePlanV1.CashTransferPurpose, SettingsCurrencyIdentitiesV1.UnitedStatesDollar);
        var managerAt = Kit.Start.AddHours(1).ToUniversalTime();
        var usdStep = DraftGmStep(usd.Id, managerAt.AddMinutes(2));
        usdStep.JournalIsTurkishLira = false;
        await kit.SeedAsync(Kit.Company, db =>
        {
            db.NormalJournalDrafts.AddRange(valid, sourceless, usd);
            db.NormalJournalDraftGeneralManagerSteps.AddRange(DraftGmStep(valid.Id, managerAt), DraftGmStep(sourceless.Id, managerAt.AddMinutes(1)),
                usdStep);
            db.FinanceJournalSources.Add(VirmanRecorderSources.Row(Kit.Company, usd.SourceId, VirmanRecorder.ToString("D")));
        });
        var fence = kit.Fence(authority: new Kit.FixedAuthority(true, true));
        var source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(kit.Db, fence);

        var screen = await source.ListPendingAsync(Kit.Context(), 10, default);
        var followUp = await source.ListPendingForFollowUpAsync(Kit.Company, 10, default);

        AccountingWorkInboxFollowUpAssert.SameAsScreen(screen, followUp);
        Assert.Equal([valid.Id, sourceless.Id, usd.Id], followUp.Items!.Select(item => item.ItemId));
        Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionAsync(Kit.Context(), valid.Id, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => source.ReadDecisionAsync(Kit.Context(), sourceless.Id, default));
    }
}

/// <summary>A received Finance virman source (the stored <c>FinanceJournalSources</c> fact) naming its recorder; SYNTHETIC.</summary>
internal static class VirmanRecorderSources
{
    public static FinanceJournalSourceRow Row(Guid company, Guid transferId, string recordedBy, string version = "1")
    {
        var currency = Guid.Parse("7a000000-0000-4000-8000-0000000d2480");
        var at = DateTimeOffset.Parse("2026-11-20T08:00:00Z");
        var view = new CashTransferView(transferId, company,
            new CashTransferPreparation(CashTransferKind.SameCurrency, CashTransferAccountKind.Bank, Guid.NewGuid(),
                new MoneyText("10.00", currency), new ProfileReference("SENTETIK-profile", "1"), CashTransferAccountKind.Cash,
                Guid.NewGuid(), new MoneyText("10.00", currency), new ProfileReference("SENTETIK-profile", "1"), null,
                new DateOnly(2026, 11, 20), null, null, null),
            recordedBy, at, true, version);
        var eventId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new FinanceCashTransferRecordedV1(eventId, view), FinanceJson.CreateOptions());
        return new FinanceJournalSourceRow
        {
            Id = eventId, CompanyId = company, SourceId = transferId, SourceKind = NormalJournalSourceKindsV1.RecordedCashTransfer,
            SourceVersion = version, CurrencyId = currency, AmountText = "10.00", OwnerProfileId = "SENTETIK-profile",
            OwnerProfileVersion = "1", OccurredOn = new DateOnly(2026, 11, 20), RecordedAtUtc = at, ReceivedAtUtc = at,
            SourceHash = AccountingInventoryCostSourceValidationV1.Sha256(json), SourceJson = json,
        };
    }
}
