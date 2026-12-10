using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>SENTETIK / NOT_ENV service evidence; does not replace SQL isolation, atomic audit or migration acceptance.</summary>
public sealed class FinancePartyBalanceTransferServiceTests
{
    [Theory]
    [InlineData(false, "none", false)]
    [InlineData(false, "none", true)]
    [InlineData(true, "none", true)]
    [InlineData(true, "none", false)]
    [InlineData(false, "nonmonotonic-economic-date", false)]
    [InlineData(true, "nonmonotonic-economic-date", false)]
    [InlineData(false, "unexplained-source-version", false)]
    public async Task Untouched_native_transfer_chain_preserves_each_economic_beneficiary_and_can_return_to_the_original(bool returnToOriginal, string fault, bool multipleSources)
    {
        await using var run = new Run();
        var id = await run.SeedAsync("100.0100", economicDate: new(2026, 11, 1));
        var ids = new List<Guid> { id };
        if (multipleSources) ids.Add(await run.SeedAsync("100.0100", economicDate: new(2026, 11, 1)));
        var firstRequest = run.Request(await run.PreviewAsync());
        Assert.Equal(CommandOutcome.Succeeded, (await run.Service.RecordAsync(run.Context, new("chain-first"), firstRequest, default)).Outcome);
        var lastParty = returnToOriginal ? run.Party : Guid.NewGuid();
        var lastAccount = returnToOriginal ? run.Account : Guid.NewGuid();
        run.Owner.Proof = run.Owner.Proof with { PredecessorPartyId = run.Successor, PredecessorAccountId = run.SuccessorAccount,
            SuccessorPartyId = lastParty, SuccessorAccountId = lastAccount };
        var selection = new FinancePartyBalanceTransferSelectionV1(run.Successor, run.SuccessorAccount, lastParty, lastAccount);
        var preview = await run.Service.PreviewAuthorizedAsync(run.Context, selection, default);
        Assert.Equal(ReadOutcome.Found, preview.Outcome);
        var secondRequest = firstRequest with { TransferId = Guid.NewGuid(), Selection = selection,
            ExpectedSnapshotVersion = preview.Preview!.SnapshotVersion,
            OccurredOn = fault == "nonmonotonic-economic-date" ? new(2026, 11, 16) : new(2026, 11, 20) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.Service.RecordAsync(run.Context, new("chain-second"), secondRequest, default)).Outcome);
        run.Db.ChangeTracker.Clear();
        if (fault == "unexplained-source-version")
        {
            var changed = await run.Db.OpenItems.SingleAsync(); changed.Version++;
            await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();
        }
        if (fault != "none")
        {
            var company = new CompanyContext(); company.Set(run.Company);
            var refused = await new FinanceOpenItemReadService(run.Db, company, new User(run.Company), new AllowAll())
                .ListAsOfAuthorizedAsync(run.Context, new(2026,11,30), FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Unavailable, refused.Outcome); Assert.Null(refused.Resource);
            return;
        }
        foreach (var (date, party, account) in new[]
        {
            (new DateOnly(2026,11,16), run.Party, run.Account),
            (new DateOnly(2026,11,18), run.Successor, run.SuccessorAccount),
            (new DateOnly(2026,11,20), lastParty, lastAccount),
        })
        {
            var company = new CompanyContext(); company.Set(run.Company);
            var result = await new FinanceOpenItemReadService(run.Db, company, new User(run.Company), new AllowAll())
                .ListAsOfAuthorizedAsync(run.Context, date, FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Found, result.Outcome);
            Assert.Equal(ids.Order(), result.Resource!.Items.Select(item => item.Id).Order());
            Assert.All(result.Resource.Items, item => Assert.Equal((party, account, "100.0100"),
                (item.PartyId, item.CompanyAccountId, item.OutstandingAmount.Money!.Amount)));
        }
        Assert.True((await run.Service.RecordAsync(run.Context, new("chain-second"), secondRequest, default)).Replayed);
        Assert.Equal(2, await run.Db.PartyBalanceTransfers.CountAsync());
        Assert.All(await run.Db.OpenItems.ToArrayAsync(), item => Assert.Equal(3L, item.Version));
    }

    [Fact]
    public async Task First_full_native_transfer_uses_its_explicit_OccurredOn_for_historical_beneficiary_without_rewriting_invoice_or_receipt()
    {
        await using var run = new Run();
        var id = await run.SeedAsync("100.0100", economicDate: new(2026, 11, 1));
        var preview = await run.PreviewAsync(); var request = run.Request(preview);
        var first = await run.Service.RecordAsync(run.Context, new("SENTETIK-dated-transfer"), request, default);
        Assert.Equal(CommandOutcome.Succeeded, first.Outcome);
        run.Db.ChangeTracker.Clear();
        foreach (var (date, party, account) in new[]
        {
            (new DateOnly(2026, 11, 16), run.Party, run.Account),
            (new DateOnly(2026, 11, 17), run.Successor, run.SuccessorAccount),
            (new DateOnly(2026, 12, 1), run.Successor, run.SuccessorAccount),
        })
        {
            var company = new CompanyContext(); company.Set(run.Company);
            var read = await new FinanceOpenItemReadService(run.Db, company, new User(run.Company), new AllowAll())
                .ListAsOfAuthorizedAsync(run.Context, date, FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), default);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            var item = Assert.Single(read.Resource!.Items);
            Assert.Equal((id, party, account, "100.0100"), (item.Id, item.PartyId, item.CompanyAccountId, item.OutstandingAmount.Money!.Amount));
        }
        Assert.Equal(request.OccurredOn, (await run.Db.PartyBalanceTransfers.AsNoTracking().SingleAsync()).OccurredOn);
        var original = await run.Db.OpenItems.AsNoTracking().SingleAsync();
        Assert.Equal((run.Party, run.Account, 2L), (original.PartyId, original.CompanyAccountId, original.Version));
        var replay = await run.Service.RecordAsync(run.Context, new("SENTETIK-dated-transfer"), request, default);
        Assert.True(replay.Replayed);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Resource, FinanceJson.CreateOptions()),
            System.Text.Json.JsonSerializer.Serialize(replay.Resource, FinanceJson.CreateOptions()));
    }

    [Fact]
    public async Task Full_currency_balances_move_once_without_rewriting_documents_or_creating_money_events()
    {
        await using var run = new Run();
        var original = await run.SeedAsync("100.0100");
        await run.SeedAsync("12.3456", Guid.NewGuid());
        var preview = await run.PreviewAsync();
        Assert.Equal(2, preview.Currencies.Count);
        Assert.Equal(2, preview.OpenItemCount);
        var request = run.Request(preview);
        var result = await run.Service.RecordAsync(run.Context, new("SENTETIK-key"), request, default);
        Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
        var replay = await run.Service.RecordAsync(run.Context with { CorrelationId = "SENTETIK-retry" }, new("SENTETIK-key"), request, default);
        Assert.True(replay.Replayed);
        Assert.Equal(run.Context.CorrelationId, result.OriginalCorrelationId);
        Assert.Equal(result.OriginalCorrelationId, replay.OriginalCorrelationId);
        Assert.DoesNotContain("originalCorrelationId", System.Text.Json.JsonSerializer.Serialize(result, FinanceJson.CreateOptions()));
        Assert.Single(await run.Db.PartyBalanceTransfers.ToListAsync());
        Assert.Equal(2, await run.Db.PartyBalanceAssignments.CountAsync());
        Assert.Empty(await run.Db.MoneyEvents.ToListAsync());
        Assert.Empty(await run.Db.OutgoingMoneyEvents.ToListAsync());
        var source = await run.Db.OpenItems.AsNoTracking().SingleAsync(x => x.Id == original);
        Assert.Equal((run.Party, run.Account, "100.0100", "100.0100", 2L),
            (source.PartyId, source.CompanyAccountId, source.OriginalAmountText, source.OutstandingAmountText, source.Version));
        var old = await run.BalanceAsync(run.Party, run.Account);
        Assert.All(old.Currencies, c => Assert.Equal(PartyLedgerBalanceSide.Zero, c.Balance.Side));
        var successor = await run.BalanceAsync(run.Successor, run.SuccessorAccount);
        Assert.Equal("100.0100", successor.Currencies.Single(c => c.CurrencyId == run.Currency).Balance.Amount.Money!.Amount);
        Assert.Single(run.Audit.Events);
        Assert.Equal(FinancePartyBalanceTransferPermissionsV1.Record, run.Audit.Events[0].PermissionCode);
    }

    [Fact]
    public async Task Legacy_receipt_without_correlation_is_replayed_without_inventing_a_retry_correlation()
    {
        await using var run = new Run();
        await run.SeedAsync("10.00");
        var request = run.Request(await run.PreviewAsync());
        var result = await run.Service.RecordAsync(run.Context, new("SENTETIK-current"), request, default);
        var stored = await run.Db.PartyBalanceTransferCommands.SingleAsync();
        // Seed the old JSON shape as an additional historical fixture; immutable command rows are never edited.
        run.Db.PartyBalanceTransferCommands.Add(new FinancePartyBalanceTransferCommandRow
        {
            CompanyId = run.Company, KeyHash = FinanceCommandKeys.Hash("SENTETIK-legacy"), ActorId = stored.ActorId,
            PayloadHash = stored.PayloadHash, ResultJson = System.Text.Json.JsonSerializer.Serialize(result, FinanceJson.CreateOptions()),
        });
        await run.Db.SaveChangesAsync();
        run.Db.ChangeTracker.Clear();
        var replay = await run.Service.RecordAsync(run.Context with { CorrelationId = "SENTETIK-retry" }, new("SENTETIK-legacy"), request, default);
        Assert.Equal(CommandOutcome.Succeeded, replay.Outcome);
        Assert.True(replay.Replayed);
        Assert.Null(replay.OriginalCorrelationId);
        Assert.Single(await run.Db.PartyBalanceTransfers.ToListAsync());
        Assert.Single(run.Audit.Events);
    }

    [Fact]
    public async Task Later_original_document_difference_stays_original_until_another_explicit_transfer()
    {
        await using var run = new Run();
        await run.SeedAsync("100.00");
        var first = await run.PreviewAsync();
        Assert.Equal(CommandOutcome.Succeeded, (await run.Service.RecordAsync(run.Context, new("SENTETIK-first"), run.Request(first), default)).Outcome);
        var correction = await run.SeedAsync("20.00");
        Assert.Equal("20.00", Assert.Single((await run.BalanceAsync(run.Party, run.Account)).Currencies).Balance.Amount.Money!.Amount);
        Assert.Equal("100.00", Assert.Single((await run.BalanceAsync(run.Successor, run.SuccessorAccount)).Currencies).Balance.Amount.Money!.Amount);
        Assert.False(await run.Db.PartyBalanceAssignments.AnyAsync(x => x.SourceId == correction));
        var second = await run.PreviewAsync();
        Assert.Equal("20.00", Assert.Single(second.Currencies).Amount);
        Assert.Equal(CommandOutcome.Succeeded, (await run.Service.RecordAsync(run.Context, new("SENTETIK-second"), run.Request(second), default)).Outcome);
        Assert.Equal("120.00", Assert.Single((await run.BalanceAsync(run.Successor, run.SuccessorAccount)).Currencies).Balance.Amount.Money!.Amount);
    }

    [Fact]
    public async Task Stale_snapshot_changed_legal_link_closed_period_and_missing_evidence_leave_no_voucher()
    {
        await using var run = new Run();
        await run.SeedAsync("100.00");
        var preview = await run.PreviewAsync();
        await run.SeedAsync("1.00");
        Assert.Equal(CommandOutcome.VersionConflict, (await run.Service.RecordAsync(run.Context, new("SENTETIK-stale"), run.Request(preview), default)).Outcome);
        preview = await run.PreviewAsync();
        run.Period.Outcome = RecordPeriodOutcome.NotOpen;
        Assert.Equal(CommandOutcome.ValidationFailed, (await run.Service.RecordAsync(run.Context, new("SENTETIK-period"), run.Request(preview), default)).Outcome);
        run.Period.Outcome = RecordPeriodOutcome.Open;
        run.Evidence.Outcome = ReadOutcome.NotFound;
        Assert.Equal(CommandOutcome.ValidationFailed, (await run.Service.RecordAsync(run.Context, new("SENTETIK-evidence"), run.Request(preview), default)).Outcome);
        run.Evidence.Outcome = ReadOutcome.Found;
        run.Owner.ChangeDuringRecord = true;
        Assert.Equal(CommandOutcome.VersionConflict, (await run.Service.RecordAsync(run.Context, new("SENTETIK-owner"), run.Request(preview), default)).Outcome);
        Assert.Empty(await run.Db.PartyBalanceTransfers.ToListAsync());
        Assert.Empty(await run.Db.PartyBalanceTransferCommands.ToListAsync());
        Assert.Empty(run.Audit.Events);
    }

    [Fact]
    public void Bounded_position_keeps_later_increase_original_and_rejects_spending_the_successors_excess()
    {
        var originalParty = Guid.NewGuid(); var originalAccount = Guid.NewGuid(); var currency = Guid.NewGuid();
        var row = new FinancePartyBalanceAssignmentRow { CompanyId = Guid.NewGuid(), SourceId = Guid.NewGuid(), Kind = 1,
            OriginalPartyId = originalParty, OriginalAccountId = originalAccount, CurrentPartyId = Guid.NewGuid(),
            CurrentAccountId = Guid.NewGuid(), CurrencyId = currency, AvailableAmountText = "100.0000", LastTransferId = Guid.NewGuid(), Version = 1 };
        var positions = new FinanceAllocationPositions(originalParty, originalAccount, currency, "125.0001", [row]);
        Assert.Equal("25.0001", positions.Select(null, null).AvailableAmount);
        var successor = positions.Select(row.CurrentPartyId, row.CurrentAccountId);
        Assert.Throws<FinanceAllocationPolicyException>(() => positions.Spend(successor, "100.0001"));
        Assert.Equal("100.0000", row.AvailableAmountText);
        positions.Spend(successor, "60.0000");
        Assert.Equal("40.0000", row.AvailableAmountText);
        Assert.Equal(2, row.Version);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task An_open_item_with_a_proposed_or_approved_party_offset_is_not_transferred(int offsetStatus)
    {
        // FX-F (review A/B P2): the dated open-item read cannot prove an offset and a transfer together, so the transfer
        // refuses with an explicit code instead of leaving the item's history unreadable.
        await using var run = new Run();
        var id = await run.SeedAsync("100.0100", economicDate: new(2026, 11, 1));
        run.Db.PartyOffsets.Add(new() { Id = Guid.NewGuid(), CompanyId = run.Company, PartyId = run.Party, CompanyAccountId = run.Account,
            CurrencyId = run.Currency, ReceivableOpenItemId = id, PayableOpenItemId = Guid.NewGuid(), AmountText = "1", OccurredOn = new(2026, 11, 5),
            Reason = "SENTETIK", Status = offsetStatus, ProposedBy = "SENTETIK-a", ProposedAtUtc = DateTimeOffset.UnixEpoch,
            DecidedBy = offsetStatus == 2 ? "SENTETIK-b" : null, DecidedAtUtc = offsetStatus == 2 ? DateTimeOffset.UnixEpoch : null, Version = offsetStatus });
        await run.Db.SaveChangesAsync(); run.Db.ChangeTracker.Clear();

        var result = await run.Service.RecordAsync(run.Context, new("offset-held"), run.Request(await run.PreviewAsync()), default);

        Assert.Equal((CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.TransferHasOffset), (result.Outcome, result.Code));
        Assert.Empty(await run.Db.PartyBalanceTransfers.ToArrayAsync());
    }

    private sealed class Run : IAsyncDisposable
    {
        public Guid Company { get; } = Guid.NewGuid();
        public Guid Party { get; } = Guid.NewGuid();
        public Guid Account { get; } = Guid.NewGuid();
        public Guid Successor { get; } = Guid.NewGuid();
        public Guid SuccessorAccount { get; } = Guid.NewGuid();
        public Guid Currency { get; } = Guid.NewGuid();
        public FinanceDbContext Db { get; }
        public FinanceContext Context { get; }
        public FinancePartyBalanceTransferServiceV1 Service { get; }
        public PartyLedgerService Ledger { get; }
        public OwnerPort Owner { get; }
        public EvidencePort Evidence { get; } = new();
        public PeriodPort Period { get; } = new();
        public Collector Audit { get; } = new();
        public Run()
        {
            var company = new CompanyContext(); company.Set(Company);
            var user = new User(Company);
            Db = new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, company);
            Context = new(Company, user.UserId, "SENTETIK-correlation", null);
            var permissions = new AllowAll();
            Ledger = new(Db, company, user, permissions);
            Owner = new(new(Company, Party, Account, "2", "2", "SENTETIK-P", "SENTETIK eski", Successor, SuccessorAccount,
                "1", "1", "SENTETIK-S", "SENTETIK yeni", FinancePartyBalanceTransferLinkKindV1.Succession,
                new(2026, 11, 17), "SENTETIK hukuki dayanak", DateTimeOffset.UnixEpoch));
            Service = new(Db, company, user, permissions, Owner, Evidence, Ledger, Period, Audit,
                new(FinancePartyBalanceTransferPermissionsV1.Record, ["SENTETIK-YETKI"], "Web"), TimeProvider.System);
        }
        public async Task<Guid> SeedAsync(string amount, Guid? currency = null, DateOnly? economicDate = null)
        {
            var id = Guid.NewGuid();
            Db.OpenItems.Add(new() { Id = id, CompanyId = Company, Direction = FinanceOpenItemDirectionCodes.Receivable,
                SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
                PartyId = Party, CompanyAccountId = Account, CurrencyId = currency ?? Currency,
                OriginalAmountText = amount, OutstandingAmountText = amount, Status = FinanceOpenItemStatuses.Open, Version = 1, EconomicDate = economicDate,
                CreatedBy = Context.ActorId, UpdatedBy = Context.ActorId, CreatedAtUtc = DateTimeOffset.UnixEpoch, UpdatedAtUtc = DateTimeOffset.UnixEpoch });
            await Db.SaveChangesAsync(); Db.ChangeTracker.Clear(); return id;
        }
        public async Task<FinancePartyBalanceTransferPreviewV1> PreviewAsync() =>
            (await Service.PreviewAuthorizedAsync(Context, new(Party, Account, Successor, SuccessorAccount), default)).Preview!;
        public RecordFinancePartyBalanceTransferV1 Request(FinancePartyBalanceTransferPreviewV1 preview) =>
            new(Guid.NewGuid(), new(Party, Account, Successor, SuccessorAccount), preview.SnapshotVersion,
                new(2026, 11, 17), "SENTETIK hukuki devir", new(Guid.NewGuid(), 1, new string('b', 64)));
        public async Task<PartyBalanceView> BalanceAsync(Guid party, Guid account) =>
            (await Ledger.SummarizeAuthorizedAsync(Context, new(party, account), default)).Balance!;
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
    private sealed class User(Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true; public string UserId => "SENTETIK-actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid id) => id == company;
    }
    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.NotEqual(Guid.Empty, context.CompanyId); Assert.Equal("SENTETIK-actor", context.ActorId);
            // Explicit synthetic metadata+amount image for the actual owner read; no generic action fallback.
            return Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                PermissionDecision.Allowed, PermissionDecision.Allowed));
        }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? id, CancellationToken token) => Task.FromResult(PermissionDecision.Allowed);
    }
    private sealed class OwnerPort(FinancePartyBalanceTransferOwnerProofV1 proof) : IFinancePartyBalanceTransferOwnerPortV1
    {
        public bool ChangeDuringRecord { get; set; }
        public FinancePartyBalanceTransferOwnerProofV1 Proof { get; set; } = proof;
        private int changingReads;
        public Task<FinancePartyBalanceTransferOwnerAnswerV1> ReadAsync(FinanceContext context, Guid a, Guid b, Guid c, Guid d, CancellationToken token) =>
            Task.FromResult(new FinancePartyBalanceTransferOwnerAnswerV1(FinancePartyBalanceTransferOwnerOutcomeV1.Available,
                ChangeDuringRecord && ++changingReads > 1 ? Proof with { SuccessorAccountVersion = "2" } : Proof));
    }
    private sealed class EvidencePort : IFinancePartyBalanceTransferEvidencePortV1
    {
        public ReadOutcome Outcome { get; set; } = ReadOutcome.Found;
        public Task<ReadOutcome> CheckAsync(FinanceContext context, FinancePartyBalanceTransferOwnerProofV1 owner,
            FinancePartyBalanceTransferEvidenceV1 evidence, CancellationToken token) => Task.FromResult(Outcome);
    }
    private sealed class PeriodPort : IFinanceRecordPeriodRule
    {
        public RecordPeriodOutcome Outcome { get; set; } = RecordPeriodOutcome.Open;
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken token) => Task.FromResult(new RecordPeriodAnswer(Outcome, null));
    }
    private sealed class Collector : IAuditEventCollector
    {
        public List<AuditEventDraft> Events { get; } = [];
        public void Enqueue(AuditEventDraft item) => Events.Add(item);
    }
}
