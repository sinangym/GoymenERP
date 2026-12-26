using System.Reflection;
using System.Text.RegularExpressions;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>A Down guard that reads without the range lock lets a row in between its check and its drop.</summary>
public sealed class PurchasingMigrationDownGuardTests
{
    /// <summary>The first migration not on main when this rule was written; the merged ones before it are not edited.</summary>
    private const string First = "20261222125825";

    [Fact]
    public void Every_new_Down_guard_holds_the_rows_it_checks()
    {
        var guards = typeof(PurchasingDbContext).Assembly.GetTypes()
            .Select(type => (Type: type, type.GetCustomAttribute<MigrationAttribute>()?.Id))
            .Where(item => item.Id is not null && string.CompareOrdinal(item.Id, First) >= 0)
            .SelectMany(item => ((Migration)Activator.CreateInstance(item.Type)!).DownOperations.OfType<SqlOperation>()
                .Where(operation => operation.Sql.Contains("THROW", StringComparison.Ordinal)).Select(operation => (item.Id, operation.Sql)))
            .ToArray();
        Assert.Contains(guards, guard => guard.Id!.EndsWith("_AddOrderJointClosures", StringComparison.Ordinal));
        Assert.All(guards, guard =>
        {
            var reads = Regex.Matches(guard.Sql, @"FROM \[purchasing\]\.\[\w+\](?<lock> WITH \(UPDLOCK, HOLDLOCK\))?");
            Assert.NotEmpty(reads);
            Assert.All(reads, read => Assert.True(read.Groups["lock"].Success, $"{guard.Id}: {read.Value}"));
        });
    }
}
