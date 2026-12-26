using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D252 on real SQL Server: the widened rejection kind, status 6 for an employee advance, and the forward-fix Down guard (THROW 52682). SENTETIK.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_employee_advance_rejection_kind_migrations_Down_passes_on_an_empty_table_and_refuses_while_an_employee_advance_row_exists()
    {
        await using var run = await Run.StartAsync(true);
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations.AddEmployeeAdvanceFinanceRejectionReversalKind().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        // The widened check accepts the kind with the non-party shape only; the party-only columns stay refused for it.
        var row = Guid.NewGuid();
        await run.ExecuteAsync(InsertAdvanceRejection(row, "NULL"));
        var partyShaped = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(InsertAdvanceRejection(Guid.NewGuid(), "NEWID()")));
        Assert.Equal(547, partyShaped.Number);

        // Status 6 (NoOriginalJournal) is allowed for an employee advance as for an exchange; any other kind is still refused.
        var noOriginal = Guid.NewGuid();
        await run.ExecuteAsync(InsertAdvanceRejection(noOriginal, "NULL", status: 6));
        var otherKind = await Assert.ThrowsAsync<SqlException>(() =>
            run.ExecuteAsync(InsertAdvanceRejection(Guid.NewGuid(), "NULL", status: 6, kind: "expense-payment")));
        Assert.Equal(547, otherKind.Number);

        var kept = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52682, kept.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'employee-advance'",
            ("@c", CompanyA), ("@e", row)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c AND EventId=@e AND SourceKind=N'employee-advance' AND Status=6",
            ("@c", CompanyA), ("@e", noOriginal)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.FinanceRejectionReversals WHERE CompanyId=@c", ("@c", CompanyA)));
    }

    private static string InsertAdvanceRejection(Guid eventId, string reversalSourceId, int status = 1, string kind = "employee-advance") =>
        "INSERT INTO accounting.FinanceRejectionReversals (CompanyId, EventId, SourceKind, SourceId, RejectedBy, RecordedBy, RejectedAtUtc, "
        + "ReversalOn, Reason, RequestHash, CorrelationId, ReceivedAtUtc, Status, ProposalId, UpdatedAtUtc, ReversalSourceId) VALUES ('"
        + CompanyA.ToString("D") + "', '" + eventId.ToString("D") + "', '" + kind + "', NEWID(), '" + FinanceRejecter.ToString("D") + "', '"
        + FinanceRecorder.ToString("D") + "', SYSUTCDATETIME(), '2026-12-23', N'SENTETIK', REPLICATE('A',64), N'c', SYSUTCDATETIME(), " + status + ", NULL, "
        + "SYSUTCDATETIME(), " + reversalSourceId + ")";
}
