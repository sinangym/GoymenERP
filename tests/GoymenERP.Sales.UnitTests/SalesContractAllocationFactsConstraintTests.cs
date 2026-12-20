using System.Runtime.CompilerServices;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// R18 (Sinan decision 12, 20 Dec 2026) — CK_ContractAllocationRevisions_Facts carries the approval evidence rule of the domain
/// as far as a column can: a positive revision (first bind, increase, re-bind) names the covering order revision AND its approver,
/// each explicitly NOT NULL (revision 0 allowed, never negative; approver non-blank and never the actor); a negative revision
/// (decrease, withdrawal, release) names neither. The submitter ≠ approver rule and the approval covering the new total stay in
/// the domain (no column). The real-SQL half is <c>Scenarios/R18_ContractAllocationRevisionFacts.sql</c> (isolated, synthetic).
/// </summary>
public sealed class SalesContractAllocationFactsConstraintTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 12, 20);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Account = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Profile = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid Ton = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Product = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private const string Seller = "synthetic-seller";
    private const string Planner = "synthetic-planner";
    private const string OrderApprover = "synthetic-order-approver";

    [Fact]
    public void The_constraint_requires_both_evidence_facts_on_every_positive_revision_and_neither_on_a_negative_one()
    {
        var constraint = SalesDbContext.ContractAllocationRevisionFactsConstraint;

        Assert.Contains("([Delta] > 0 AND [CoveredByOrderRevision] IS NOT NULL AND [CoveredByOrderRevision] >= 0 "
            + "AND [CoveredByApprover] IS NOT NULL AND LEN([CoveredByApprover]) > 0 "
            + "AND [CoveredByApprover] COLLATE Latin1_General_100_BIN2 <> [RecordedBy] COLLATE Latin1_General_100_BIN2)",
            constraint, StringComparison.Ordinal);
        Assert.Contains("OR ([Delta] < 0 AND [CoveredByOrderRevision] IS NULL AND [CoveredByApprover] IS NULL))", constraint,
            StringComparison.Ordinal);
        // The old disjunct "both NULL, whatever the delta" let a positive revision through without evidence.
        Assert.DoesNotContain("(([CoveredByOrderRevision] IS NULL AND [CoveredByApprover] IS NULL) OR", constraint,
            StringComparison.Ordinal);
        // The unchanged facts stay: no zero delta, the first revision is the bind, a withdrawal leaves 0, texts non-blank.
        Assert.StartsWith("[Revision] >= 1 AND [Sequence] >= 1 AND [Quantity] >= 0 AND [Delta] <> 0 AND [Change] IN (1, 2, 3, 4) "
            + "AND (([Revision] = 1 AND [Change] = 1 AND [Quantity] > 0 AND [Delta] = [Quantity]) OR ([Revision] > 1 AND [Change] <> 1)) "
            + "AND ([Change] <> 3 OR [Quantity] = 0) "
            + "AND ([Reason] IS NULL OR LEN([Reason]) > 0) AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 ", constraint,
            StringComparison.Ordinal);
    }

    [Fact]
    public void The_migration_and_the_model_carry_the_same_constraint_and_the_real_sql_script_tests_it_verbatim()
    {
        var table = Assert.Single(new AddContractCommitments().UpOperations.OfType<CreateTableOperation>(),
            candidate => candidate.Name == "ContractAllocationRevisions");
        Assert.Equal(SalesDbContext.ContractAllocationRevisionFactsConstraint,
            Assert.Single(table.CheckConstraints, check => check.Name == "CK_ContractAllocationRevisions_Facts").Sql);

        using var context = new SalesDesignTimeDbContextFactory().CreateDbContext([]);
        var entity = context.GetService<IDesignTimeModel>().Model.GetEntityTypes().Single(type => type.GetTableName() == "ContractAllocationRevisions");
        Assert.Equal(SalesDbContext.ContractAllocationRevisionFactsConstraint,
            Assert.Single(entity.GetCheckConstraints(), check => check.Name == "CK_ContractAllocationRevisions_Facts").Sql);
        Assert.False(context.Database.HasPendingModelChanges());

        var script = File.ReadAllText(Path.Combine(ScenarioDirectory(), "R18_ContractAllocationRevisionFacts.sql"));
        Assert.Contains($"CHECK ({SalesDbContext.ContractAllocationRevisionFactsConstraint}));", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_revision_the_domain_writes_satisfies_the_evidence_rule()
    {
        var commitment = Commitment();
        var allocation = Guid.NewGuid();
        var released = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();

        commitment.Bind(1, allocation, Line(30m, lineId, orderId, revision: 0), 20m, Seller, T0);
        commitment.Revise(2, allocation, Line(30m, lineId, orderId, revision: 1), 22m, Seller, null, T0);
        commitment.Revise(3, allocation, Line(30m, lineId, orderId, revision: 1, approvedBy: Seller), 21m, Seller, null, T0);
        commitment.Withdraw(4, allocation, Seller, "SENTETIK müşteri vazgeçti", T0);
        commitment.Revise(5, allocation, Line(30m, lineId, orderId, revision: 2), 5m, Seller, "SENTETIK yeniden", T0);
        commitment.Bind(6, released, Line(40m, revision: 0), 40m, Seller, T0);
        Assert.NotNull(commitment.Release(released, 15m, Planner, "SENTETIK kapama", T0));

        Assert.All(commitment.Revisions, revision =>
        {
            if (revision.Delta > 0m)
            {
                Assert.NotNull(revision.CoveredByOrderRevision);
                Assert.True(revision.CoveredByOrderRevision >= 0);
                Assert.False(string.IsNullOrWhiteSpace(revision.CoveredByApprover));
                Assert.NotEqual(revision.RecordedBy, revision.CoveredByApprover);
            }
            else
            {
                Assert.True(revision.Delta < 0m);
                Assert.Null(revision.CoveredByOrderRevision);
                Assert.Null(revision.CoveredByApprover);
            }
        });
        Assert.Equal(4, commitment.Revisions.Count(revision => revision.Delta > 0m));
        Assert.Equal(3, commitment.Revisions.Count(revision => revision.Delta < 0m));
    }

    [Fact]
    public void A_hundred_t_baglanti_with_twenty_t_bound_moves_plus_two_once_only_under_the_new_twenty_two_t_approval()
    {
        var commitment = Commitment();
        var allocation = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        commitment.Bind(1, allocation, Line(20m, lineId, orderId, revision: 0), 20m, Seller, T0);
        Assert.Equal(80m, commitment.Remaining);

        // The old 20 t approval does not cover 22 t: refused, nothing moves.
        Assert.Equal(SalesRuleCodes.ContractAllocationAboveLine,
            CodeOf(() => commitment.Revise(2, allocation, Line(20m, lineId, orderId, revision: 0), 22m, Seller, null, T0)));
        Assert.Equal(80m, commitment.Remaining);

        // The new 22 t revision approved by someone else: +2 t once, 78 t remaining, the evidence names that revision.
        var increase = commitment.Revise(2, allocation, Line(22m, lineId, orderId, revision: 1), 22m, Seller, null, T0);
        Assert.Equal((2m, 1, OrderApprover), (increase.Delta, increase.CoveredByOrderRevision, increase.CoveredByApprover));
        Assert.Equal(78m, commitment.Remaining);

        // The same 22 t again moves nothing a second time.
        Assert.Equal(SalesRuleCodes.ContractAllocationUnchanged,
            CodeOf(() => commitment.Revise(3, allocation, Line(22m, lineId, orderId, revision: 1), 22m, Seller, null, T0)));
        Assert.Equal(78m, commitment.Remaining);

        // A decrease carries no evidence of the earlier approval.
        var decrease = commitment.Revise(3, allocation, Line(22m, lineId, orderId, revision: 1), 21m, Seller, null, T0);
        Assert.Equal((-1m, (int?)null, (string?)null), (decrease.Delta, decrease.CoveredByOrderRevision, decrease.CoveredByApprover));
        Assert.Equal(79m, commitment.Remaining);
    }

    private static SalesContract ActiveContract() => SalesContract.Create(Guid.NewGuid(), Company, 1, Party, Account,
        new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Profile, "3", Day, true, new DateOnly(2026, 9, 1),
            null, 2),
        new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null,
        Seller, T0);

    private static SalesContractCommitment Commitment() => SalesContractCommitment.Create(ActiveContract(), Ton, 100m, Seller, T0);

    private static SalesContractBindableLine Line(decimal quantity, Guid? lineId = null, Guid? orderId = null, int revision = 0,
        string approvedBy = OrderApprover) =>
        new(Company, orderId ?? Guid.NewGuid(), lineId ?? Guid.NewGuid(), Party, Account, Product, Ton, quantity, 3, true)
        {
            ApprovedBy = approvedBy, SubmittedBy = "synthetic-order-preparer", ApprovedRevision = revision,
        };

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static string ScenarioDirectory([CallerFilePath] string path = "") =>
        Path.Combine(Path.GetDirectoryName(path)!, "Scenarios");
}
