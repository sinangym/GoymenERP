using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>Q-19: the opening gate inside the normal draft approval (after the policy check, before the store).</summary>
public sealed partial class NormalJournalDraftLifecycleV1Tests
{
    [Fact]
    public async Task An_opening_gate_refusal_is_a_409_with_its_code_and_records_neither_a_journal_nor_a_command()
    {
        var store = new MemoryStore(OpeningRecord());
        var gate = new OpeningGate(AccountingOpeningJournalCodesV1.SubledgerDifference);
        var service = Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate);

        var result = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-difference");
        var again = await service.ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-difference");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference), (result.Status, result.Code));
        Assert.False(again.IsReplay);
        Assert.Equal((0, 2), (store.Approvals, gate.Calls));
        Assert.Null(await store.FindCommandAsync(NormalJournalCommandNamesV1.ApproveDraft,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("opening-difference")))));
    }

    [Fact]
    public async Task A_clear_opening_gate_lets_the_approval_post_and_a_non_opening_draft_never_asks_the_gate()
    {
        var opening = new MemoryStore(OpeningRecord());
        var clear = new OpeningGate(null);
        // kural (K-114): the opening journal goes to the General Manager at any amount, so the approver here holds the
        // General Manager's name as well; only the opening gate could stop it.
        var approved = await Service(opening, new ApproverAndGeneralManagerAuthority(), clear)
            .ApproveAsync(opening.Record.Id, 1, Guid.NewGuid(), "opening-clear");

        // Prepared by another user, so only the opening gate could stop it.
        var normal = new MemoryStore(Record() with { PreparedByUserId = Guid.Parse("a0000000-0000-4000-8000-0000000000b2") });
        var untouched = new OpeningGate(AccountingOpeningJournalCodesV1.SubledgerDifference);
        var other = await Service(normal, new PermissionAuthority(create: Granted(), approve: Granted()), untouched)
            .ApproveAsync(normal.Record.Id, 1, Guid.NewGuid(), "normal-clear");

        // Read twice: before the stock fence and under it.
        Assert.Equal((AccountingApiStatus.Ok, 1, 2), (approved.Status, opening.Approvals, clear.Calls));
        Assert.Equal((AccountingApiStatus.Ok, 0), (other.Status, untouched.Calls));
    }

    [Fact]
    public async Task An_opening_draft_is_not_approved_without_a_gate_and_the_policy_runs_first()
    {
        var store = new MemoryStore(OpeningRecord());
        var withoutGate = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()))
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-no-gate");
        var gate = new OpeningGate(null);
        var denied = await Service(store, new PermissionAuthority(create: Granted(), approve: PermissionScope.Denied), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-denied");
        var stale = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate)
            .ApproveAsync(store.Record.Id, 9, Guid.NewGuid(), "opening-stale");

        Assert.Equal(AccountingApiStatus.Unavailable, withoutGate.Status);
        Assert.Equal(AccountingApiStatus.Denied, denied.Status);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.VersionConflict), (stale.Status, stale.Code));
        Assert.Equal((0, 0), (store.Approvals, gate.Calls));
    }

    [Fact]
    public async Task The_preparer_of_an_opening_draft_is_refused_with_403_before_the_gate_reads_anything()
    {
        var store = new MemoryStore(OpeningRecord() with { PreparedByUserId = Actor });
        var gate = new OpeningGate(null);

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-self");

        Assert.Equal((AccountingApiStatus.Denied, 0, 0), (result.Status, store.Approvals, gate.Calls));
    }

    [Fact]
    public async Task The_409_names_what_stops_the_opening_and_shows_figures_only_with_the_reconciliation_read_name()
    {
        var store = new MemoryStore(OpeningRecord());
        var gate = new OpeningGate(AccountingOpeningJournalCodesV1.ControlAccountMissing)
        {
            Lines = [DifferenceLine()],
            Gaps = [MissingBank()],
        };

        var reader = await Service(store, new ReadAwareAuthority(read: true), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-reader");
        var blind = await Service(store, new ReadAwareAuthority(read: false), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-blind");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.ControlAccountMissing), (reader.Status, reader.Code));
        var shown = reader.OpeningRefusal!;
        Assert.True(shown.FiguresVisible);
        Assert.Equal([AccountingOpeningJournalCodesV1.ControlAccountMissing], shown.Refusals);
        Assert.Equal(
            [
                new AccountingOpeningJournalRefusalItemV1(AccountingSubledgerKindsV1.Party, AccountingSubledgerReconciliationStatusesV1.Difference,
                    null, null, Lira, "-1000", "-999.99", "-0.01", null, null),
                new AccountingOpeningJournalRefusalItemV1(AccountingSubledgerKindsV1.Bank,
                    AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, BankScope, "SENTETIK banka", Lira, null, "250", null,
                    null, null),
            ],
            shown.Items);

        // Without accounting.subledger-reconciliation.read: the same refusal, each item only its kind and status, no amount.
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.ControlAccountMissing), (blind.Status, blind.Code));
        var hidden = blind.OpeningRefusal!;
        Assert.False(hidden.FiguresVisible);
        Assert.Equal(
            [
                AccountingOpeningJournalRefusalItemV1.KindAndStatus(AccountingSubledgerKindsV1.Party,
                    AccountingSubledgerReconciliationStatusesV1.Difference),
                AccountingOpeningJournalRefusalItemV1.KindAndStatus(AccountingSubledgerKindsV1.Bank,
                    AccountingOpeningJournalGapStatusesV1.ControlAccountMissing),
            ],
            hidden.Items);
        Assert.All(hidden.Items, item => Assert.Equal(
            (null, null, null, null, null, (string?)null),
            (item.ScopeId, item.ScopeName, item.CurrencyId, item.TrialBalance, item.Subledger, item.Difference)));
        Assert.Equal(0, store.Approvals);

        // The refusal never enters the command log's canonical answer.
        Assert.DoesNotContain("openingRefusal", System.Text.Json.JsonSerializer.Serialize(reader,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_unreadable_inventory_answers_503_and_records_nothing()
    {
        var store = new MemoryStore(OpeningRecord());
        var gate = new OpeningGate(AccountingOpeningJournalCodesV1.StockMovementUnavailable);

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-inventory-down");

        Assert.Equal((AccountingApiStatus.Unavailable, null, 0), (result.Status, result.OpeningRefusal, store.Approvals));
    }

    [Fact]
    public async Task Whoever_chose_a_stock_purpose_cannot_approve_the_opening_and_an_unreadable_split_answers_503()
    {
        // YOL-D151 rule (1): P chose a purpose, Q prepared the draft, P approves → the same 403 as the preparer; nothing posts.
        var store = new MemoryStore(OpeningRecord());
        var chooser = new OpeningGate(null) { Choosers = [Actor] };
        var split = new OpeningGate(AccountingOpeningJournalCodesV1.StockGroupUnavailable);

        var refused = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), chooser)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-chooser");
        var unavailable = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), split)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-split-down");

        Assert.Equal((AccountingApiStatus.Denied, 1, 0), (refused.Status, chooser.Calls, store.Approvals));
        Assert.Equal((AccountingApiStatus.Unavailable, null), (unavailable.Status, unavailable.OpeningRefusal));
        Assert.Null(await store.FindCommandAsync(NormalJournalCommandNamesV1.ApproveDraft,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("opening-chooser")))));
    }

    [Fact]
    public async Task The_stock_fence_is_re_read_after_the_gate_and_released_only_after_the_approval_saved()
    {
        var store = new MemoryStore(OpeningRecord());
        var gate = new OpeningGate(null) { Lines = [StockLine("1000000")] };
        var fence = new StockFence(store, AccountingOpeningStockFenceStatusesV1.Held, 0, 1000000m);

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate, fence)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-fenced");

        Assert.Equal((AccountingApiStatus.Ok, 1, 2, 1), (result.Status, store.Approvals, gate.Calls, fence.Entered));
        // Entered before the store approved, released after it: no stock write could commit in between.
        Assert.Equal((0, 1), (fence.ApprovalsWhenEntered, fence.ApprovalsWhenReleased));
    }

    [Fact]
    public async Task A_movement_or_a_kurus_of_stock_value_seen_by_the_fence_stops_the_approval_with_a_409_and_records_nothing()
    {
        var moved = new MemoryStore(OpeningRecord());
        var movedFence = new StockFence(moved, AccountingOpeningStockFenceStatusesV1.Held, 1, 1000000m);
        var movement = await Service(moved, new PermissionAuthority(create: Granted(), approve: Granted()),
                new OpeningGate(null) { Lines = [StockLine("1000000")] }, movedFence)
            .ApproveAsync(moved.Record.Id, 1, Guid.NewGuid(), "opening-moved");

        var valued = new MemoryStore(OpeningRecord());
        var valuedFence = new StockFence(valued, AccountingOpeningStockFenceStatusesV1.Held, 0, 999999.99m);
        var value = await Service(valued, new ReadAwareAuthority(read: true),
                new OpeningGate(null) { Lines = [StockLine("1000000")] }, valuedFence)
            .ApproveAsync(valued.Record.Id, 1, Guid.NewGuid(), "opening-valued");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.StockMovementExists, 0, 1),
            (movement.Status, movement.Code, moved.Approvals, movedFence.Released));
        Assert.Equal((AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference, 0, 1),
            (value.Status, value.Code, valued.Approvals, valuedFence.Released));
        var item = Assert.Single(value.OpeningRefusal!.Items);
        Assert.Equal((AccountingSubledgerKindsV1.Stock, AccountingSubledgerReconciliationStatusesV1.Difference, "999999.99", "0.01"),
            (item.SubledgerKind, item.Status, item.Subledger, item.Difference));
        Assert.Null(await moved.FindCommandAsync(NormalJournalCommandNamesV1.ApproveDraft,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("opening-moved")))));
    }

    /// <summary>
    /// The second read under the fence: the split of an unchanged total, a refusal of its own (a Finance balance moved) or an unreadable owner
    /// each stop the approval; the fence is released and nothing is recorded.
    /// </summary>
    [Theory]
    [InlineData("split", AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference)]
    [InlineData("quantity", AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference)]
    [InlineData("account", AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference)]
    [InlineData("finance", AccountingApiStatus.Conflict, AccountingOpeningJournalCodesV1.SubledgerDifference)]
    [InlineData("unreadable", AccountingApiStatus.Unavailable, null)]
    [InlineData("chooser", AccountingApiStatus.Denied, null)]
    public async Task A_change_the_second_read_under_the_fence_sees_stops_the_approval(string change, AccountingApiStatus status, string? code)
    {
        var store = new MemoryStore(OpeningRecord());
        var fence = new StockFence(store, AccountingOpeningStockFenceStatusesV1.Held, 0, 1000000m);
        var account = Guid.NewGuid();
        AccountingOpeningJournalStockCodeV1 Code(string code, string amount, string kg, Guid on) =>
            new(code, amount, AccountingOpeningStockPurposesV1.Resale, on, "153", AccountingOpeningStockCodeStatusesV1.Assigned, null, kg, 0, []);
        var gate = new OpeningGate(null)
        {
            Lines = [StockLine("1000000")],
            Codes = [Code("SYN-A", "800000", "8000", account), Code("SYN-B", "200000", "2000", account)],
            Second = check => change switch
            {
                "split" => check with { StockCodes = [Code("SYN-A", "799900", "8000", account), Code("SYN-B", "200100", "2000", account)] },
                "quantity" => check with { StockCodes = [Code("SYN-A", "800000", "7999", account), Code("SYN-B", "200000", "2001", account)] },
                "account" => check with { StockCodes = [Code("SYN-A", "800000", "8000", Guid.NewGuid()), Code("SYN-B", "200000", "2000", account)] },
                "finance" => check with { CanApprove = false, Refusals = [AccountingOpeningJournalCodesV1.SubledgerDifference], Lines = [DifferenceLine()] },
                "unreadable" => check with { CanApprove = false, Refusals = [AccountingOpeningJournalCodesV1.StockGroupUnavailable] },
                _ => check with { StockPurposeChooserIds = [Actor] },
            },
        };

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate, fence)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-second-read");

        Assert.Equal((status, 0, 2, 1), (result.Status, store.Approvals, gate.Calls, fence.Released));
        if (code is not null) Assert.Equal(code, result.Code);
    }

    [Fact]
    public async Task A_fence_that_is_not_held_or_missing_answers_503_and_records_nothing()
    {
        var store = new MemoryStore(OpeningRecord());
        var notHeld = new StockFence(store, AccountingOpeningStockFenceStatusesV1.Unavailable, 0, null);
        var unavailable = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()),
                new OpeningGate(null), notHeld)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-unheld");
        var missing = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()),
                new OpeningGate(null), withoutFence: true)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-no-fence");

        Assert.Equal((AccountingApiStatus.Unavailable, null, 0), (unavailable.Status, unavailable.OpeningRefusal, store.Approvals));
        Assert.Equal((AccountingApiStatus.Unavailable, 1), (missing.Status, notHeld.Released));
    }

    [Fact]
    public async Task An_opening_approval_whose_key_lock_is_refused_as_a_deadlock_victim_answers_409_and_records_nothing()
    {
        // inceleme: sp_getapplock answers -3 on the original-key read; the owned runner aborts, its replay-only pass
        // finds no winner under the key and answers the typed 409. The gate never runs, nothing posts, no command is kept.
        var store = new MemoryStore(OpeningRecord()) { KeyLockRefusals = 1 };
        var gate = new OpeningGate(null);

        var result = await Service(store, new PermissionAuthority(create: Granted(), approve: Granted()), gate)
            .ApproveAsync(store.Record.Id, 1, Guid.NewGuid(), "opening-key-lock-victim");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingStoreCodes.ConcurrentChange, false),
            (result.Status, result.Code, result.IsReplay));
        Assert.Null(result.OpeningRefusal);
        Assert.Equal((0, 0, 0, 2), (store.Approvals, store.Completions, gate.Calls, store.KeyReads));
        Assert.Equal((NormalJournalDraftStatusV1.Draft, (Guid?)null), (store.Record.Status, store.Record.PostedJournalId));
        Assert.Null(await store.FindCommandAsync(NormalJournalCommandNamesV1.ApproveDraft,
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("opening-key-lock-victim")))));
    }

    private static readonly Guid Lira = Guid.Parse("a0000000-0000-4000-8000-0000000000c1");
    private static readonly Guid BankScope = Guid.Parse("a0000000-0000-4000-8000-0000000000c2");

    private static AccountingSubledgerReconciliationLineV1 DifferenceLine() =>
        new(AccountingSubledgerKindsV1.Party, null, Lira, [Guid.NewGuid()], ["120.SENTETIK"], "-1000", "-999.99", "-0.01",
            AccountingSubledgerReconciliationStatusesV1.Difference, null, AccountingSubledgerValuationBasesV1.AsOf, null, null, null);

    private static AccountingOpeningJournalGapV1 MissingBank() =>
        new(AccountingSubledgerKindsV1.Bank, BankScope, "SENTETIK banka", Lira, "250",
            AccountingOpeningJournalGapStatusesV1.ControlAccountMissing, null, null, null);

    private static AccountingSubledgerReconciliationLineV1 StockLine(string value) =>
        new(AccountingSubledgerKindsV1.Stock, null, OpeningRecord().Request.CurrencyId, [Guid.NewGuid()], ["150.SENTETIK"], value,
            value, "0", AccountingSubledgerReconciliationStatusesV1.Equal, null, AccountingSubledgerValuationBasesV1.Current, null,
            null, null);

    /// <summary>A synthetic fence: what it answers, and how many approvals the store had when it was entered and released.</summary>
    private sealed class StockFence(MemoryStore store, string status, int movements, decimal? value) : IAccountingOpeningStockFencePortV1
    {
        public MemoryStore Store { get; } = store;

        public int Entered { get; private set; }

        public int Released { get; private set; }

        public int ApprovalsWhenEntered { get; private set; } = -1;

        public int ApprovalsWhenReleased { get; private set; } = -1;

        public Task<IAccountingOpeningStockFenceV1> EnterAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Equal(Company, companyId);
            Entered++;
            ApprovalsWhenEntered = Store.Approvals;
            var balances = value is { } amount ? new[] { new AccountingSubledgerBalanceV1(OpeningRecord().Request.CurrencyId, amount) } : [];
            return Task.FromResult<IAccountingOpeningStockFenceV1>(new Handle(this,
                new AccountingOpeningStockFenceAnswerV1(status, movements, balances)));
        }

        private sealed class Handle(StockFence owner, AccountingOpeningStockFenceAnswerV1 answer) : IAccountingOpeningStockFenceV1
        {
            public AccountingOpeningStockFenceAnswerV1 Answer { get; } = answer;

            public ValueTask DisposeAsync()
            {
                owner.Released++;
                owner.ApprovalsWhenReleased = owner.Store.Approvals;
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>Grants the draft approval and the General Manager's approval; every other name is denied.</summary>
    private sealed class ApproverAndGeneralManagerAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(permission is NormalJournalPermissionNamesV1.DraftApprove
                or AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove
                ? Granted()
                : PermissionScope.Denied);
    }

    private sealed class ReadAwareAuthority(bool read) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(permission == AccountingSubledgerReconciliationPermissionNamesV1.Read && !read
                ? PermissionScope.Denied
                : Granted());
    }

    private static NormalJournalDraftServiceV1 Service(MemoryStore store, IErpAuthorityRevalidationService authority,
        IAccountingOpeningJournalGateV1? gate, IAccountingOpeningStockFencePortV1? fence = null, bool withoutFence = false,
        IAccountingOpeningReleaseLockV1? release = null, bool withoutRelease = false)
    {
        var company = new CompanyContext();
        company.Set(Company);
        var user = new FixedUser();
        var binding = new NormalJournalPermissionBindingV1();
        return new NormalJournalDraftServiceV1(store, store, new NormalJournalDraftApprovalPolicyV1(binding, authority, company, user),
            binding, authority, company, user, new FixedCorrelation(), new SyntheticSourceHold(NormalJournalDraftSourceStateV1.Stands), gate,
            withoutFence ? null : fence ?? new StockFence(store, AccountingOpeningStockFenceStatusesV1.Held, 0, null),
            withoutRelease ? null : release ?? new ReleaseLock(true));
    }

    private sealed class ReleaseLock(bool granted) : IAccountingOpeningReleaseLockV1
    {
        public Task<bool> HoldAsync(Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult(granted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_opening_is_not_approved_without_the_release_fence(bool missing)
    {
        var record = OpeningRecord();
        var store = new MemoryStore(record);
        var service = Service(store, new ReadAwareAuthority(true), new OpeningGate(null), release: new ReleaseLock(false), withoutRelease: missing);

        var answer = await service.ApproveAsync(record.Id, 1, Guid.NewGuid(), "opening-release");

        Assert.Equal((AccountingApiStatus.Unavailable, 0), (answer.Status, store.Approvals));
    }

    private static NormalJournalDraftRecordV1 OpeningRecord()
    {
        var record = Record();
        return record with
        {
            PreparedByUserId = Guid.Parse("a0000000-0000-4000-8000-0000000000b2"),
            Request = record.Request with
            {
                Source = new SourceReference(record.CompanyId, record.Request.Source.SourceId, AccountingOpeningJournalV1.PostingPurpose),
            },
        };
    }

    private sealed class OpeningGate(string? refusal) : IAccountingOpeningJournalGateV1
    {
        public int Calls { get; private set; }

        public IReadOnlyList<AccountingSubledgerReconciliationLineV1> Lines { get; init; } = [];

        public IReadOnlyList<AccountingOpeningJournalGapV1> Gaps { get; init; } = [];

        public IReadOnlyList<Guid> Choosers { get; init; } = [];

        public IReadOnlyList<AccountingOpeningJournalStockCodeV1> Codes { get; init; } = [];

        public Func<AccountingOpeningJournalCheckV1, AccountingOpeningJournalCheckV1>? Second { get; init; }

        public Task<IReadOnlyList<AccountingSubledgerReconciliationLineV1>> CompareAfterPostingAsync(Guid companyId,
            AccountingOpeningJournalPostedRowV1 posted, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AccountingOpeningJournalCheckV1> CheckAsync(Guid companyId, NormalJournalDraftRecordV1 draft,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            Assert.Equal(Company, companyId);
            var check = new AccountingOpeningJournalCheckV1(draft.Id, draft.Version, draft.Request.Source.SourceId,
                draft.Request.CurrencyId, draft.Request.Dates.AccountingDate, refusal is null, refusal is null ? [] : [refusal], null,
                new AccountingOpeningStockMovementAnswerV1(AccountingOpeningStockMovementStatusesV1.None, 0, null, null), Lines,
                Gaps, [], [], DateTimeOffset.UnixEpoch, Codes, [], Choosers);
            return Task.FromResult(Calls == 2 && Second is { } second ? second(check) : check);
        }
    }
}
