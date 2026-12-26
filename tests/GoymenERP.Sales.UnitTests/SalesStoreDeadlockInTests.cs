using System.Reflection;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// A13 (SalesStore.DeadlockIn): a deadlock victim (1205) is found in all four shapes — raw, inside the save's
/// DbUpdateException, and either one inside EF Core's InvalidOperationException — and inside an AggregateException; what it
/// hands the remainder decision boundary is the raw 1205, which the boundary's classifier (SqlNumber) reads as a lost race
/// (retry / 409 / 503), never a generic failure. Other numbers and a too-deep chain are not deadlocks.
/// </summary>
public sealed class SalesStoreDeadlockInTests
{
    [Fact]
    public void Every_1205_shape_is_found_and_handed_to_the_boundary_as_the_raw_1205_and_nothing_else_is()
    {
        var sql = SqlFailure(1205);
        Exception[] shapes =
        [
            sql,
            new DbUpdateException("SENTETIK save", sql),
            new InvalidOperationException("SENTETIK query", sql),
            new InvalidOperationException("SENTETIK save wrapper", new DbUpdateException("SENTETIK save", sql)),
            new AggregateException("SENTETIK aggregate", new InvalidOperationException("SENTETIK", new DbUpdateException("SENTETIK", sql))),
        ];
        foreach (var shape in shapes)
        {
            var found = SalesStore.DeadlockIn(shape);
            Assert.Same(sql, found);
            Assert.Equal(1205, SalesStore.SqlNumber(found!));
        }

        Assert.Null(SalesStore.DeadlockIn(new DbUpdateException("SENTETIK duplicate", SqlFailure(2627))));
        Assert.Null(SalesStore.DeadlockIn(new InvalidOperationException("SENTETIK programming fault")));
        Assert.Null(SalesStore.DeadlockIn(null));
        Exception deep = sql;
        for (var i = 0; i < 16; i++) deep = new InvalidOperationException("SENTETIK wrapper", deep);
        Assert.Null(SalesStore.DeadlockIn(deep));
    }

    private static SqlException SqlFailure(int number)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var error = typeof(SqlError).GetConstructor(hidden,
                [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(Exception)])
            ?.Invoke([number, (byte)51, (byte)13, "SENTETIK", "SENTETIK SQL failure", string.Empty, 0, null])
            ?? throw new InvalidOperationException("SqlError constructor is not available.");
        var errors = typeof(SqlErrorCollection).GetConstructor(hidden, Type.EmptyTypes)?.Invoke(null)
            ?? throw new InvalidOperationException("SqlErrorCollection constructor is not available.");
        (typeof(SqlErrorCollection).GetMethod("Add", hidden, [typeof(SqlError)])
            ?? throw new InvalidOperationException("SqlErrorCollection.Add is not available.")).Invoke(errors, [error]);
        return typeof(SqlException).GetMethod("CreateException", BindingFlags.Static | BindingFlags.NonPublic,
                [typeof(SqlErrorCollection), typeof(string)])?.Invoke(null, [errors, "16.00.0000"]) as SqlException
            ?? throw new InvalidOperationException("SqlException.CreateException is not available.");
    }
}
