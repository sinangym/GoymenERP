using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Invoices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesInvoiceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Two_person_cancellation_declaration_drives_the_cancel_and_blocks_its_down_migration()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(
            new GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations.AddOfficialCancellationDeclarations().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var actor = Guid.NewGuid().ToString("D");
        var second = Guid.NewGuid().ToString("D");
        var invoice = await FinalizedAsync(run, "declared", "SENTETIK-DECL-1", Guid.NewGuid().ToString("D"), "SENTETIK-checker", actor);
        var declaration = SalesOfficialCancellationDeclaration.Enter(Guid.NewGuid(), CompanyA, invoice.Id, 1,
            invoice.Match!.OfficialNo, invoice.Match.Ettn, new DateOnly(2026, 11, 2), "SENTETIK-DOC", actor, DateTimeOffset.UtcNow);
        const string permission = SalesPermissionManifestV1.InvoicesFinalize;
        const string confirm = SalesOfficialCancellationDeclarationCommandsV1.Confirm;

        await using (var scope = run.OfficialStore(CompanyA))
        {
            await scope.Store.EnterDeclarationAsync(run.Envelope("decl-enter", actor: actor, permission: permission), Hash('c'), declaration, _ => Task.CompletedTask);
        }

        await using (var scope = run.OfficialStore(CompanyA))
        {
            var port = new DeclaredSalesOfficialCancellationEvidenceReadPortV1(scope.Store);
            Assert.Equal(SalesOfficialCancellationEvidenceOutcomeV1.NotFound, (await port.ReadAsync(CompanyA,
                SalesOfficialInvoiceKindV1.Normal, invoice.Id, declaration.OfficialInvoiceNo, declaration.Ettn)).Outcome);
            var self = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.DecideDeclarationAsync(
                run.Envelope("decl-self", actor: actor, permission: permission), Hash('d'), confirm, declaration.Id,
                (item, now) => item.Confirm(1, actor, now), _ => Task.CompletedTask));
            Assert.Equal(SalesRuleCodes.InvoiceSelfApproval, self.Code);
        }

        // The database refuses one person even when the row is written around the domain.
        var raw = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE sales.OfficialCancellationDeclarations SET ConfirmedBy=EnteredBy, Status=2 WHERE DeclarationId=@id",
            ("@id", declaration.Id)));
        Assert.Equal(547, raw.Number);

        SalesOfficialInvoiceCancellationEvidenceV1 evidence;
        await using (var scope = run.OfficialStore(CompanyA))
        {
            var envelope = run.Envelope("decl-confirm", actor: second, permission: permission);
            var confirmed = await scope.Store.DecideDeclarationAsync(envelope, Hash('e'), confirm, declaration.Id,
                (item, now) => item.Confirm(1, second, now), _ => Task.CompletedTask);
            Assert.Equal((SalesOfficialCancellationDeclarationStatus.Confirmed, false), (confirmed!.Declaration.Status, confirmed.IsReplay));
            var replay = await scope.Store.DecideDeclarationAsync(envelope, Hash('e'), confirm, declaration.Id,
                (_, _) => throw new InvalidOperationException("a replay decides nothing"), _ => Task.CompletedTask);
            Assert.True(replay!.IsReplay);

            var answer = await new DeclaredSalesOfficialCancellationEvidenceReadPortV1(scope.Store).ReadAsync(CompanyA,
                SalesOfficialInvoiceKindV1.Normal, invoice.Id, declaration.OfficialInvoiceNo, declaration.Ettn);
            Assert.Equal(SalesOfficialCancellationEvidenceOutcomeV1.Available, answer.Outcome);
            evidence = answer.Evidence!;
        }

        // The cancel is its own request, as in the API.
        await using (var scope = run.OfficialStore(CompanyA))
        {
            await scope.Store.RecordAsync(run.Envelope("decl-cancel", actor: actor, permission: permission), Hash('f'),
                SalesOfficialInvoiceKindV1.Normal, invoice.Id, invoice.Version, "SENTETIK", evidence, _ => Task.CompletedTask);
        }

        await using (var scope = run.OfficialStore(CompanyA))
        {
            var late = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.DecideDeclarationAsync(
                run.Envelope("decl-withdraw", actor: actor, permission: permission), Hash('1'),
                SalesOfficialCancellationDeclarationCommandsV1.Withdraw, declaration.Id,
                (item, now) => item.Withdraw(2, actor, "SENTETIK", now), _ => Task.CompletedTask));
            Assert.Equal(SalesRuleCodes.StateConflict, late.Code);
        }

        Assert.Equal(7, await run.ScalarAsync<int>("SELECT State FROM sales.Invoices WHERE Id=@id", ("@id", invoice.Id)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId=@id",
            ("@id", declaration.Id.ToString("D"))));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52747, refused.Number);
    }
}
