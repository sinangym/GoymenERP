using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Purchasing.UnitTests;

public sealed partial class PurchaseSupplierReturnInvoiceTests
{
    private const string Prepare = PurchaseSupplierReturnInvoicePermissionNamesV1.Prepare;
    private const string Approve = PurchaseSupplierReturnInvoicePermissionNamesV1.Approve;
    private const string Finish = PurchaseSupplierReturnInvoicePermissionNamesV1.Finalize;

    private static PurchasingCommandMetadata Meta(string key) => new("SENTETIK-" + key, "SENTETIK-correlation", null, Now);
    private static PurchaseSupplierReturnInvoiceOfficialInputV1 Printed(string vat = "16000") =>
        new("SENTETIK-IADE-1", new(2026, 12, 22), null, [new(Line, "2000", "80000", vat, "0")]);

    private static PurchaseSupplierReturnInvoice Approved()
    {
        var invoice = Draft();
        invoice.SetAmounts(1, [Priced()]);
        invoice.Approve(2, "checker", Now);
        return invoice;
    }

    [Fact]
    public async Task Finalising_commits_first_then_offers_the_admitted_original_version_and_the_chosen_installments()
    {
        var original = Original();
        var draft = Draft(original); draft.SetAmounts(1, [Priced()]); draft.Approve(2, "checker", Now);
        var world = new ServiceWorld(draft);
        world.Finance.OnOffer = () => Assert.Equal(PurchaseSupplierReturnInvoiceStatus.FinancePending, world.Store.Current.Status);
        var item = Guid.NewGuid();

        var result = await world.Service().FinalizeAsync(draft.Id, new("3", Printed(), [new(item, "96000.00")]), Meta("finish"));

        Assert.Equal(("FinanceAccepted", "admitted", false), (result.Invoice.Status, result.FinanceOutcome, result.IsReplay));
        var offer = Assert.Single(world.Finance.Offers);
        Assert.Equal((draft.Id, "4", original.Id, "96000.00", null), (offer.ReturnInvoiceId, offer.DocumentVersion, offer.OriginalInvoiceId, offer.Amount, offer.FunctionalAmount));
        Assert.Equal(original.FinalizedVersion!.Value.ToString(), offer.OriginalInvoiceVersion); // What Finance admitted, not the acknowledged version.
        Assert.NotEqual(original.Version.ToString(), offer.OriginalInvoiceVersion);
        Assert.Equal(item, Assert.Single(offer.Allocations!).OpenItemId);
        Assert.True(offer.IdempotencyKey.Length <= 128);

        var again = await world.Service().FinalizeAsync(draft.Id, new("3", Printed(), [new(item, "96000.00")]), Meta("finish"));
        Assert.Equal((true, "FinanceAccepted"), (again.IsReplay, again.Invoice.Status));
        Assert.Single(world.Finance.Offers);
    }

    [Theory]
    [InlineData(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "refused")]
    [InlineData(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, "unavailable")]
    [InlineData(PurchaseInvoiceFinanceAdmissionOutcomeV1.Retry, "retry")]
    public async Task Any_other_Finance_answer_leaves_the_document_pending_and_the_retry_repeats_the_same_offer(
        PurchaseInvoiceFinanceAdmissionOutcomeV1 outcome, string expected)
    {
        var world = new ServiceWorld(Approved());
        world.Finance.Answer = new(outcome, "SENTETIK-reason");
        var result = await world.Service().FinalizeAsync(world.Store.Current.Id, new("3", Printed()), Meta("finish"));
        Assert.Equal(("FinancePending", expected, "SENTETIK-reason"), (result.Invoice.Status, result.FinanceOutcome, result.FinanceReason));

        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted");
        var changed = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().RetryFinanceAsync(world.Store.Current.Id, new("4", [new(Guid.NewGuid(), "96000.00")]), Meta("changed")));
        Assert.Equal((409, PurchaseSupplierReturnInvoice.InstallmentsFixed, 1), (changed.Status, changed.Code, world.Finance.Offers.Count));
        var retried = await world.Service().RetryFinanceAsync(world.Store.Current.Id, new("4"), Meta("retry"));
        Assert.Equal(("FinanceAccepted", "admitted"), (retried.Invoice.Status, retried.FinanceOutcome));
        Assert.Single(world.Finance.Offers.Select(offer => offer.IdempotencyKey).Distinct());
        Assert.Single(world.Finance.Offers.Select(offer => offer.ReturnInvoiceId).Distinct());
        Assert.True((await world.Service().RetryFinanceAsync(world.Store.Current.Id, new("4"), Meta("late"))).IsReplay);
        Assert.Equal(2, world.Finance.Offers.Count);
    }

    [Fact]
    public async Task The_installment_choice_is_stored_before_Finance_is_asked_and_every_retry_repeats_it()
    {
        var world = new ServiceWorld(Approved());
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        world.Finance.OnOffer = () =>
        {
            Assert.Equal([new(first, 60000m), new(second, 36000m)], Assert.Single(world.Store.Current.InstallmentChoices!).Installments!);
            throw new InvalidOperationException("SENTETIK-lost answer");
        };
        var finished = await world.Service().FinalizeAsync(world.Store.Current.Id, new("3", Printed(), [new(first, "60000.0"), new(second, "36000")]), Meta("finish"));
        Assert.Equal(("FinancePending", "unavailable"), (finished.Invoice.Status, finished.FinanceOutcome));
        Assert.Equal(["60000.00", "36000.00"], finished.Invoice.Allocations!.Select(item => item.Amount));

        world.Finance.OnOffer = null;
        world.Actor = "SENTETIK-other"; // The colleague who finds the document does not have to know the choice.
        var retried = await world.Service().RetryFinanceAsync(world.Store.Current.Id, new("4"), Meta("retry"));
        Assert.Equal(("FinanceAccepted", "5"), (retried.Invoice.Status, retried.Invoice.Version));
        Assert.Equal(world.Finance.Offers[0].Allocations, world.Finance.Offers[1].Allocations);

        var finer = new ServiceWorld(Approved());
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() => finer.Service().FinalizeAsync(finer.Store.Current.Id,
            new("3", Printed(), [new(first, "96000.001")]), Meta("finer")))).Status);
        Assert.Empty(finer.Finance.Offers);
    }

    [Fact]
    public async Task Only_a_choice_Finance_itself_refused_can_be_followed_by_another_one()
    {
        var world = new ServiceWorld(Approved());
        var id = world.Store.Current.Id;
        var item = Guid.NewGuid();
        const string reason = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "required";
        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, reason);
        var refused = await world.Service().FinalizeAsync(id, new("3", Printed()), Meta("finish"));
        Assert.Equal(("FinancePending", "5", "refused", reason), (refused.Invoice.Status, refused.Invoice.Version, refused.FinanceOutcome, refused.Invoice.AllocationsRefusedReason));

        // The replayed finalisation does not ask with the refused choice again.
        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted");
        Assert.Equal("refused", (await world.Service().FinalizeAsync(id, new("3", Printed()), Meta("finish"))).FinanceOutcome);
        Assert.Single(world.Finance.Offers);

        var accepted = await world.Service().RetryFinanceAsync(id, new("5", [new(item, "96000.00")]), Meta("choose"));
        Assert.Equal(("FinanceAccepted", "7", null), (accepted.Invoice.Status, accepted.Invoice.Version, accepted.Invoice.AllocationsRefusedReason));
        Assert.Equal(item, Assert.Single(world.Finance.Offers[1].Allocations!).OpenItemId);
        Assert.Equal(reason, world.Store.Current.InstallmentChoices![0].RefusalReason);
        Assert.Equal("4", world.Finance.Offers[1].DocumentVersion); // Finance still sees the finalised version.
        Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(world.Store.Current with { InstallmentChoices = null }));
    }

    [Fact]
    public async Task A_shape_refusal_that_Finance_gives_before_it_looks_for_an_acceptance_does_not_open_another_choice()
    {
        var world = new ServiceWorld(Approved());
        var id = world.Store.Current.Id;
        const string reason = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "invalid";
        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, reason);
        var refused = await world.Service().FinalizeAsync(id, new("3", Printed(), [new(Guid.NewGuid(), "96000.00")]), Meta("finish"));
        Assert.Equal(("FinancePending", "4", "refused", reason, null),
            (refused.Invoice.Status, refused.Invoice.Version, refused.FinanceOutcome, refused.FinanceReason, refused.Invoice.AllocationsRefusedReason));
        Assert.Null(Assert.Single(world.Store.Current.InstallmentChoices!).RefusalReason);
    }

    [Fact]
    public async Task An_acceptance_written_after_a_refusal_of_the_same_choice_hides_the_refusal_and_keeps_it_in_the_history()
    {
        var world = new ServiceWorld(Approved());
        var id = world.Store.Current.Id;
        const string reason = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "exceeds_open_amount";
        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, "finance_admission_unavailable");
        await world.Service().FinalizeAsync(id, new("3", Printed(), [new(Guid.NewGuid(), "96000.00")]), Meta("finish"));

        // The slower of two retries is admitted; while it was asking, the other one had been refused and written that.
        var raced = false;
        world.Finance.OnOffer = () =>
        {
            if (!raced)
            {
                raced = true;
                world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, reason);
                Assert.Equal(reason, world.Service().RetryFinanceAsync(id, new("4"), Meta("fast")).GetAwaiter().GetResult().Invoice.AllocationsRefusedReason);
                world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted");
            }
        };
        var accepted = await world.Service().RetryFinanceAsync(id, new("4"), Meta("slow"));

        Assert.Equal(("FinanceAccepted", "6", "admitted", null),
            (accepted.Invoice.Status, accepted.Invoice.Version, accepted.FinanceOutcome, accepted.Invoice.AllocationsRefusedReason));
        Assert.Null((await world.Service().ReadAsync(id)).AllocationsRefusedReason);
        var kept = Assert.Single(world.Store.Current.InstallmentChoices!);
        Assert.Equal((reason, world.Store.Current.FinanceAcceptedAtUtc), (kept.RefusalReason, kept.RefusalOverriddenAtUtc));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_conflict_is_solved_by_the_earlier_choice_Finance_accepted_and_stays_pending_when_none_matches(bool matches)
    {
        var world = new ServiceWorld(Approved());
        var id = world.Store.Current.Id;
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        world.Finance.Answer = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "exceeds_open_amount");
        await world.Service().FinalizeAsync(id, new("3", Printed(), [new(first, "96000.00")]), Meta("finish"));

        world.Finance.OnOffer = () => world.Finance.Answer = matches && world.Finance.Offers[^1].Allocations![0].OpenItemId == first
            ? new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted")
            : new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent);
        var answer = await world.Service().RetryFinanceAsync(id, new("5", [new(second, "96000.00")]), Meta("other"));
        Assert.Equal([first, second, first], world.Finance.Offers.Select(offer => offer.Allocations![0].OpenItemId));
        if (matches)
        {
            Assert.Equal(("FinanceAccepted", "7", "admitted", PurchaseSupplierReturnFinanceAnswerV1.EarlierInstallmentsAccepted),
                (answer.Invoice.Status, answer.Invoice.Version, answer.FinanceOutcome, answer.FinanceReason));
            Assert.Equal(first, Assert.Single(answer.Invoice.Allocations!).OpenItemId);
            Assert.Equal((0, 2), (world.Store.Current.AcceptedInstallmentChoice, world.Store.Current.InstallmentChoices!.Length));
            Assert.Throws<InvalidOperationException>(() => PurchaseSupplierReturnInvoice.Restore(world.Store.Current with { AcceptedInstallmentChoice = 1 }));
        }
        else
            Assert.Equal(("FinancePending", "6", "refused", PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent),
                (answer.Invoice.Status, answer.Invoice.Version, answer.FinanceOutcome, answer.FinanceReason));
    }

    [Fact]
    public async Task Without_a_bound_or_working_Finance_port_a_finalised_document_only_waits()
    {
        var unbound = new ServiceWorld(Approved());
        Assert.Equal("unavailable", (await unbound.Service(finance: false).FinalizeAsync(unbound.Store.Current.Id, new("3", Printed()), Meta("a"))).FinanceOutcome);
        var broken = new ServiceWorld(Approved());
        broken.Finance.OnOffer = () => throw new InvalidOperationException("SENTETIK-down");
        Assert.Equal("unavailable", (await broken.Service().FinalizeAsync(broken.Store.Current.Id, new("3", Printed()), Meta("a"))).FinanceOutcome);
        Assert.All(new[] { unbound, broken }, world => Assert.Equal(PurchaseSupplierReturnInvoiceStatus.FinancePending, world.Store.Current.Status));
    }

    [Fact]
    public async Task A_mismatching_official_document_is_refused_and_can_only_be_recorded_with_its_reason()
    {
        var world = new ServiceWorld(Approved());
        var id = world.Store.Current.Id;
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().FinalizeAsync(id, new("3", Printed("16000.01")), Meta("finish")));
        Assert.Equal((409, PurchaseSupplierReturnInvoice.OfficialMismatch), (refused.Status, refused.Code));
        Assert.Empty(world.Finance.Offers);
        Assert.True((await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().FinalizeAsync(id, new("3", Printed("16000.01")), Meta("finish")))).IsReplay);

        var recorded = await world.Service().RecordDifferenceAsync(id, new("3", Printed("16000.01"), "SENTETIK-neden"), Meta("difference"));
        Assert.Equal(("Approved", "16000.00", "16000.01"), (recorded.Invoice.Status, recorded.Invoice.Amounts!.Vat, recorded.Invoice.Differences[0].Lines[0].Vat));
        Assert.Empty(world.Finance.Offers);
    }

    [Theory]
    [InlineData(Prepare)]
    [InlineData(Approve)]
    [InlineData(Finish)]
    public async Task Each_step_needs_its_own_permission_and_a_missing_price_permission_stops_all(string missing)
    {
        foreach (var denied in new[] { missing, PurchasingPermissionManifestV1.OrdersPriceRead })
        {
            var world = new ServiceWorld(missing == Finish ? Approved() : Draft()) { Denied = denied };
            var id = world.Store.Current.Id;
            var service = world.Service();
            Func<Task> step = missing switch
            {
                Prepare => () => service.CancelAsync(id, new("1", "SENTETIK-neden"), Meta("x")),
                Approve => () => service.ApproveAsync(id, new("1"), Meta("x")),
                _ => () => service.FinalizeAsync(id, new("3", Printed()), Meta("x")),
            };
            var before = world.Store.Current.Version;
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(step)).Status);
            Assert.Equal(before, world.Store.Current.Version);
        }
    }

    [Fact]
    public async Task The_preparer_is_refused_as_approver_even_with_the_permission_and_a_revoked_permission_stops_the_write()
    {
        var priced = Draft(); priced.SetAmounts(1, [Priced()]);
        var world = new ServiceWorld(priced) { Actor = priced.PreparedBy };
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveAsync(priced.Id, new("2"), Meta("a")));
        Assert.Equal(PurchaseSupplierReturnInvoice.MakerChecker, refused.Code);

        world.Actor = "checker";
        world.Store.BeforeCommit = () => world.Denied = Approve;
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveAsync(priced.Id, new("2"), Meta("b")))).Status);
        Assert.Equal(PurchaseSupplierReturnInvoiceStatus.Draft, world.Store.Current.Status);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData("1.")]
    [InlineData("1.0000001")]
    [InlineData(null)]
    public async Task An_unreadable_quantity_or_version_never_reaches_the_store(string? text)
    {
        var world = new ServiceWorld(Draft());
        var create = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateAsync(
            new(Guid.NewGuid(), [new(Guid.NewGuid(), [new(Guid.NewGuid(), Guid.NewGuid(), text!, "1")])]), Meta("a")));
        var version = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ApproveAsync(world.Store.Current.Id, new(text!), Meta("b")));
        Assert.Equal((400, 400, 0), (create.Status, version.Status, world.Store.Writes));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task A_blank_quantity_reason_never_reaches_the_store(string reason)
    {
        var world = new ServiceWorld(Draft());
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().CreateAsync(
            new(Guid.NewGuid(), [new(Guid.NewGuid(), [new(Guid.NewGuid(), Guid.NewGuid(), "3", "3.75", reason)])]), Meta("reason")));
        Assert.Equal((400, 0), (refused.Status, world.Store.Writes));
    }

    [Fact]
    public async Task Installments_come_from_Finance_only_and_only_for_an_approved_document()
    {
        var world = new ServiceWorld(Approved());
        var read = await world.Service().InstallmentsAsync(world.Store.Current.Id);
        Assert.Equal(("50000.00", "46000.00"), (read.AppliedAmount, read.DueFromSupplierAmount));
        Assert.Equal("96000.00", world.Finance.Asked!.Amount);
        var draft = new ServiceWorld(Draft());
        Assert.Equal(409, (await Assert.ThrowsAsync<PurchasingServiceException>(() => draft.Service().InstallmentsAsync(draft.Store.Current.Id))).Status);
        Assert.Equal(503, (await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service(finance: false).InstallmentsAsync(world.Store.Current.Id))).Status);
    }

    private sealed class ServiceWorld(PurchaseSupplierReturnInvoice initial) : ICompanyContext, ICurrentUser, IErpAuthorityRevalidationService, ICorrelationContext
    {
        public MemoryStore Store { get; } = new(initial);
        public FinanceStub Finance { get; } = new();
        public string? Denied { get; set; }
        public string Actor { get; set; } = "SENTETIK-actor";
        public PurchaseSupplierReturnInvoiceService Service(bool finance = true) => new(this, this, this, this, Store, finance ? Finance : null);

        Guid ICompanyContext.CompanyId => Company;
        bool ICompanyContext.IsResolved => true;
        void ICompanyContext.Set(Guid value) => throw new NotSupportedException();
        bool ICurrentUser.IsAuthenticated => true;
        string ICurrentUser.UserId => Actor;
        IReadOnlySet<Guid> ICurrentUser.AllowedCompanyIds => new HashSet<Guid> { Company };
        bool ICurrentUser.CanAccessCompany(Guid companyId) => companyId == Company;
        Task<PermissionScope> IErpAuthorityRevalidationService.RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        Task<AuthorityRevalidationBatch?> IErpAuthorityRevalidationService.RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken) => Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, Actor, new("SENTETIK-image", new HashSet<Guid> { companyId },
                permissions.ToDictionary(name => name, name => new PermissionScope(name != Denied, true, new HashSet<string> { "SENTETIK-role" },
                    new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())))));
        bool ICorrelationContext.IsResolved => true;
        string ICorrelationContext.CorrelationId => "SENTETIK-correlation";
        string? ICorrelationContext.CausationId => null;
        string ICorrelationContext.SourceChannel => "Test";
        string? ICorrelationContext.ClientIpAddress => null;
        string? ICorrelationContext.UserAgent => null;
        void ICorrelationContext.Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
    }

    private sealed class FinanceStub : IPurchaseSupplierReturnFinancePortV1
    {
        public PurchaseSupplierReturnFinanceAnswerV1 Answer { get; set; } = new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted");
        public Action? OnOffer { get; set; }
        public List<PurchaseSupplierReturnFinanceOfferV1> Offers { get; } = [];
        public PurchaseSupplierReturnInstallmentQueryV1? Asked { get; private set; }
        public Task<PurchaseSupplierReturnFinanceAnswerV1> OfferAsync(PurchaseSupplierReturnFinanceOfferV1 offer, CancellationToken cancellationToken = default)
        {
            Offers.Add(offer); OnOffer?.Invoke();
            return Task.FromResult(Answer);
        }
        public Task<PurchaseSupplierReturnInstallmentAnswerV1> ReadInstallmentsAsync(PurchaseSupplierReturnInstallmentQueryV1 query, CancellationToken cancellationToken = default)
        {
            Asked = query;
            return Task.FromResult(new PurchaseSupplierReturnInstallmentAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted",
                new(false, "50000.00", "46000.00", [])));
        }
    }

    private sealed class MemoryStore(PurchaseSupplierReturnInvoice initial) : IPurchaseSupplierReturnInvoiceStoreV1
    {
        private readonly Dictionary<(string Command, string Key), (string Hash, PurchaseSupplierReturnInvoiceWriteResultV1 Result)> attempts = [];
        public PurchaseSupplierReturnInvoiceSnapshot Current { get; private set; } = initial.Capture();
        public Action? BeforeCommit { get; set; }
        public int Writes { get; private set; }

        public Task<PurchaseSupplierReturnInvoiceSnapshot?> FindAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(returnInvoiceId == Current.Id ? Current : null);
        public Task<PurchaseSupplierReturnInvoiceWriteResultV1?> FindAttemptAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
            CancellationToken cancellationToken = default) => Task.FromResult(!attempts.TryGetValue((command, envelope.IdempotencyKey), out var kept) ? null
            : kept.Hash == requestHash ? kept.Result with { IsReplay = true } : throw new PurchasingStoreException(PurchasingStoreCodes.SameKeyPayloadMismatch, "SENTETIK"));
        public async Task<PurchaseSupplierReturnInvoiceWriteResultV1?> MutateAsync(Guid returnInvoiceId, string command, PurchasingWriteEnvelope envelope, string requestHash,
            Action<PurchaseSupplierReturnInvoice, DateTimeOffset> mutate, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
        {
            if (returnInvoiceId != Current.Id) return null;
            var invoice = PurchaseSupplierReturnInvoice.Restore(Current);
            mutate(invoice, Now);
            BeforeCommit?.Invoke();
            await requireStillAuthorized(cancellationToken);
            Current = invoice.Capture();
            return Keep(command, envelope, requestHash, new(Current, null, false, envelope.CorrelationId));
        }
        public async Task<PurchaseSupplierReturnInvoiceWriteResultV1> RecordRefusalAsync(string command, PurchasingWriteEnvelope envelope, string requestHash,
            PurchasingTerminalRefusal refusal, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default)
        {
            await requireStillAuthorized(cancellationToken);
            return Keep(command, envelope, requestHash, new(null, refusal, false, envelope.CorrelationId));
        }
        private PurchaseSupplierReturnInvoiceWriteResultV1 Keep(string command, PurchasingWriteEnvelope envelope, string hash, PurchaseSupplierReturnInvoiceWriteResultV1 result)
        {
            Writes++; attempts.Add((command, envelope.IdempotencyKey), (hash, result));
            return result;
        }

        public Task<IReadOnlyList<PurchaseSupplierReturnInvoiceSnapshot>> ListAsync(Guid? originalInvoiceId, PurchaseSupplierReturnInvoiceStatus? status, GoymenERP.BuildingBlocks.Security.RecordVisibilityV1 visibility, int skip, int take,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1>?> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<PurchaseSupplierReturnInvoiceWriteResultV1> CreateAsync(Guid returnInvoiceId, Guid originalInvoiceId, IReadOnlyList<PurchaseSupplierReturnInvoiceLineRequestV1> lines,
            PurchasingWriteEnvelope envelope, string requestHash, Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PurchaseSupplierReturnInvoiceWriteResultV1?> RepriceAsync(Guid returnInvoiceId, long expectedVersion, PurchasingWriteEnvelope envelope, string requestHash,
            Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
