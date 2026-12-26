using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A13 / inceleme: the remainder-decision boundary finds the deadlock victim (1205) wherever a participant put it — the
/// inner-exception chain or any member of an <see cref="AggregateException"/> — so the boundary retries it instead of turning it
/// into a 503. Synthetic SQL failures only; no database.
/// </summary>
public sealed class SalesStoreDeadlockVictimTests
{
    [Fact]
    public void A_deadlock_victim_is_found_in_the_chain_and_in_every_member_of_an_aggregate_at_any_depth()
    {
        var victim = SqlConcurrencyWrapperPolicyTests.SqlFailure(1205);
        var other = SqlConcurrencyWrapperPolicyTests.SqlFailure(547);

        // The classifier recognises 1205 at the first node of a shape it reviews (the SqlException itself, or a DbUpdate /
        // InvalidOperation wrapper of it) and the boundary rethrows that node, as before.
        Assert.Same(victim, SalesStore.DeadlockVictimIn(victim));
        var participant = new InvalidOperationException("participant", victim);
        Assert.Same(participant, SalesStore.DeadlockVictimIn(new InvalidOperationException("wrapper", participant)));
        // The reviewed case: 1205 is the SECOND member of the aggregate.
        Assert.Same(victim, SalesStore.DeadlockVictimIn(new AggregateException(other, victim)));
        var save = new DbUpdateException("save", victim);
        Assert.Same(save, SalesStore.DeadlockVictimIn(new InvalidOperationException("outer",
            new AggregateException(new InvalidOperationException("first"), save))));
        var nested = new InvalidOperationException("x", victim);
        Assert.Same(nested, SalesStore.DeadlockVictimIn(new AggregateException(new AggregateException(other),
            new AggregateException(nested))));
    }

    [Fact]
    public void A_failure_without_a_deadlock_victim_is_not_retried()
    {
        var other = SqlConcurrencyWrapperPolicyTests.SqlFailure(547);

        Assert.Null(SalesStore.DeadlockVictimIn(other));
        Assert.Null(SalesStore.DeadlockVictimIn(new AggregateException(other, new InvalidOperationException("no sql"))));
        Assert.Null(SalesStore.DeadlockVictimIn(new InvalidOperationException("plain")));
    }
}
