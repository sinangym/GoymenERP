using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private const string DbsApprover = "SENTETIK-dbs-approver";
    private const string DbsReader = "SENTETIK-dbs-reader";

    [SqlServerFact]
    public async Task A_dbs_payment_line_tracks_an_assigned_payable_and_only_the_bank_payments_allocation_settles_it()
    {
        // FNS-D201 (E-41; FNS-D3, DEC-FIN-008): actual Finance admission of a TRY purchase invoice (payable) in SQL Server; our
        // bank's DBS payment line is proposed and approved by another actor; two assignments of the same item race and one
        // is stored; the bank's payment is recorded and allocated by the real payment allocation service, and only that
        // allocation settles the assignment. No money event is written by the DBS commands; the Down refuses while rows exist.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddDbsLines().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        var invoice = await run.AdmitAsync(FinanceInvoiceProducerV1.Purchasing, "600.00", "400.00");
        var item = invoice.Installments[0].OpenItemId;
        var open = new ProposeFinanceDbsLineV1(Guid.NewGuid(), FinanceDbsProposalKindV1.Open, Guid.NewGuid(), null,
            FinanceDbsDirectionV1.Payment, Guid.NewGuid(), Guid.NewGuid(), null, null, Lira, "500.00", "SENTETIK banka DBS limiti");

        var proposed = await run.DbsAsync(Actor, (service, context) => service.ProposeAsync(context, new CommandMetadata("dbs-open"),
            open, CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        var self = await run.DbsAsync(Actor, (service, context) => service.ApproveAsync(context, new CommandMetadata("dbs-self"),
            open.ProposalId, new("1", null), CancellationToken.None));
        Assert.Equal((CommandOutcome.Denied, FinanceDbsCodesV1.ApproverIsProposer), (self.Outcome, self.Code));
        var approved = await run.DbsAsync(DbsApprover, (service, context) => service.ApproveAsync(context,
            new CommandMetadata("dbs-approve"), open.ProposalId, new("1", null), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);

        // DBS-2: the line detail offers the payable as the one assignable item (its outstanding text and version), and the
        // workspace offers the candidate currency; both read through EF Core on SQL Server.
        var workspace = await run.DbsAsync(Actor, (service, context) => service.WorkspaceAsync(context, CancellationToken.None));
        Assert.Equal([(Lira, "TRY")], workspace.Resource!.Currencies.Select(x => (x.CurrencyId, x.Code)));
        var before = (await run.DbsAsync(Actor, (service, context) => service.LineAsync(context, open.LineId, CancellationToken.None))).Resource!;
        // A payment line with no named supplier offers every open TRY payable: both installments of the invoice.
        Assert.Equal(invoice.Installments.Select(x => x.OpenItemId).Order(), before.AssignableItems.Select(x => x.OpenItemId).Order());
        var offered = Assert.Single(before.AssignableItems, x => x.OpenItemId == item);
        Assert.Equal(("600.00", "1"), (offered.OutstandingAmount, offered.Version));
        Assert.Empty(before.SettlementCandidates);
        Assert.Empty(before.UsingAssignmentIds);
        Assert.False(before.CandidatesTruncated);
        var unauthorised = (await run.DbsAsync(DbsReader, (service, context) => service.LineAsync(context, open.LineId,
            CancellationToken.None))).Resource!;
        Assert.Empty(unauthorised.AssignableItems);

        AssignFinanceDbsV1 Assign(string amount) => new(Guid.NewGuid(), open.LineId, item, "1", amount, new DateOnly(2027, 1, 15), "SENTETIK");
        var raced = await Task.WhenAll(
            run.DbsAsync(Actor, (service, context) => service.AssignAsync(context, new CommandMetadata("dbs-a1"), Assign("600.00"),
                CancellationToken.None)),
            run.DbsAsync(Actor, (service, context) => service.AssignAsync(context, new CommandMetadata("dbs-a2"), Assign("600.00"),
                CancellationToken.None)));
        var assigned = Assert.Single(raced, result => result.Outcome == CommandOutcome.Succeeded);
        // Above the 500.00 limit the assignment is recorded with the warning (FNS-D95 analogy).
        Assert.Equal(("600.00", "-100.00", true), (assigned.Line!.UsedAmount, assigned.Line.RemainingAmount, assigned.Line.ExceedsLimit));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.DbsAssignments WHERE Status = 1"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM finance.PaymentAllocations) + (SELECT COUNT(*) FROM finance.OutgoingMoneyEvents)"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND Version = 1 AND OutstandingAmountText = '600.00'", ("@id", item)));

        // The bank pays on the due date: the existing payment and its allocation record the money; that allocation settles.
        var payment = await run.RecordPaymentAsync("600.00");
        var allocation = Allocate(payment, item, "600.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("dbs-bank-paid", allocation)).Outcome);
        var due = (await run.DbsAsync(Actor, (service, context) => service.LineAsync(context, open.LineId, CancellationToken.None))).Resource!;
        Assert.DoesNotContain(due.AssignableItems, x => x.OpenItemId == item);
        Assert.Equal([assigned.Assignment!.Id], due.UsingAssignmentIds);
        var candidate = Assert.Single(due.SettlementCandidates);
        Assert.Equal((assigned.Assignment!.Id, allocation.AllocationId, "600.00"), (candidate.AssignmentId, candidate.AllocationId, candidate.Amount));
        var settled = await run.DbsAsync(Actor, (service, context) => service.SettleAsync(context, new CommandMetadata("dbs-settle"),
            assigned.Assignment!.Id, new("1", allocation.AllocationId), CancellationToken.None));
        Assert.Equal(CommandOutcome.Succeeded, settled.Outcome);
        Assert.Equal(("0", "500.00"), (settled.Line!.UsedAmount, settled.Line.RemainingAmount));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.DbsAssignments WHERE Status = 2 AND SettlementAllocationId = @id AND Version = 2",
            ("@id", allocation.AllocationId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(4, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType IN ('Finance.DbsProposal', 'Finance.DbsAssignment')"));

        // The database admits no self-approval, no second open assignment of an item and no figure that is not a positive amount.
        var selfApproved = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.DbsProposals SET DecidedBy = ProposedBy; SELECT 1;"));
        Assert.Contains("CK_DbsProposals_Decision", selfApproved.Message, StringComparison.Ordinal);
        var second = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.DbsAssignments (Id, CompanyId, LineId, OpenItemId, AmountText, DueDate, Status, CreatedBy, CreatedAtUtc, Version) "
            + "SELECT NEWID(), CompanyId, LineId, OpenItemId, AmountText, DueDate, 1, CreatedBy, CreatedAtUtc, 1 FROM finance.DbsAssignments; "
            + "INSERT INTO finance.DbsAssignments (Id, CompanyId, LineId, OpenItemId, AmountText, DueDate, Status, CreatedBy, CreatedAtUtc, Version) "
            + "SELECT NEWID(), CompanyId, LineId, OpenItemId, AmountText, DueDate, 1, CreatedBy, CreatedAtUtc, 1 FROM finance.DbsAssignments WHERE Status = 2; SELECT 1;"));
        Assert.Equal(2601, second.Number);
        var zero = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.DbsLines SET LimitAmountText = '0.00'; SELECT 1;"));
        Assert.Equal(547, zero.Number);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52591, refused.Number);
    }

    private sealed class DbsParties : IFinanceCreditLenderPortV1
    {
        public Task<FinanceCreditLenderAnswerV1> ReadAsync(Guid companyId, Guid partyId, Guid companyPartyAccountId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FinanceCreditLenderAnswerV1(companyId, partyId, companyPartyAccountId,
                FinanceCreditLenderStatusV1.Available, "SENTETIK Banka", 1, 1));
    }

    /// <summary>DBS-2: a reader who may not propose sees no assign or settle candidates.</summary>
    private sealed class DbsReadOnlyPermissions : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken token) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(null);

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) =>
            Task.FromResult(action == FinanceAction.ProposeDbs ? PermissionDecision.Denied : PermissionDecision.Allowed);
    }

    private sealed class DbsCurrencies : ISettingsMoneyCandidateReaderV2
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(string operation,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(Lira, "TRY", "Türk lirası")]);
    }

    private sealed partial class Run
    {
        public async Task<T> DbsAsync<T>(string actor, Func<FinanceDbsServiceV1, FinanceContext, Task<T>> call)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var envelopes = new FinanceDbsEnvelopes(
                new(FinanceDbsPermissionsV1.Propose, ["SENTETIK-FINANCE"], "Web"),
                new(FinanceDbsPermissionsV1.Approve, ["SENTETIK-FINANCE"], "Web"));
            var service = new FinanceDbsServiceV1(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                actor == DbsReader ? new DbsReadOnlyPermissions() : new OffsetPermissions(), new DbsCurrencies(), new DbsParties(), collector, envelopes, TimeProvider.System);
            return await call(service, new FinanceContext(CompanyA, actor, $"dbs-{Guid.NewGuid():N}", null));
        }
    }
}
