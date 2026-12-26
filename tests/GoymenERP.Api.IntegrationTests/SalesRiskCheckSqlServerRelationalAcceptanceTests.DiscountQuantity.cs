using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D553 + SAT-D555 on a REAL SQL Server through the REAL Sales store.
/// (1) Rev.0's list-less line A is approved for 10 by the manager; the stored approval names 10 and Rev.0. A revision down to 8
///     keeps it (8 ≤ 10); a revision up to 12 drops it — the price and the person who wrote it stay.
/// (2) The order then waits: the preparer and the price's writer (in any text form) are refused and nothing is written, the
///     submit is refused; a second person approves, and the reopened record shows the approval for 12 on its revision.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    /// <summary>Who wrote the fixture line's list-less price (<c>Draft</c>); the run's actor prepared the order.</summary>
    private const string PriceWriter = "SENTETIK-preparer";

    [SqlServerFact]
    public async Task SAT_D553_a_quantity_increase_drops_the_discount_approval_and_its_writer_never_approves_it_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync(CompanyA, new Customer(Guid.NewGuid(), Guid.NewGuid()), "d553", "10");
        var lineA = Assert.Single(approved.Lines).Id;
        await AssertStoredApprovalAsync(run, approved.Id, lineA, ("SENTETIK-manager", "10", 0));

        // (1) 10 → 8: the approval given for 10 covers 8 and stays; the revision goes through its internal approval.
        await ReviseQuantityAsync(run, approved.Id, lineA, "d553x-down", "8");
        await AssertStoredApprovalAsync(run, approved.Id, lineA, ("SENTETIK-manager", "10", 0));
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553x-submit-down"), Hash($"{run.Correlation}-d553x-submit-down"),
                SalesDraftCommands.SubmitV1, approved.Id, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553x-approve-down", actor: "SENTETIK-approver"),
                Hash($"{run.Correlation}-d553x-approve-down"), SalesDraftCommands.ApproveV1, approved.Id,
                (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
        }

        // (1) 8 → 12: above anything approved, so the approval drops (price and writer unchanged).
        await ReviseQuantityAsync(run, approved.Id, lineA, "d553x-up", "12");
        await AssertStoredApprovalAsync(run, approved.Id, lineA, null);
        var audits = await DiscountApprovalAuditsAsync(run, approved.Id);

        // (2) The order waits: neither the preparer nor the price's writer (in any text form) approves it; nothing is written.
        await using (var scope = run.SalesStore(CompanyA))
        {
            foreach (var (key, person) in new[] { ("d553x-preparer", run.Actor), ("d553x-writer", PriceWriter),
                         ("d553x-writer-upper", $" {PriceWriter.ToUpperInvariant()} ") })
            {
                var refused = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.ReviseDraftCommercialAsync(
                    run.SalesEnvelope(key, actor: person), Hash($"{run.Correlation}-{key}"), SalesDraftCommands.ApproveDiscountExceptionsV1,
                    approved.Id, (target, now) =>
                    {
                        target.ApproveDiscountExceptions(target.Version, [new(lineA, "SENTETIK kendi fiyatım")], person, now);
                        return null;
                    }, DiscountApproved, _ => Task.CompletedTask, default, ReplayResult));
                Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor, refused.Code);
            }

            var waiting = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553x-submit-early"),
                Hash($"{run.Correlation}-d553x-submit-early"), SalesDraftCommands.SubmitV1, approved.Id,
                (d, now) => d.Submit(d.Version, run.Actor, now), Submitted));
            Assert.Equal(SalesRuleCodes.DiscountExceptionPending, waiting.Code);
        }

        Assert.Equal(audits, await DiscountApprovalAuditsAsync(run, approved.Id));
        await AssertStoredApprovalAsync(run, approved.Id, lineA, null);

        // (2) A second person approves; the reopened record shows the approval for 12 on Rev.2, and the order goes on.
        await using (var scope = run.SalesStore(CompanyA))
        {
            await ApproveExceptionsAsync(scope, run, "d553x-manager", approved.Id, [new(lineA, "SENTETIK 12 için onay")]);
        }

        await AssertStoredApprovalAsync(run, approved.Id, lineA, ("SENTETIK-manager", "12", 2));
        Assert.Equal(audits + 1, await DiscountApprovalAuditsAsync(run, approved.Id));
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553x-submit"), Hash($"{run.Correlation}-d553x-submit"),
                SalesDraftCommands.SubmitV1, approved.Id, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
        }

        await using (var reader = run.SalesStore(CompanyA))
        {
            var stored = (await reader.Store.FindDraftAsync(approved.Id))!;
            Assert.Equal((InternalApprovalState.PendingApproval, 2, "12"), (stored.ApprovalState, stored.Revision, stored.Lines.Single().QuantityText));
        }
    }

    private static async Task ReviseQuantityAsync(Run run, Guid draftId, Guid lineId, string key, string quantity)
    {
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.ReviseDraftQuantityAsync(run.SalesEnvelope(key), Hash($"{run.Correlation}-{key}"), SalesDraftCommands.ReviseQuantityV1, draftId,
            (d, now) => d.ReviseQuantities(d.Version, [new LineQuantityInput(lineId, quantity,
                decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture))], run.Actor, "SENTETIK miktar", now),
            QuantityRevised, (_, _) => Task.CompletedTask);
    }

    private static async Task AssertStoredApprovalAsync(Run run, Guid draftId, Guid lineId, (string By, string Quantity, int Revision)? expected)
    {
        await using var reader = run.SalesStore(CompanyA);
        var stored = (await reader.Store.FindDraftAsync(draftId))!;
        var check = stored.Lines.Single(line => line.Id == lineId).Commercial.DiscountCheck!;
        // The price and the person who wrote it stay whatever happens to the approval.
        Assert.Equal(("12.50", PriceWriter), (check.UnitPrice, check.CheckedBy));
        if (expected is null)
        {
            Assert.False(check.IsApproved);
            Assert.Equal(((string?)null, (int?)null), (check.ApprovedQuantityText, check.ApprovedRevision));
        }
        else
        {
            Assert.Equal((expected.Value.By, (string?)expected.Value.Quantity, (int?)expected.Value.Revision),
                (check.ApprovedBy, check.ApprovedQuantityText, check.ApprovedRevision));
        }
    }

    private static Task<int> DiscountApprovalAuditsAsync(Run run, Guid draftId) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId] = @id "
            + "AND [EventType] = N'sales.order-draft.discount-exceptions-approved.v1'", ("@id", draftId.ToString("D")));
}
