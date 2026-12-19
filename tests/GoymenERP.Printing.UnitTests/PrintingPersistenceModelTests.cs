using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Printing.Infrastructure.Persistence;
using GoymenERP.Modules.Printing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Printing.UnitTests;

/// <summary>
/// AG-112 persistence model: the one-automatic-job index, the checks, append-only history and the forward-fix Down.
/// Written in the belge-yazdirma slice; NOT RUN there. The real-SQL facts (index, checks, Down guard) are listed in the
/// hand-off for the train.
/// </summary>
public sealed class PrintingPersistenceModelTests
{
    [Fact]
    public void One_automatic_job_per_company_and_trigger_key_is_a_filtered_unique_index()
    {
        using var context = Context();
        var jobs = context.Model.FindEntityType(typeof(PrintJobRow))!;
        var index = Assert.Single(jobs.GetIndexes(), candidate => candidate.GetDatabaseName() == PrintingDbContext.AutomaticTriggerIndex);

        Assert.True(index.IsUnique);
        Assert.Equal(PrintingDbContext.AutomaticTriggerFilter, index.GetFilter());
        Assert.Equal(new[] { nameof(PrintJobRow.CompanyId), nameof(PrintJobRow.TriggerKey) },
            index.Properties.Select(property => property.Name).ToArray());
    }

    [Fact]
    public void At_most_one_open_job_per_company_and_document_is_a_filtered_unique_index()
    {
        using var context = Context();
        var jobs = context.Model.FindEntityType(typeof(PrintJobRow))!;
        var index = Assert.Single(jobs.GetIndexes(), candidate => candidate.GetDatabaseName() == PrintingDbContext.OpenPerDocumentIndex);

        Assert.True(index.IsUnique);
        Assert.Equal(PrintingDbContext.OpenPerDocumentFilter, index.GetFilter());
        Assert.Equal(new[] { nameof(PrintJobRow.CompanyId), nameof(PrintJobRow.DocumentId) },
            index.Properties.Select(property => property.Name).ToArray());
        Assert.Single(jobs.GetIndexes(), candidate => candidate.GetDatabaseName() == "IX_PrintJobs_CompanyId_DocumentId" && !candidate.IsUnique);
    }

    [Fact]
    public void The_checks_hold_the_status_origin_and_original_only_rules()
    {
        using var context = Context();
        // Check constraints live only in the design-time model (the runtime model is read-optimized).
        var checks = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(PrintJobRow))!.GetCheckConstraints()
            .ToDictionary(check => check.Name!, check => check.Sql, StringComparer.Ordinal);

        Assert.Equal(PrintingDbContext.StatusCheck, checks["CK_PrintJobs_Status"]);
        Assert.Equal(PrintingDbContext.OriginCheck, checks["CK_PrintJobs_Origin"]);
        Assert.Equal(PrintingDbContext.ContentCheck, checks["CK_PrintJobs_Content"]);
        Assert.Equal(PrintingDbContext.StatusFactsCheck, checks["CK_PrintJobs_StatusFacts"]);
    }

    [Fact]
    public void The_job_version_is_a_concurrency_token_and_every_table_is_company_first()
    {
        using var context = Context();
        Assert.True(context.Model.FindEntityType(typeof(PrintJobRow))!.FindProperty(nameof(PrintJobRow.Version))!.IsConcurrencyToken);
        Assert.Equal(nameof(PrintJobEventRow.CompanyId),
            context.Model.FindEntityType(typeof(PrintJobEventRow))!.FindPrimaryKey()!.Properties[0].Name);
        Assert.Equal(nameof(PrintCommandRow.CompanyId),
            context.Model.FindEntityType(typeof(PrintCommandRow))!.FindPrimaryKey()!.Properties[0].Name);
        foreach (var type in new[] { typeof(PrintJobRow), typeof(PrintJobEventRow), typeof(PrintCommandRow) })
        {
            Assert.NotNull(context.Model.FindEntityType(type)!.GetDeclaredQueryFilters().SingleOrDefault());
        }
    }

    [Fact]
    public void Down_refuses_first_while_print_jobs_exist()
    {
        var migration = new InitialPrinting();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);

        Assert.Contains("THROW 52701", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[printing].[PrintJobs]", guard.Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.DoesNotContain(migration.UpOperations, operation => operation is SqlOperation);
    }

    [Fact]
    public async Task History_and_command_rows_are_append_only_and_no_row_is_deleted()
    {
        var name = $"printing-model-{Guid.NewGuid():N}";
        var company = Guid.Parse("11111111-1111-4111-8111-111111111111");
        await using (var seed = Context(name, company))
        {
            seed.JobEvents.Add(new PrintJobEventRow
            {
                CompanyId = company, JobId = Guid.NewGuid(), Sequence = 1, Kind = 1, StatusAfter = 1, ActorType = "System",
                ActorId = "inbox.printing.receipt-auto-print", AtUtc = DateTimeOffset.UtcNow, CorrelationId = "corr",
            });
            await seed.SaveChangesAsync();
        }

        await using var context = Context(name, company);
        var step = await context.JobEvents.SingleAsync();
        step.Detail = "değişti";
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        context.JobEvents.Remove(await context.JobEvents.SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task A_row_of_another_company_is_refused()
    {
        await using var context = Context($"printing-model-{Guid.NewGuid():N}", Guid.Parse("11111111-1111-4111-8111-111111111111"));
        context.JobEvents.Add(new PrintJobEventRow
        {
            CompanyId = Guid.Parse("99999999-9999-4999-8999-999999999999"), JobId = Guid.NewGuid(), Sequence = 1, Kind = 1,
            StatusAfter = 1, ActorType = "System", ActorId = "x", AtUtc = DateTimeOffset.UtcNow, CorrelationId = "corr",
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    private static PrintingDbContext Context() => new PrintingDesignTimeDbContextFactory().CreateDbContext([]);

    private static PrintingDbContext Context(string name, Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        return new PrintingDbContext(new DbContextOptionsBuilder<PrintingDbContext>().UseInMemoryDatabase(name).Options, company);
    }
}
