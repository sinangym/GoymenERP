using System.Globalization;
using GoymenERP.Api.WorkRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using GoymenERP.Modules.Work.Infrastructure.Delegations;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

// WRK-03 slice 3: the General Manager decides from the Onaylarım row through the owner's actual General Manager services over
// a controlled protocol port and the in-memory Accounting model. These cases do not prove relational rollback or HTTP.
public sealed class WorkGeneralManagerJournalDecisionHostTests
{
    private static readonly Guid Company = Guid.Parse("ac5d0000-0000-4000-8000-000000000001"), Id = Guid.Parse("ac5d0000-0000-4000-8000-000000000002"),
        GeneralManager = Guid.Parse("ac5d0000-0000-4000-8000-000000000003"), Maker = Guid.Parse("ac5d0000-0000-4000-8000-000000000004"),
        Manager = Guid.Parse("ac5d0000-0000-4000-8000-000000000005"), SourceJournal = Guid.Parse("ac5d0000-0000-4000-8000-000000000006"),
        Period = Guid.Parse("ac5d0000-0000-4000-8000-000000000007"), Currency = Guid.Parse("ac5d0000-0000-4000-8000-000000000008"),
        Source = Guid.Parse("ac5d0000-0000-4000-8000-000000000009");
    private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero), ManagerAt = At.AddHours(1);
    private const string Key = "general-manager-work-original", Correlation = "SENTETIK-general-manager-work", Total = "1250.5";

    public static TheoryData<string> Kinds => new() { WorkDecisionHostV1.JournalReversalGeneralManager, WorkDecisionHostV1.NormalJournalDraftGeneralManager };

    [Theory] [MemberData(nameof(Kinds))]
    public async Task Preview_shows_the_owner_amount_source_and_first_approver_of_the_certified_cycle(string kind)
    {
        using var rig = new Rig(kind); var preview = await rig.Preview();
        Assert.Equal((true, "2", true, (bool?)true, false), (preview.Pending, preview.SourceVersion, preview.RejectionSupported,
            preview.ApprovalSupported, preview.ApprovalReasonRequired));
        var human = Assert.IsType<WorkGeneralManagerJournalDecisionPreviewV1>(preview.GeneralManagerJournal);
        Assert.Equal((Id, 2, Total, Currency, "TRY"), (human.RecordId, human.Version, human.TotalDebit, human.CurrencyId, human.CurrencyCode));
        Assert.Equal((Maker, Manager, ManagerAt), (human.ProposedBy, human.FirstApprovedBy, human.FirstApprovedAtUtc));
        Assert.Equal(kind == WorkDecisionHostV1.JournalReversalGeneralManager ? SourceJournal : Source, human.SourceDocumentId);
        Assert.Equal(kind == WorkDecisionHostV1.JournalReversalGeneralManager ? "GeneralReversal" : "NormalJournalDraft", human.RecordKind);
        Assert.Equal((true, (string?)null, (string?)null), (human.CanDecide, human.CannotDecideReason, human.LockoutReason));
        Assert.Equal(0, rig.Port.Decisions);
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task Approval_calls_the_owner_command_once_posts_one_journal_and_the_same_key_replays_it(string kind)
    {
        using var rig = new Rig(kind);
        var first = await rig.Decide();
        Assert.Equal(("Approved", false, Correlation), (first.State, first.Replayed, first.OriginalCorrelationId));
        Assert.Equal((1, 1, Key), (rig.Port.Decisions, rig.Port.Journals, rig.Port.Key));
        Assert.Equal(GeneralManager, rig.Port.DecidedBy);
        var terminal = await rig.Preview();
        Assert.Equal((false, "3", false), (terminal.Pending, terminal.SourceVersion, terminal.RejectionSupported));
        Assert.Null(terminal.GeneralManagerJournal);
        var replay = await rig.Decide();
        Assert.Equal(("Approved", true, Correlation), (replay.State, replay.Replayed, replay.OriginalCorrelationId));
        Assert.Equal((1, 1), (rig.Port.Decisions, rig.Port.Journals));
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task Rejection_with_a_reason_writes_no_journal_and_replays_while_a_changed_body_under_the_same_key_conflicts(string kind)
    {
        using var rig = new Rig(kind); var reject = rig.Request with { Approve = false, Reason = "SENTETIK genel mudur reddi" };
        var first = await rig.Decide(reject);
        Assert.Equal(("Rejected", false), (first.State, first.Replayed));
        Assert.Equal((1, 0, "SENTETIK genel mudur reddi"), (rig.Port.Decisions, rig.Port.Journals, rig.Port.Reason));
        var replay = await rig.Decide(reject);
        Assert.Equal(("Rejected", true, first.OriginalCorrelationId), (replay.State, replay.Replayed, replay.OriginalCorrelationId));
        var changed = await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide(reject with { Reason = "SENTETIK baska gerekce" }));
        Assert.Equal(409, changed.Status); Assert.Equal(1, rig.Port.Decisions);
    }

    [Theory]
    [InlineData("accounting.journal-reversal-general-manager.v1", null)] [InlineData("accounting.journal-reversal-general-manager.v1", " ")]
    [InlineData("accounting.journal-reversal-general-manager.v1", " padded")] [InlineData("accounting.normal-journal-draft-general-manager.v1", null)]
    [InlineData("accounting.normal-journal-draft-general-manager.v1", "")]
    public async Task Rejection_without_a_clean_reason_and_approval_with_one_never_reach_the_owner(string kind, string? reason)
    {
        using var rig = new Rig(kind);
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide(rig.Request with { Approve = false, Reason = reason }));
        Assert.Equal((400, "work_decision_invalid"), (error.Status, error.Code));
        Assert.Equal(400, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide(rig.Request with { Reason = "SENTETIK not" }))).Status);
        Assert.Equal(400, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide(rig.Request with { NormalJournalDraft = new(Period) }))).Status);
        Assert.Equal(0, rig.Port.Decisions);
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task A_stale_expected_version_is_the_owner_version_conflict(string kind)
    {
        using var rig = new Rig(kind);
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide(rig.Request with { ExpectedVersion = "1" }));
        Assert.Equal(409, error.Status); Assert.Equal(0, rig.Port.Decisions);
    }

    [Theory]
    [InlineData("accounting.journal-reversal-general-manager.v1", "first_approver")] [InlineData("accounting.journal-reversal-general-manager.v1", "proposer")]
    [InlineData("accounting.normal-journal-draft-general-manager.v1", "first_approver")] [InlineData("accounting.normal-journal-draft-general-manager.v1", "proposer")]
    public async Task An_excluded_person_reads_CanDecide_false_with_the_code_and_gets_the_coded_422(string kind, string role)
    {
        using var rig = new Rig(kind); rig.User.Actor = role == "first_approver" ? Manager : Maker;
        var human = (await rig.Preview()).GeneralManagerJournal!;
        Assert.Equal((false, "excluded_actor:" + role), (human.CanDecide, human.CannotDecideReason));
        var error = await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide());
        Assert.Equal(422, error.Status);
        Assert.Equal(kind == WorkDecisionHostV1.JournalReversalGeneralManager ? AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired
            : NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, error.Code);
        Assert.Equal(422, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            rig.Decide(rig.Request with { Approve = false, Reason = "SENTETIK kendi reddi" }))).Status);
        Assert.Equal(0, rig.Port.Decisions);
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task A_preview_of_another_cycle_or_a_broken_owner_answer_fails_closed(string kind)
    {
        using var rig = new Rig(kind);
        rig.Port.ListChange = item => item with { ManagerApprovedAtUtc = ManagerAt.AddMinutes(5) };
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        rig.Port.ListChange = item => item with { CanDecide = false, CannotDecideReason = "excluded_actor:somebody" };
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        rig.Port.ListChange = item => item with { Version = 3 };
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        rig.Port.ListChange = null; rig.Port.Listed = false;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
    }

    [Fact]
    public async Task A_kln_d17_actor_of_the_source_journal_is_refused_with_403_and_never_reaches_the_owner()
    {
        using var rig = new Rig(WorkDecisionHostV1.JournalReversalGeneralManager, sourceActor: GeneralManager);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide())).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            rig.Decide(rig.Request with { Approve = false, Reason = "SENTETIK kln-d17 reddi" }))).Status);
        Assert.Equal(0, rig.Port.Decisions);
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task An_excluded_first_approver_the_owner_calls_decidable_gets_503_and_the_owner_never_decides(string kind)
    {
        using var rig = new Rig(kind); rig.User.Actor = Manager;
        // An inconsistent owner: its list calls the first approver decidable and its command would not refuse them.
        rig.Port.ListChange = item => item with { CanDecide = true, CannotDecideReason = null };
        rig.Port.IgnoreExclusions = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide())).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() =>
            rig.Decide(rig.Request with { Approve = false, Reason = "SENTETIK tutarsiz sahip" }))).Status);
        Assert.Equal((0, 0), (rig.Port.Decisions, rig.Port.Journals));
    }

    [Theory] [MemberData(nameof(Kinds))]
    public async Task An_owner_answer_decided_by_the_first_approver_is_refused_with_503(string kind)
    {
        using var rig = new Rig(kind); rig.User.Actor = Manager;
        // The list is consistent (CanDecide false with the code) but the command decides anyway: the answer's decider is the
        // certified first approver, which the host refuses for both kinds.
        rig.Port.IgnoreExclusions = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Decide())).Status);
        Assert.Equal((1, Manager), (rig.Port.Decisions, rig.Port.DecidedBy));
    }

    [Fact]
    public async Task A_record_that_never_reached_the_General_Manager_is_not_found_and_a_missing_owner_is_unavailable()
    {
        using var rig = new Rig(WorkDecisionHostV1.JournalReversalGeneralManager, withStep: false);
        Assert.Equal(404, (await Assert.ThrowsAsync<WorkDecisionException>(() => rig.Preview())).Status);
        using var absent = new Rig(WorkDecisionHostV1.NormalJournalDraftGeneralManager, injectOwner: false);
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => absent.Preview())).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<WorkDecisionException>(() => absent.Decide())).Status);
        Assert.Equal(0, absent.Port.Decisions);
    }

    [Fact]
    public async Task The_reversal_row_links_the_proposal_detail_route_and_the_draft_row_its_draft()
    {
        using var reversal = new Rig(WorkDecisionHostV1.JournalReversalGeneralManager);
        using var draft = new Rig(WorkDecisionHostV1.NormalJournalDraftGeneralManager);
        var context = new WorkInboxSourceContextV1(Company, GeneralManager.ToString("D"), Correlation, null);
        Assert.Equal("/muhasebe/genel-mudur-ters-kayit-onaylari",
            (await reversal.Source.ReadDecisionAsync(context, Id, default))!.Item.Link);
        Assert.Equal("/muhasebe/normal-fisler/" + Id.ToString("D"), (await draft.Source.ReadDecisionAsync(context, Id, default))!.Item.Link);
    }

    private sealed class Rig : IDisposable
    {
        public MutableCompany Company { get; } = new(); public MutableUser User { get; } = new(); public Authority Authority { get; } = new();
        public Delegations Delegations { get; } = new(); public ProtocolPort Port { get; } public IWorkApprovalDecisionSourceV1 Source { get; }
        public WorkDecisionHostV1 Host { get; } private readonly AccountingDbContext db; private readonly string kind;
        public Rig(string kind, bool injectOwner = true, bool withStep = true, Guid? sourceActor = null)
        {
            this.kind = kind; Company.Set(WorkGeneralManagerJournalDecisionHostTests.Company);
            var correlation = new CorrelationContext(); correlation.Set(Correlation, null, "Web", null, null);
            var execution = new WorkDecisionExecutionFenceV1(); var authority = new WorkDecisionAuthorityV1(Authority, execution);
            db = new(new DbContextOptionsBuilder<AccountingDbContext>().UseInMemoryDatabase("gm-work-" + Guid.NewGuid()).Options, Company);
            Port = new(db, kind == WorkDecisionHostV1.JournalReversalGeneralManager); Port.Seed(withStep, sourceActor);
            var list = new AccountingFinanceRejectionServiceV1(Port, Port, authority, Company, User, correlation);
            var fence = new AccountingWorkInboxFence(Company, User, authority);
            if (kind == WorkDecisionHostV1.JournalReversalGeneralManager)
            {
                var owner = new AccountingJournalReversalServiceV1(Port, Port, authority, Company, User, correlation, new FixedTime(), Port);
                Source = new AccountingJournalReversalGeneralManagerWorkInboxSourceV1(db, fence);
                Host = new(Company, User, correlation, authority, [Source], Delegations, execution, null!, null!,
                    accountingJournalReversals: injectOwner ? owner : null, generalManagerJournals: injectOwner ? list : null,
                    delegationLeases: new SyntheticWorkDecisionDelegationLeaseFactoryV1(Delegations, () => Delegations.Live));
            }
            else
            {
                var binding = new NormalJournalPermissionBindingV1();
                var owner = new NormalJournalDraftServiceV1(Port, Port, new(binding, authority, Company, User), binding, authority, Company,
                    User, correlation, new SyntheticDraftSourceHoldPort(_ => NormalJournalDraftSourceStateV1.Unavailable));
                Source = new AccountingNormalJournalDraftGeneralManagerWorkInboxSourceV1(db, fence);
                Host = new(Company, User, correlation, authority, [Source], Delegations, execution, null!, null!,
                    normalJournalDrafts: injectOwner ? owner : null, generalManagerJournals: injectOwner ? list : null,
                    delegationLeases: new SyntheticWorkDecisionDelegationLeaseFactoryV1(Delegations, () => Delegations.Live));
            }
        }
        public WorkDecisionRequestV1 Request => new("2", true, null);
        public Task<WorkDecisionPreviewV1> Preview() => Host.PreviewAsync(kind, Id, default);
        public Task<WorkDecisionResultV1> Decide(WorkDecisionRequestV1? request = null) => Host.DecideAsync(kind, Id, request ?? Request, Key, default);
        public void Dispose() => db.Dispose();
    }

    /// <summary>The owner's stores for the General Manager commands and list, over the same in-memory rows the source reads.</summary>
    private sealed class ProtocolPort(AccountingDbContext db, bool reversal) : IAccountingJournalReversalProposalStoreV1,
        IAccountingJournalReversalGeneralManagerStoreV1, IAccountingNormalJournalDraftStore, IAccountingNormalJournalDraftGeneralManagerStoreV1,
        IAccountingFinanceRejectionStoreV1, IAccountingCommandLog
    {
        public List<AccountingCommandRecord> Commands { get; } = []; public int Decisions, Journals; public string? Key, Reason;
        public Guid? DecidedBy; public bool Listed = true, IgnoreExclusions;
        public Func<AccountingJournalReversalAwaitingGeneralManagerItemV1, AccountingJournalReversalAwaitingGeneralManagerItemV1>? ListChange;
        private static readonly PostingRequest Posting = new("SENTETIK", "SENTETIK-message", Id, new(Company, Source, "SENTETIK-purpose"), "rule-1",
            Currency, new(new(2026, 12, 22), new(2026, 12, 22), null, At),
            [new("debit", new AccountRef(Company, Guid.NewGuid()), PostingSide.Debit, 1250.5m), new("credit", new AccountRef(Company, Guid.NewGuid()), PostingSide.Credit, 1250.5m)]);

        public void Seed(bool withStep, Guid? sourceActor = null)
        {
            // KLN-D17: a finalized source voucher of the source journal whose invoice was cancelled names its source actor.
            if (sourceActor is { } actor)
            {
                var voucher = new AccountingSourceDocumentVoucherDraftRow { CompanyId = Company, Id = SourceJournal, DocumentKind = "sales-invoice",
                    SourceDocumentId = Source, InvoiceId = Guid.Parse("ac5d0000-0000-4000-8000-00000000000a"), FinalizedVersion = 1,
                    SourceActorId = actor, CurrencyId = Currency, DocumentDate = new(2026, 12, 22), PeriodId = Period, MappingVersion = 1,
                    Status = 2, JournalId = SourceJournal, ApprovedBy = Maker, ApprovedAtUtc = At, Version = 2, CreatedAtUtc = At, UpdatedAtUtc = At };
                db.SourceDocumentVoucherDrafts.Add(voucher);
                db.SourceInvoiceCancellations.Add(new() { CompanyId = Company, CancellationId = Guid.Parse("ac5d0000-0000-4000-8000-00000000000b"),
                    DocumentKind = voucher.DocumentKind, SourceDocumentId = voucher.SourceDocumentId, InvoiceId = voucher.InvoiceId,
                    FinalizedVersion = voucher.FinalizedVersion, CancelledBy = Maker, CancelledAtUtc = At, Reason = "SENTETIK iptal",
                    RequestHash = new string('A', 64), CorrelationId = "SENTETIK", RecordedAtUtc = At });
            }
            if (reversal)
            {
                db.JournalReversalProposals.Add(new() { Id = Id, CompanyId = Company, SourceJournalId = SourceJournal, PeriodId = Period,
                    TransactionDate = new(2026, 12, 22), AccountingDate = new(2026, 12, 22), Reason = "SENTETIK ters kayit gerekcesi",
                    ProposedByUserId = Maker, ProposedAtUtc = At, Status = (int)AccountingJournalReversalProposalStatusV1.AwaitingGeneralManager, Version = 2 });
                // Without its step the proposal is a manager-stage record (status kept: the source reads the step first).
                if (withStep) db.JournalReversalGeneralManagerSteps.Add(new() { CompanyId = Company, ProposalId = Id, ManagerApprovedBy = Manager,
                    ManagerApprovedAtUtc = ManagerAt, LimitTl = 1000m, LimitVersion = 1, JournalIsTurkishLira = true, TotalDebit = 1250.5m,
                    Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting });
            }
            else
            {
                db.NormalJournalDrafts.Add(new() { Id = Id, CompanyId = Company, Status = (int)NormalJournalDraftStatusV1.AwaitingGeneralManager,
                    Version = 2, ContentHash = new string('A', 64), PreparedByUserId = Maker, PreparedAtUtc = At, Consumer = "SENTETIK",
                    MessageId = "SENTETIK-message", SourceId = Source, PostingPurpose = "SENTETIK-purpose", CurrencyId = Currency });
                db.NormalJournalDraftGeneralManagerSteps.Add(new() { CompanyId = Company, DraftId = Id, ManagerApprovedBy = Manager,
                    ManagerApprovedAtUtc = ManagerAt, PeriodId = Period, LimitTl = 1000m, LimitVersion = 1, JournalIsTurkishLira = true,
                    TotalDebit = 1250.5m, Status = (int)AccountingGeneralManagerStepStatusV1.Awaiting });
            }
            db.SaveChanges();
        }

        // FNS-D238 list: the step's stored facts and the store's exclusion codes (the same sets the commands refuse).
        public Task<AccountingJournalReversalAwaitingGeneralManagerListV1> ListAwaitingGeneralManagerAsync(Guid actorId, CancellationToken token = default)
        {
            var items = new List<AccountingJournalReversalAwaitingGeneralManagerItemV1>();
            if (Listed && reversal && db.JournalReversalProposals.Single() is { Status: 4 } p)
            {
                var step = db.JournalReversalGeneralManagerSteps.Single();
                var excluded = AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actorId, AccountingStore.GeneralReversalDeciders(p.ProposedByUserId, step.ManagerApprovedBy));
                items.Add(new("GeneralReversal", p.Id, p.Version, p.AccountingDate, p.TransactionDate, Total, Currency, p.Reason, p.ProposedByUserId,
                    step.ManagerApprovedBy, step.ManagerApprovedAtUtc, null, excluded is null, "TRY", excluded));
            }
            if (Listed && !reversal && db.NormalJournalDrafts.Single() is { Status: 4 } d)
            {
                var step = db.NormalJournalDraftGeneralManagerSteps.Single();
                var excluded = AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actorId, AccountingStore.NormalDraftDeciders(d.PreparedByUserId, step.ManagerApprovedBy));
                items.Add(new("NormalJournalDraft", d.Id, (int)d.Version, new(2026, 12, 22), new(2026, 12, 22), Total, d.CurrencyId, null, d.PreparedByUserId,
                    step.ManagerApprovedBy, step.ManagerApprovedAtUtc, null, excluded is null, "TRY", excluded));
            }
            return Task.FromResult(new AccountingJournalReversalAwaitingGeneralManagerListV1(Company, [.. items.Select(item => ListChange?.Invoke(item) ?? item)]));
        }

        public Task<AccountingJournalReversalProposalV1> ApproveAsGeneralManagerAsync(Guid proposalId, int expectedVersion, Guid generalManagerId,
            Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) =>
            DecideReversalAsync(proposalId, expectedVersion, null, generalManagerId, fence, metadata, token);
        public Task<AccountingJournalReversalProposalV1> RejectAsGeneralManagerAsync(Guid proposalId, int expectedVersion, string reason,
            Guid generalManagerId, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) =>
            DecideReversalAsync(proposalId, expectedVersion, reason, generalManagerId, fence, metadata, token);
        private async Task<AccountingJournalReversalProposalV1> DecideReversalAsync(Guid id, int expected, string? reason, Guid actor,
            Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token)
        {
            var row = db.JournalReversalProposals.Single(x => x.Id == id); var step = db.JournalReversalGeneralManagerSteps.Single(x => x.ProposalId == id);
            if (row.Version != expected) throw new AccountingVersionConflictException(expected, row.Version);
            if (!IgnoreExclusions && AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actor, AccountingStore.GeneralReversalDeciders(row.ProposedByUserId, step.ManagerApprovedBy)) is { } code)
                throw new AccountingJournalReversalPolicyExceptionV1(AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired, code);
            await fence(token);
            var now = At.AddHours(2);
            (row.Status, row.Version, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionReason) =
                ((int)(reason is null ? AccountingJournalReversalProposalStatusV1.Approved : AccountingJournalReversalProposalStatusV1.Rejected), expected + 1, actor, now, reason);
            if (reason is null) { row.ReversalJournalId = Guid.NewGuid(); Journals++; }
            (step.Status, step.DecidedBy, step.DecidedAtUtc, step.DecisionReason) =
                ((int)(reason is null ? AccountingGeneralManagerStepStatusV1.Approved : AccountingGeneralManagerStepStatusV1.Rejected), actor, now, reason);
            await db.SaveChangesAsync(token);
            var record = new AccountingJournalReversalProposalV1(row.Id, row.CompanyId, row.SourceJournalId, row.ReversalJournalId, row.PeriodId,
                row.TransactionDate, row.AccountingDate, row.ValueDate, row.Reason, row.ProposedByUserId, row.ProposedAtUtc,
                (AccountingJournalReversalProposalStatusV1)row.Status, row.DecidedByUserId, row.DecidedAtUtc, row.DecisionReason, row.Version);
            (Decisions, Key, Reason, DecidedBy) = (Decisions + 1, metadata.IdempotencyKey, reason, actor);
            Commands.Add(metadata.Completion!(record)); return record;
        }

        public Task<NormalJournalDraftGeneralManagerDecisionRecordV1> ApproveNormalDraftAsGeneralManagerAsync(Guid draftId, long expectedVersion,
            Guid generalManagerId, Func<CancellationToken, Task> fence, Func<NormalJournalDraftRecordV1, CancellationToken, Task> beforePosting,
            AccountingCommandMetadata metadata, CancellationToken token = default) =>
            DecideDraftAsync(draftId, expectedVersion, null, generalManagerId, fence, metadata, token);
        public Task<NormalJournalDraftGeneralManagerDecisionRecordV1> RejectNormalDraftAsGeneralManagerAsync(Guid draftId, long expectedVersion,
            string reason, Guid generalManagerId, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) =>
            DecideDraftAsync(draftId, expectedVersion, reason, generalManagerId, fence, metadata, token);
        private async Task<NormalJournalDraftGeneralManagerDecisionRecordV1> DecideDraftAsync(Guid id, long expected, string? reason, Guid actor,
            Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token)
        {
            var row = db.NormalJournalDrafts.Single(x => x.Id == id); var step = db.NormalJournalDraftGeneralManagerSteps.Single(x => x.DraftId == id);
            if (row.Version != expected) throw new AccountingVersionConflictException(expected, row.Version);
            if (!IgnoreExclusions && AccountingJournalReversalDecisionEligibilityV1.ExcludedAs(actor, AccountingStore.NormalDraftDeciders(row.PreparedByUserId, step.ManagerApprovedBy)) is { } code)
                throw new NormalJournalDraftExcludedActorException(code);
            await fence(token);
            var now = At.AddHours(2);
            (row.Status, row.Version) = ((int)(reason is null ? NormalJournalDraftStatusV1.Approved : NormalJournalDraftStatusV1.Rejected), expected + 1);
            if (reason is null) { (row.ApprovedByUserId, row.ApprovedAtUtc, row.PeriodId, row.PostedJournalId) = (actor, now, step.PeriodId, id); Journals++; }
            (step.Status, step.DecidedBy, step.DecidedAtUtc, step.DecisionReason) =
                ((int)(reason is null ? AccountingGeneralManagerStepStatusV1.Approved : AccountingGeneralManagerStepStatusV1.Rejected), actor, now, reason);
            await db.SaveChangesAsync(token);
            var record = new NormalJournalDraftRecordV1(row.Id, row.CompanyId, row.Version, (NormalJournalDraftStatusV1)row.Status, row.PreparedByUserId,
                row.PreparedAtUtc, row.ApprovedByUserId, row.ApprovedAtUtc, row.PeriodId, row.PostedJournalId, "plan-1", new string('A', 64), Maker, At,
                Maker, At, Posting);
            var decided = new NormalJournalDraftGeneralManagerDecisionRecordV1(record, new(((AccountingGeneralManagerStepStatusV1)step.Status).ToString(),
                step.ManagerApprovedBy, step.ManagerApprovedAtUtc, step.PeriodId, "1000", step.LimitVersion, true, Total, step.DecidedBy,
                step.DecidedAtUtc, step.DecisionReason));
            (Decisions, Key, Reason, DecidedBy) = (Decisions + 1, metadata.IdempotencyKey, reason, actor);
            Commands.Add(metadata.Completion!(decided)); return decided;
        }

        public Task<AccountingCommandRecord?> FindCommandAsync(string name, string key, CancellationToken token = default) =>
            Task.FromResult(Commands.SingleOrDefault(x => x.CommandName == name && x.IdempotencyKeyHash == key));
        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken token = default) { Commands.Add(record); return Task.CompletedTask; }
        // The normal draft service reads the draft again only for the AG-078 source re-check, which this synthetic draft is out of.
        public Task<NormalJournalDraftRecordV1?> FindNormalDraftAsync(Guid id, CancellationToken token = default) => Task.FromResult<NormalJournalDraftRecordV1?>(null);
        public Task<AccountingJournalReversalProposalV1?> FindAsync(Guid id, CancellationToken token = default) => throw new InvalidOperationException("No manager read");
        public Task<(AccountingJournalReversalProposalV1 Proposal, AccountingWriteOutcome Outcome)> CreateAsync(AccountingJournalReversalProposalV1 proposal,
            Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException("No propose");
        public Task<AccountingJournalReversalProposalV1> ApproveAndReverseAsync(Guid id, int version, Guid actor, Func<CancellationToken, Task> fence,
            AccountingCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException("No manager approval");
        public Task<(NormalJournalDraftRecordV1 Record, AccountingWriteOutcome Outcome)> CreateNormalDraftAsync(NormalJournalDraftV1 draft,
            Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException("No create");
        public Task<NormalJournalDraftRecordV1> ApproveAndPostNormalDraftAsync(Guid id, long expected, Guid period, Guid actor, Func<CancellationToken, Task> fence,
            AccountingCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException("No manager approval");
        public Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListFinanceRejectionsAsync(CancellationToken token = default) => throw new InvalidOperationException();
        public Task<AccountingFinanceRejectionViewV1> ProposeFinanceRejectionReversalAsync(Guid eventId, ProposeAccountingFinanceRejectionReversalV1 request,
            Guid actorId, Func<CancellationToken, Task> fence, AccountingCommandMetadata metadata, CancellationToken token = default) => throw new InvalidOperationException();
        public Task<AccountingFinanceRejectionReversalCandidatesV1?> ListFinanceRejectionReversalCandidatesAsync(Guid eventId, CancellationToken token = default) =>
            throw new InvalidOperationException();
    }

    private sealed class MutableCompany : ICompanyContext
    { public bool IsResolved => CompanyId != Guid.Empty; public Guid CompanyId { get; private set; } public void Set(Guid id) => CompanyId = id; }
    private sealed class MutableUser : ICurrentUser
    { public Guid Actor = GeneralManager; public bool IsAuthenticated => true; public string UserId => Actor.ToString("D"); public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company }; public bool CanAccessCompany(Guid id) => AllowedCompanyIds.Contains(id); }
    private sealed class Authority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid company, CancellationToken token = default)
        {
            // The one existing decision permission of the General Manager step; no other permission is asked.
            Assert.Equal(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove, permission);
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }
    private sealed class Delegations : IWorkDelegationReaderV1
    { public bool Live = true; public Task<WorkDelegationViewV1?> FindForActorAsync(Guid id, WorkInboxItemV1 item, CancellationToken token = default) => Task.FromResult<WorkDelegationViewV1?>(null); }
    private sealed class FixedTime : TimeProvider { public override DateTimeOffset GetUtcNow() => At.AddHours(2); }
}
