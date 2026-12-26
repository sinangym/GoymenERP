using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KT-16: the refusal of an offered customer return is stored by Finance and read back by its own port.</summary>
public sealed partial class FinanceCustomerReturnAcceptanceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cancelled_invoice_refuses_that_version_of_the_return_for_good_and_another_version_is_judged_anew()
    {
        await using var run = await Run.StartAsync();
        var cancelled = Invoice(Installment(1, "50.00"));
        var other = Invoice(Installment(1, "50.00")) with { SourceDocumentNo = "SENTETIK-KT16-2" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("kt16-1", cancelled)).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("kt16-2", other)).Outcome);
        await run.CancelItemAsync(cancelled.Installments[0].OpenItemId, 3, "0");
        var offered = SalesReturn(cancelled, "10.00");
        Assert.Null(await run.StandingAsync(offered.DocumentId));

        var first = await run.AcceptAsync("kt16-a", offered);
        Assert.Equal((CommandOutcome.ValidationFailed, FinanceInvoiceAcceptanceService.InvoiceCancelledCode),
            (first.Outcome, Assert.Single(first.Issues).Code));
        var standing = (await run.StandingAsync(offered.DocumentId))!;
        Assert.Equal((CompanyA, offered.DocumentId, FinanceCustomerReturnStandingV1.Refused),
            (standing.CompanyId, standing.CustomerReturnId, standing.Standing));
        Assert.Equal((FinanceInvoiceAcceptanceService.InvoiceCancelledCode, FinanceCustomerReturnRefusalPermanenceV1.Permanent, "return-v1"),
            (standing.LatestRefusal!.Code, standing.LatestRefusal.Permanence, standing.LatestRefusal.DocumentVersion));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = "
            + "'finance.customer-return-refusals.recorded.v1' AND EntityId = @id", ("@id", standing.LatestRefusal.RefusalId.ToString("D"))));

        // SENTETIK: even if the item stood open again, the version Sales may already have closed is never accepted.
        await run.CancelItemAsync(cancelled.Installments[0].OpenItemId, 1, "50.00");
        var again = await run.AcceptAsync("kt16-b", offered);
        Assert.Equal(FinanceInvoiceAcceptanceService.InvoiceCancelledCode, Assert.Single(again.Issues).Code);
        Assert.Equal(standing, await run.StandingAsync(offered.DocumentId));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits"));

        // The next version is judged on its own: a temporary reason, and the old version still refused for good behind it.
        var second = offered with { DocumentVersion = "return-v2", OriginalInvoiceId = other.InvoiceId,
            OriginalInvoiceVersion = other.InvoiceVersion, Amount = "50.01" };
        Assert.Equal(FinanceInvoiceAcceptanceService.ExceedsInvoiceCode,
            Assert.Single((await run.AcceptAsync("kt16-c", second)).Issues).Code);
        Assert.Equal((FinanceCustomerReturnRefusalPermanenceV1.Temporary, "return-v2"), (await run.StandingAsync(offered.DocumentId)) is
            { LatestRefusal: { } latest } ? (latest.Permanence, latest.DocumentVersion) : default);
        Assert.Equal(FinanceInvoiceAcceptanceService.InvoiceCancelledCode,
            Assert.Single((await run.AcceptAsync("kt16-d", offered)).Issues).Code);

        // A version is accepted at last: the return stands accepted and the earlier refusals say nothing any more.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AcceptAsync("kt16-e", second with { Amount = "50.00" })).Outcome);
        var accepted = (await run.StandingAsync(offered.DocumentId))!;
        Assert.Equal((FinanceCustomerReturnStandingV1.Accepted, (FinanceCustomerReturnRefusalV1?)null), (accepted.Standing, accepted.LatestRefusal));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals"));

        // Another company sees nothing, and asking for a company other than the session's own is an error, not "no refusal".
        Assert.Null(await run.StandingAsync(offered.DocumentId, CompanyB));
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.StandingAsync(offered.DocumentId, CompanyB, asked: CompanyA));
    }

    [SqlServerFact]
    public async Task An_offer_that_was_not_judged_or_lost_its_authority_stores_no_refusal()
    {
        await using var run = await Run.StartAsync();
        var invoice = Invoice(Installment(1, "50.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("kt16-1", invoice)).Outcome);
        var exceeds = SalesReturn(invoice, "50.01");
        Assert.Equal(CommandOutcome.Denied, (await run.AcceptAsync("kt16-a", exceeds, authority: PermissionDecision.Denied)).Outcome);
        Assert.Equal(CommandOutcome.Denied,
            (await run.AcceptAsync("kt16-b", exceeds, [PermissionDecision.Allowed, PermissionDecision.Denied])).Outcome);
        Assert.Equal(CommandOutcome.ValidationFailed, (await run.AcceptAsync("kt16-c", exceeds with { Amount = "x" })).Outcome);
        Assert.Null(await run.StandingAsync(exceeds.DocumentId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals"));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.customer-return-refusals.recorded.v1'"));

        // An invoice Finance does not know yet may still arrive: temporary, and the same answer twice is one row.
        var unknown = exceeds with { OriginalInvoiceId = Guid.NewGuid(), Amount = "5.00" };
        foreach (var key in new[] { "kt16-d", "kt16-e" })
            Assert.Equal(FinanceInvoiceAcceptanceService.NotAdmittedCode, Assert.Single((await run.AcceptAsync(key, unknown)).Issues).Code);
        Assert.Equal(FinanceCustomerReturnRefusalPermanenceV1.Temporary,
            (await run.StandingAsync(exceeds.DocumentId))!.LatestRefusal!.Permanence);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals"));

        // The store itself refuses a permanent mark on another reason, and the Down stops while a refusal is stored.
        var mark = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.CustomerReturnRefusals SET Permanence = 1; SELECT 1;"));
        Assert.Equal(547, mark.Number);
        var down = Assert.IsType<SqlOperation>(new AddCustomerReturnRefusals().DownOperations[0]).Sql;
        Assert.Equal(52702, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(down + " SELECT 1;"))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("DELETE FROM finance.CustomerReturnRefusals; " + down + " SELECT 1;"));
    }

    [SqlServerFact]
    public Task A_refusal_that_waits_behind_the_acceptance_of_the_same_return_is_not_stored() => RaceAsync(acceptanceFirst: true);

    [SqlServerFact]
    public Task An_acceptance_that_waits_behind_a_temporary_refusal_of_the_same_return_wins() => RaceAsync(acceptanceFirst: false);

    private static async Task RaceAsync(bool acceptanceFirst)
    {
        await using var run = await Run.StartAsync();
        var invoice = Invoice(Installment(1, "50.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync("kt16-1", invoice)).Outcome);
        var good = SalesReturn(invoice, "20.00");
        var bad = good with { DocumentVersion = "return-v0", Amount = "50.01" };

        // A third session holds the return's lock until both offers wait for it; SQL Server then grants it in arrival order.
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
        await using (var hold = new SqlCommand("EXEC sp_getapplock @Resource = @name, @LockMode = N'Exclusive', @LockOwner = N'Transaction';",
            connection, transaction))
        {
            hold.Parameters.AddWithValue("@name", FinanceInvoiceAcceptanceService.ReturnLockResource(CompanyA, good.DocumentId));
            await hold.ExecuteNonQueryAsync();
        }
        var one = run.AcceptAsync("kt16-one", acceptanceFirst ? good : bad);
        await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 1, one);
        var two = run.AcceptAsync("kt16-two", acceptanceFirst ? bad : good);
        await SqlRace.BlockedSessionsAsync(run.Factory.DatabaseConnectionString, 2, one, two);
        await transaction.CommitAsync();

        var (accepted, refused) = acceptanceFirst ? (await one, await two) : (await two, await one);
        Assert.Equal(CommandOutcome.Succeeded, accepted.Outcome);
        Assert.Equal(acceptanceFirst ? FinanceInvoiceAcceptanceService.AcceptanceIdentityConflictCode
            : FinanceInvoiceAcceptanceService.ExceedsInvoiceCode, Assert.Single(refused.Issues).Code);
        // Behind the acceptance no refusal is stored; before it the refusal stays as history.
        Assert.Equal(acceptanceFirst ? 0 : 1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnRefusals"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerReturnCredits"));
        Assert.Equal(FinanceCustomerReturnStandingV1.Accepted, (await run.StandingAsync(good.DocumentId))!.Standing);
    }

    /// <summary>As Sales offers it: the acceptance is identified by the return itself.</summary>
    private static FinanceInvoiceAcceptanceV2 SalesReturn(FinanceInvoiceOpenItemAdmissionV1 invoice, string amount)
    {
        var offer = Return(invoice, amount);
        return offer with { AcceptanceId = offer.DocumentId };
    }

    private sealed partial class Run
    {
        public async Task<FinanceCustomerReturnStandingAnswerV1?> StandingAsync(Guid customerReturnId, Guid? company = null, Guid? asked = null)
        {
            var (companyContext, collector) = Scope(company ?? CompanyA);
            await using var dbContext = new Modules.Finance.Infrastructure.Persistence.FinanceDbContext(Options(companyContext, collector), companyContext);
            return await new FinanceCustomerReturnStandingReadPortV1(dbContext, companyContext)
                .ReadAsync(asked ?? company ?? CompanyA, customerReturnId);
        }

        public async Task CancelItemAsync(Guid item, int status, string outstanding) => Assert.Equal(1, await ScalarAsync<int>(
            "UPDATE finance.OpenItems SET Status = @status, OutstandingAmountText = @text WHERE Id = @id; SELECT @@ROWCOUNT",
            ("@status", status), ("@text", outstanding), ("@id", item)));
    }
}
