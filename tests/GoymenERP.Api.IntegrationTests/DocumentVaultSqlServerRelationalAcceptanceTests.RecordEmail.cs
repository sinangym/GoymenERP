using GoymenERP.Modules.Documents.Domain;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Documents.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class DocumentVaultSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Record_email_kind_Down_preserves_native_vault_history_and_refuses_52379()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddRecordEmailContentKind().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        // SQL storage/Down fixture only. Native approved policy admission has separate archive owner tests.
        var ownerKind = DocumentOwnerLinkKindsV1.CounterpartyParty;
        var content = DocumentRecordEmailContentV1.Serialize(new(DocumentRecordEmailContentV1.Format,
            CompanyA, ownerKind, PartyA, Guid.NewGuid(), "outgoing", "SENTETIK kaynak", "SENTETIK pasif yazışma",
            ["synthetic@example.invalid"], [], new(CompanyA, ownerKind, PartyA, "SYN-policy", "1", "SYN-DOWN-ONLY")));
        await using (var scope = run.Store(CompanyA))
            await scope.Store.StoreUploadAsync(run.Envelope("record-email-down"), Hash("record-email-down"),
                Upload(CompanyA, PartyA, content, "Kaynak.goymen-email", kind: DocumentFileKind.RecordEmail), PermitWriteAsync);
        var error = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52379, error.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM documents.ContentBlobs WHERE ContentKind=8"));
        Assert.Equal((1, 1, 1, 1, 1), await run.CountsAsync());
    }
}
