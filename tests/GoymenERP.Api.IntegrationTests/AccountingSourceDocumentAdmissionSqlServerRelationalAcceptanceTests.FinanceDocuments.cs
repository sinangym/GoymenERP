using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    /// <summary>AG-078: a missing owner, an owner of both kinds, a finance document with VAT and half a profile are refused by the database.</summary>
    [SqlServerFact]
    public async Task Finance_documents_name_one_owner_and_carry_no_VAT_and_the_Down_guard_keeps_frozen_waiting_content()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        Assert.Equal(AccountingSourceDocumentAdmissionOutcomeV1.Admitted, (await run.AdmitAsync(CompanyA, Request(CompanyA))).Outcome);
        var guard = Assert.IsType<SqlOperation>(new AddFinanceSourceVouchers().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        foreach (var refused in new[]
        {
            "UPDATE accounting.SourceDocumentVoucherDrafts SET PartyId = NULL",
            "UPDATE accounting.SourceDocumentVoucherDrafts SET EmployeeId = NEWID()",
            "UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'expense-claim-offset'",
            "UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'expense-claim-offset', PartyId = NULL",
            "UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'party-payment'",
            "UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'company-card-spend'",
            "UPDATE accounting.SourceDocumentAdmissions SET RequestJson = N'not json'",
            "UPDATE accounting.SourceDocumentAdmissions SET OwnerProfileId = N'SENTETIK'",
            "UPDATE accounting.SourceDocumentAdmissions SET OwnerProfileVersion = N'1'",
        })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(refused))).Number);
        }

        await run.ExecuteAsync("UPDATE accounting.SourceDocumentAdmissions SET RequestJson = N'{}'");
        Assert.Equal(52625, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentAdmissions WHERE RequestJson = N'{}'"));
        await run.ExecuteAsync("UPDATE accounting.SourceDocumentAdmissions SET RequestJson = NULL");
        await run.ExecuteAsync("UPDATE accounting.SourceDocumentVoucherDrafts SET DocumentKind = N'expense-claim-offset', PartyId = NULL, EmployeeId = NEWID()");
        Assert.Equal(52625, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
    }
}
