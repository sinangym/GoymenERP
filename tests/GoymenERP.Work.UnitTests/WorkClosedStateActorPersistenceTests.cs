using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Work.Infrastructure.Persistence;
using GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Work.UnitTests;

public sealed class WorkClosedStateActorPersistenceTests
{
    private static readonly Guid Company = Guid.Parse("aaaaaaaa-0000-4000-8000-0000000000f2");

    [Theory]
    [InlineData(2, false, "null")][InlineData(2, true, "null")]
    [InlineData(3, false, "null")][InlineData(3, true, "null")]
    [InlineData(2, false, "empty")][InlineData(2, true, "empty")]
    [InlineData(3, false, "empty")][InlineData(3, true, "empty")]
    [InlineData(2, false, "foreign")][InlineData(2, true, "foreign")]
    [InlineData(3, false, "foreign")][InlineData(3, true, "foreign")]
    public async Task Closed_task_actor_is_not_unknown_empty_or_another_person_before_any_SQL(int status, bool added, string actor)
    {
        await using var database = Database();
        var row = new WorkTaskRow
        {
            CompanyId = Company, Id = Guid.NewGuid(), Title = "SENTETIK", AssignerUserId = Guid.NewGuid(),
            AssigneeUserId = Guid.NewGuid(), Status = 1, Version = 1, RowVersion = [1], CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        if (!added) database.Attach(row);
        row.Status = status; row.Version = 2; row.ClosedAtUtc = DateTimeOffset.UtcNow;
        row.ClosedByUserId = Actor(actor);
        row.CancelReason = status == 3 ? "SENTETIK cancel" : null;
        if (added) database.Add(row);
        await Assert.ThrowsAsync<InvalidOperationException>(() => database.SaveChangesAsync());
        Assert.Same(row, Assert.Single(database.ChangeTracker.Entries()).Entity);
        Assert.Equal(added ? EntityState.Added : EntityState.Modified, database.Entry(row).State);
    }

    [Theory]
    [InlineData(false, "null")][InlineData(true, "null")]
    [InlineData(false, "empty")][InlineData(true, "empty")]
    [InlineData(false, "foreign")][InlineData(true, "foreign")]
    public async Task Owner_deletion_actor_is_not_unknown_empty_or_another_person_before_any_SQL(bool added, string actor)
    {
        await using var database = Database();
        var now = DateTimeOffset.UtcNow;
        var row = new WorkAssistantMemoryEntryRow
        {
            CompanyId = Company, Id = Guid.NewGuid(), OwnerUserId = Guid.NewGuid(), Kind = 1, Body = "SENTETIK",
            State = 1, Version = 1, CorrelationId = "SENTETIK", CreatedAtUtc = now, UpdatedAtUtc = now,
            ExpiresAtUtc = now.AddYears(1), RowVersion = [1],
        };
        if (!added) database.Attach(row);
        row.State = 2; row.Version = 2; row.EndedAtUtc = now.AddMinutes(1); row.EndedByUserId = Actor(actor);
        if (added) database.Add(row);
        await Assert.ThrowsAsync<InvalidOperationException>(() => database.SaveChangesAsync());
        Assert.Same(row, Assert.Single(database.ChangeTracker.Entries()).Entity);
        Assert.Equal(added ? EntityState.Added : EntityState.Modified, database.Entry(row).State);
    }

    [Fact]
    public void Runtime_SQL_checks_explicitly_require_the_actor_in_every_closed_equality_arm()
    {
        using var database = Database();
        Assert.False(database.Database.HasPendingModelChanges());
        var model = database.GetService<IDesignTimeModel>().Model;
        var task = Assert.Single(model.FindEntityType(typeof(WorkTaskRow))!.GetCheckConstraints(), item => item.Name == "CK_WorkTasks_State").Sql;
        Assert.Equal(2, task.Split("[ClosedByUserId] IS NOT NULL", StringSplitOptions.None).Length - 1);
        Assert.Contains("[ClosedByUserId] = [AssigneeUserId]", task, StringComparison.Ordinal);
        Assert.Contains("[ClosedByUserId] = [AssignerUserId]", task, StringComparison.Ordinal);
        var memory = Assert.Single(model.FindEntityType(typeof(WorkAssistantMemoryEntryRow))!.GetCheckConstraints(),
            item => item.Name == "CK_WorkAssistantMemoryEntries_State").Sql;
        Assert.Equal(2, memory.Split("[EndedByUserId] IS NOT NULL", StringSplitOptions.None).Length - 1);
        Assert.Contains("[EndedByUserId] = [OwnerUserId]", memory, StringComparison.Ordinal);
    }

    [Fact]
    public void Forward_migration_locks_and_refuses_invalid_history_before_check_changes_and_protects_closed_history_on_Down()
    {
        var migration = new RequireWorkClosedStateActors();
        var up = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
        var down = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        foreach (var guard in new[] { up, down })
        {
            Assert.Contains("[work].[Tasks] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
            Assert.Contains("[work].[AssistantMemoryEntries] WITH (UPDLOCK, HOLDLOCK)", guard, StringComparison.Ordinal);
            Assert.DoesNotContain("UPDATE ", guard, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DELETE ", guard, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Contains("THROW 52451", up, StringComparison.Ordinal);
        Assert.Contains("[ClosedByUserId] IS NULL", up, StringComparison.Ordinal);
        Assert.Contains("[ClosedByUserId] <> [AssigneeUserId]", up, StringComparison.Ordinal);
        Assert.Contains("[ClosedByUserId] <> [AssignerUserId]", up, StringComparison.Ordinal);
        Assert.Contains("[EndedByUserId] IS NULL", up, StringComparison.Ordinal);
        Assert.Contains("[EndedByUserId] <> [OwnerUserId]", up, StringComparison.Ordinal);
        Assert.Contains("THROW 52452", down, StringComparison.Ordinal);
        Assert.Contains("[Status] IN (2, 3)", down, StringComparison.Ordinal);
        Assert.Contains("[State] = 2", down, StringComparison.Ordinal);
        Assert.Equal(5, migration.UpOperations.Count); Assert.Equal(5, migration.DownOperations.Count);
        Assert.Equal(2, migration.UpOperations.OfType<DropCheckConstraintOperation>().Count());
        Assert.Equal(2, migration.DownOperations.OfType<DropCheckConstraintOperation>().Count());
        var checks = migration.UpOperations.OfType<AddCheckConstraintOperation>().ToArray();
        Assert.Equal(WorkDbContext.TaskStateCheck, Assert.Single(checks, x => x.Name == "CK_WorkTasks_State").Sql);
        Assert.Equal(WorkDbContext.AssistantMemoryEntryStateCheck,
            Assert.Single(checks, x => x.Name == "CK_WorkAssistantMemoryEntries_State").Sql);
        Assert.DoesNotContain(migration.UpOperations, x => x is AddColumnOperation or CreateTableOperation or DropTableOperation);
    }

    private static Guid? Actor(string value) => value switch { "null" => null, "empty" => Guid.Empty, _ => Guid.NewGuid() };
    private static WorkDbContext Database()
    {
        var company = new CompanyContext(); company.Set(Company);
        return new(new DbContextOptionsBuilder<WorkDbContext>().UseSqlServer("Server=invalid;Database=NOT_ENV;").Options, company);
    }
}
