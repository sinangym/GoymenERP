using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080: the installment choice survives a lost Finance answer. Purchasing's own service and store on real SQL; Finance is a
/// SENTETIK double that keeps Finance's repeat rule (the same document is known only with the same content). It is not Finance's code.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_lost_Finance_answer_is_completed_once_with_the_stored_installments_and_another_choice_is_refused()
    {
        await using var run = await Run.StartAsync();
        var finance = new RepeatRuleFinance { LoseAnswers = true };
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        var (invoice, id, finish) = await ApprovedReturnAsync(run);

        // 30,000 + 12,000 is accepted, then the answer is lost.
        var lost = await AskAsync(run, finance, "maker", service => service.FinalizeAsync(id, finish([new(first, "30000.00"), new(second, "12000.00")]), Key("finish")));
        Assert.Equal(("FinancePending", "unavailable", 1), (lost.Invoice.Status, lost.FinanceOutcome, finance.Credits));
        var held = await PendingAsync(run, invoice);
        Assert.Equal((42000m, (Guid?)id), (held.PendingPayable, Assert.Single(held.Returns).ReturnInvoiceId));

        // Another choice is an open refusal: Finance is not asked and nothing is written.
        finance.LoseAnswers = false;
        var before = await ReturnInvoiceCountsAsync(run);
        var asked = finance.Asked;
        var changed = await Assert.ThrowsAsync<PurchasingServiceException>(() => AskAsync(run, finance, "maker", service =>
            service.RetryFinanceAsync(id, new(lost.Invoice.Version, [new(first, "20000.00"), new(second, "22000.00")]), Key("changed"))));
        Assert.Equal((409, PurchaseSupplierReturnInvoice.InstallmentsFixed), (changed.Status, changed.Code));
        Assert.Equal((before, asked, 1), (await ReturnInvoiceCountsAsync(run), finance.Asked, finance.Credits));

        // Someone else retries without knowing the choice: the first acceptance is recognised, nothing is accepted twice.
        var done = await AskAsync(run, finance, "colleague", service => service.RetryFinanceAsync(id, new(lost.Invoice.Version), Key("retry")));
        Assert.Equal(("FinanceAccepted", "admitted", 1), (done.Invoice.Status, done.FinanceOutcome, finance.Credits));
        Assert.Equal(["30000.00", "12000.00"], done.Invoice.Allocations!.Select(item => item.Amount));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, invoice)).State);
        Assert.Equal(1, await AcknowledgementsAsync(run));
    }

    [SqlServerFact]
    public async Task Two_retries_at_once_after_a_lost_Finance_answer_write_one_acceptance()
    {
        await using var run = await Run.StartAsync();
        var finance = new RepeatRuleFinance { LoseAnswers = true };
        var (invoice, id, finish) = await ApprovedReturnAsync(run);
        var lost = await AskAsync(run, finance, "maker", service => service.FinalizeAsync(id, finish([new(Guid.NewGuid(), "30000.00"), new(Guid.NewGuid(), "12000.00")]), Key("finish")));

        finance.LoseAnswers = false;
        finance.Meeting = 2; // Both hold Finance's answer before either writes it.
        var both = await Task.WhenAll(new[] { "maker", "colleague" }.Select(actor =>
            AskAsync(run, finance, actor, service => service.RetryFinanceAsync(id, new(lost.Invoice.Version), Key("retry-" + actor)))));
        Assert.All(both, answer => Assert.Equal(("FinanceAccepted", "admitted"), (answer.Invoice.Status, answer.FinanceOutcome)));
        Assert.Equal(1, finance.Credits);
        Assert.Equal(1, await AcknowledgementsAsync(run));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, invoice)).State);
    }

    [SqlServerFact]
    public async Task Two_retries_at_once_after_which_the_refusal_is_written_first_end_accepted_and_keep_the_refusal_only_as_history()
    {
        await using var run = await Run.StartAsync();
        const string reason = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "exceeds_open_amount";
        var finance = new RepeatRuleFinance { LoseAnswers = true };
        var (invoice, id, finish) = await ApprovedReturnAsync(run);
        var lost = await AskAsync(run, finance, "maker", service => service.FinalizeAsync(id, finish([new(Guid.NewGuid(), "42000.00")]), Key("finish")));
        finance.LoseAnswers = false;

        // The colleague is refused and that is stored while the maker's request with the same choice still waits for its acceptance.
        finance.WhileAsked = async () =>
        {
            var refused = await AskAsync(run, new RepeatRuleFinance { RefuseWith = reason }, "colleague", service => service.RetryFinanceAsync(id, new(lost.Invoice.Version), Key("fast")));
            Assert.Equal(("FinancePending", reason), (refused.Invoice.Status, refused.Invoice.AllocationsRefusedReason));
        };
        var done = await AskAsync(run, finance, "maker", service => service.RetryFinanceAsync(id, new(lost.Invoice.Version), Key("slow")));

        Assert.Equal(("FinanceAccepted", "admitted", null), (done.Invoice.Status, done.FinanceOutcome, done.Invoice.AllocationsRefusedReason));
        Assert.Equal((1, 1), (finance.Credits, await AcknowledgementsAsync(run)));
        Assert.Equal(reason, await run.ScalarAsync<string>("SELECT JSON_VALUE(SnapshotJson, '$.installmentChoices[0].refusalReason') FROM purchasing.SupplierReturnInvoices "
            + "WHERE ReturnInvoiceId = @id AND JSON_VALUE(SnapshotJson, '$.installmentChoices[0].refusalOverriddenAtUtc') IS NOT NULL", ("@id", id)));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, invoice)).State);
    }

    [SqlServerFact]
    public async Task A_choice_Finance_refused_is_kept_and_the_next_one_is_stored_before_it_is_offered()
    {
        await using var run = await Run.StartAsync();
        const string reason = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "item_unknown";
        var finance = new RepeatRuleFinance { RefuseWith = reason };
        Guid wrong = Guid.NewGuid(), right = Guid.NewGuid();
        var (invoice, id, finish) = await ApprovedReturnAsync(run);
        var refused = await AskAsync(run, finance, "maker", service => service.FinalizeAsync(id, finish([new(wrong, "42000.00")]), Key("finish")));
        Assert.Equal(("FinancePending", "refused", reason, 0), (refused.Invoice.Status, refused.FinanceOutcome, refused.Invoice.AllocationsRefusedReason, finance.Credits));
        Assert.Equal(42000m, (await PendingAsync(run, invoice)).PendingPayable);

        finance.RefuseWith = null;
        var done = await AskAsync(run, finance, "maker", service => service.RetryFinanceAsync(id, new(refused.Invoice.Version, [new(right, "42000.00")]), Key("again")));
        Assert.Equal(("FinanceAccepted", 1, null), (done.Invoice.Status, finance.Credits, done.Invoice.AllocationsRefusedReason));
        Assert.Equal(right, Assert.Single(done.Invoice.Allocations!).OpenItemId);
        Assert.Equal(wrong.ToString("D"), await run.ScalarAsync<string>("SELECT JSON_VALUE(SnapshotJson, '$.installmentChoices[0].installments[0].openItemId') "
            + "FROM purchasing.SupplierReturnInvoices WHERE ReturnInvoiceId = @id", ("@id", id)));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, invoice)).State);
    }

    [SqlServerFact]
    public async Task An_acceptance_of_an_earlier_choice_completes_the_document_once_and_keeps_the_unused_choice_in_its_history()
    {
        await using var run = await Run.StartAsync();
        var finance = new RepeatRuleFinance { RefuseWith = PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "exceeds_open_amount" };
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        var (invoice, id, finish) = await ApprovedReturnAsync(run);
        var refused = await AskAsync(run, finance, "maker", service => service.FinalizeAsync(id, finish([new(first, "30000.00"), new(second, "12000.00")]), Key("finish")));

        // A second request with the same choice was still under way: Finance accepts it now and its answer is lost.
        finance.RefuseWith = null;
        finance.AcceptLastOffer();
        var done = await AskAsync(run, finance, "maker", service =>
            service.RetryFinanceAsync(id, new(refused.Invoice.Version, [new(first, "20000.00"), new(second, "22000.00")]), Key("other")));
        Assert.Equal(("FinanceAccepted", "admitted", PurchaseSupplierReturnFinanceAnswerV1.EarlierInstallmentsAccepted, 1),
            (done.Invoice.Status, done.FinanceOutcome, done.FinanceReason, finance.Credits));
        Assert.Equal(["30000.00", "12000.00"], done.Invoice.Allocations!.Select(item => item.Amount));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, invoice)).State);
        Assert.Equal(1, await AcknowledgementsAsync(run));
        const string stored = " FROM purchasing.SupplierReturnInvoices WHERE ReturnInvoiceId = @id";
        Assert.Equal("0", await run.ScalarAsync<string>("SELECT JSON_VALUE(SnapshotJson, '$.acceptedInstallmentChoice')" + stored, ("@id", id)));
        Assert.Equal(20000m, await run.ScalarAsync<decimal>("SELECT CAST(JSON_VALUE(SnapshotJson, '$.installmentChoices[1].installments[0].amount') AS decimal(18,2))" + stored, ("@id", id)));

        // Read again from the store: the document is complete and a further retry asks nobody.
        var asked = finance.Asked;
        var again = await AskAsync(run, finance, "colleague", service => service.RetryFinanceAsync(id, new(done.Invoice.Version), Key("again")));
        Assert.Equal(("FinanceAccepted", asked), (again.Invoice.Status, finance.Asked));
    }

    private static PurchasingCommandMetadata Key(string key) => new("return-installments-" + key, "SENTETIK-" + key, null, AcceptanceTime);

    private static Task<int> AcknowledgementsAsync(Run run) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM purchasing.SupplierReturnInvoiceAttempts WHERE CommandName = @name AND SnapshotJson IS NOT NULL",
        ("@name", PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance));

    /// <summary>56,000 billed for 4 units; 3 went back: a 42,000 return invoice, approved.</summary>
    private static async Task<(Guid Invoice, Guid Id, Func<PurchaseSupplierReturnInvoiceAllocationV1[], PurchaseSupplierReturnInvoiceFinalizeRequestV1> Finish)>
        ApprovedReturnAsync(Run run)
    {
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var original = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 56000m, vat: 0m, withholding: 0m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 3m, 3.75m);
        await AcknowledgeOriginalAsync(run, original.Id);
        var id = Guid.NewGuid(); var line = Guid.NewGuid();
        await CreateReturnInvoiceAsync(run, id, original.Id, new(line, 1, original.Lines[0].Id,
            [new(returned.ReturnId, returned.ReturnLineId, 3m, 3.75m)]), "installments-create");
        var checker = Guid.NewGuid().ToString("D");
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var approved = await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(id,
            PurchaseSupplierReturnInvoiceCommandsV1.Approve, run.Envelope("installments-approve", actor: checker), Hash("installments-approve"),
            (invoice, now) => invoice.Approve(invoice.Version, checker, now), _ => Task.CompletedTask);
        Assert.Equal(3L, approved!.Invoice!.Version);
        return (original.Id, id, choice => new("3", new("SENTETIK-IADE-TAKSIT", new(2026, 12, 22), null, [new(line, "3", "42000.00", "0.00", "0.00")]), choice));
    }

    private static async Task<PurchaseSupplierReturnInvoiceCommandResponseV1> AskAsync(Run run, RepeatRuleFinance finance, string actor,
        Func<PurchaseSupplierReturnInvoiceService, Task<PurchaseSupplierReturnInvoiceCommandResponseV1>> ask)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        var company = scope.ServiceProvider.GetRequiredService<ICompanyContext>();
        company.Set(CompanyA);
        var caller = new ReturnInvoiceCaller("SENTETIK-" + actor);
        return await ask(new(company, caller, caller, caller, scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>(), finance));
    }

    private sealed class ReturnInvoiceCaller(string actor) : ICurrentUser, IErpAuthorityRevalidationService, ICorrelationContext
    {
        bool ICurrentUser.IsAuthenticated => true;
        string ICurrentUser.UserId => actor;
        IReadOnlySet<Guid> ICurrentUser.AllowedCompanyIds => new HashSet<Guid> { CompanyA };
        bool ICurrentUser.CanAccessCompany(Guid companyId) => companyId == CompanyA;
        Task<PermissionScope> IErpAuthorityRevalidationService.RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        Task<AuthorityRevalidationBatch?> IErpAuthorityRevalidationService.RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken) => Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, actor, new("SENTETIK-image", new HashSet<Guid> { companyId },
                permissions.ToDictionary(name => name, _ => new PermissionScope(true, true, new HashSet<string> { "SENTETIK-role" },
                    new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())))));
        bool ICorrelationContext.IsResolved => true;
        string ICorrelationContext.CorrelationId => "SENTETIK-return-installments";
        string? ICorrelationContext.CausationId => null;
        string ICorrelationContext.SourceChannel => "Web";
        string? ICorrelationContext.ClientIpAddress => null;
        string? ICorrelationContext.UserAgent => null;
        void ICorrelationContext.Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
    }

    private sealed class RepeatRuleFinance : IPurchaseSupplierReturnFinancePortV1
    {
        private readonly Lock gate = new();
        private readonly Dictionary<Guid, string> credits = [];
        private readonly TaskCompletionSource met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int arrived;
        private (Guid Document, string Payload) last;
        public void AcceptLastOffer() { lock (gate) credits.Add(last.Document, last.Payload); }
        public bool LoseAnswers { get; set; }
        public string? RefuseWith { get; set; }
        public int Meeting { get; set; }
        public Func<Task>? WhileAsked { get; set; }
        public int Asked { get; private set; }
        public int Credits { get { lock (gate) return credits.Count; } }

        public async Task<PurchaseSupplierReturnFinanceAnswerV1> OfferAsync(PurchaseSupplierReturnFinanceOfferV1 offer, CancellationToken cancellationToken = default)
        {
            if (WhileAsked is { } meanwhile) { WhileAsked = null; await meanwhile(); }
            // Finance's payload carries neither the key nor the actor or correlation.
            var payload = JsonSerializer.Serialize(offer with { ActorId = "", CorrelationId = "", CausationId = null, IdempotencyKey = "" });
            last = (offer.ReturnInvoiceId, payload);
            if (RefuseWith is { } refusal) return new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, refusal);
            bool same;
            lock (gate)
            {
                Asked++;
                same = credits.TryAdd(offer.ReturnInvoiceId, payload) || credits[offer.ReturnInvoiceId] == payload;
                if (Meeting > 0 && ++arrived == Meeting) met.SetResult();
            }

            if (LoseAnswers) throw new InvalidOperationException("SENTETIK the answer is lost after the acceptance.");
            if (Meeting > 0) await met.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            return same ? new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Admitted, "admitted")
                : new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, "finance_customer_return_identity_conflict");
        }

        public Task<PurchaseSupplierReturnInstallmentAnswerV1> ReadInstallmentsAsync(PurchaseSupplierReturnInstallmentQueryV1 query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
