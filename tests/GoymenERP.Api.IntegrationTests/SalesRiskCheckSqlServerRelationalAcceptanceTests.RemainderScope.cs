using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D553 on a REAL SQL Server through the REAL Sales store: a list-less line approved for 1 is not raised to 100 by a
/// remainder change (nothing is written; the approved 1 stays in force); the quantity revision raises it, drops the approval and a
/// second person approves 100; then 100 → 80 by a remainder change keeps the approval and 80 → 80 is no change.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D553_a_remainder_change_never_carries_a_line_beyond_its_discount_approval_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync(CompanyA, new Customer(Guid.NewGuid(), Guid.NewGuid()), "d553r-fixture", "1");
        var line = Assert.Single(approved.Lines).Id;
        await AssertStoredApprovalAsync(run, approved.Id, line, ("SENTETIK-manager", "1", 0));

        var before = (await StoredAsync(run, approved.Id)).Version;
        var refused = await Assert.ThrowsAsync<SalesRuleException>(() => RequestRemainderAsync(run, approved.Id, line, "d553r-100", "100", new(0.5m, 0.5m, 0.5m)));
        Assert.Equal(SalesRuleCodes.RemainderExceedsExceptionScope, refused.Code);
        var kept = await StoredAsync(run, approved.Id);
        Assert.Equal((before, "1", InternalApprovalState.Approved), (kept.Version, kept.Lines.Single().QuantityText, kept.ApprovalState));
        Assert.Empty(kept.RemainderChanges);
        await AssertStoredApprovalAsync(run, approved.Id, line, ("SENTETIK-manager", "1", 0));

        // The increase itself is not forbidden: the quantity revision takes it and the exception is decided again for 100.
        await ReviseQuantityAsync(run, approved.Id, line, "d553r-rev", "100");
        await AssertStoredApprovalAsync(run, approved.Id, line, null);
        Assert.Equal("1", Assert.Single((await StoredAsync(run, approved.Id)).ArchivedRevisions).Lines.Single().QuantityText);
        // Until the new approval the dispatch still reads the approved 1: nothing above it can be loaded or shipped.
        Assert.Equal("1", await LoadableQuantityAsync(run, approved.Id, line));
        await using (var scope = run.SalesStore(CompanyA))
        {
            await ApproveExceptionsAsync(scope, run, "d553r-manager", approved.Id, [new(line, "SENTETIK 100 için onay")]);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553r-submit"), Hash($"{run.Correlation}-d553r-submit"),
                SalesDraftCommands.SubmitV1, approved.Id, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("d553r-approve", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-d553r-approve"),
                SalesDraftCommands.ApproveV1, approved.Id, (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
        }

        Assert.Equal("100", await LoadableQuantityAsync(run, approved.Id, line));

        // 100 → 80 keeps the approval for 100; 80 → 80 changes nothing.
        var floor = new RemainderFloor(50m, 50m, 50m);
        await RequestRemainderAsync(run, approved.Id, line, "d553r-80", "80", floor);
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ChangeRemainderAsync(run.SalesEnvelope("d553r-80-ok", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-d553r-80-ok"),
                SalesDraftCommands.ApproveRemainderChangeV1, approved.Id, (d, now) => d.ApproveRemainderChange(d.Version, 1, floor, "SENTETIK-approver", now),
                new("sales.order-draft.remainder-change-approved.v1", "ApproveRemainderChange", "SENTETIK"), (_, _) => Task.CompletedTask);
        }

        Assert.Equal("80", (await StoredAsync(run, approved.Id)).Lines.Single().QuantityText);
        await AssertStoredApprovalAsync(run, approved.Id, line, ("SENTETIK-manager", "100", 1));
        Assert.Equal(SalesRuleCodes.RemainderNoChange,
            (await Assert.ThrowsAsync<SalesRuleException>(() => RequestRemainderAsync(run, approved.Id, line, "d553r-same", "80", floor))).Code);
    }

    /// <summary>
    /// kural: a line command counts by what it wrote, not by its name. A adds a priced line and stays excluded
    /// on it after another person rewrites the price (SAT-D562: on that line only); R only removes a line and may approve the exception a raised quantity asked again.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D553_who_added_a_priced_line_is_refused_and_who_only_removed_a_line_may_approve_on_real_sql()
    {
        const string adder = "SENTETIK-line-adder", rewriter = "SENTETIK-rewriter", remover = "SENTETIK-line-remover";
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync(CompanyA, new Customer(Guid.NewGuid(), Guid.NewGuid()), "d553l", "10");
        var first = Assert.Single(approved.Lines);
        var added = Guid.NewGuid();
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ReviseDraftLinesAsync(run.SalesEnvelope("d553l-add", actor: adder), Hash($"{run.Correlation}-d553l-add"),
                SalesDraftCommands.ReviseLinesV1, approved.Id, (d, now) => d.ReviseLines(d.Version,
                    [new SalesDraftLineInput(added, first.Product, first.OrderUnit, "5", 5m, Commercial: SalesOrderDraft.WithDiscountLimitCheck(
                        new CommercialDraftFields("9", KgUnit, null), SalesDiscountLimit.Undefined, adder, now))], [], adder, "SENTETIK ek satır", now, Day),
                LinesRevised, (_, _) => Task.CompletedTask);
            await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("d553l-price", actor: rewriter), Hash($"{run.Correlation}-d553l-price"),
                SalesDraftCommands.ReviseCommercialV1, approved.Id, (d, now) => d.ReviseCommercial(d.Version,
                    [new(first.Id, new CommercialDraftFields("12.50", KgUnit, null)), new(added, new CommercialDraftFields("8", KgUnit, null))],
                    rewriter, now, SalesDiscountLimit.Undefined),
                new("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK"), _ => Task.CompletedTask);
        }

        // SAT-D562: the revision names both lines, but the first one's price did not change: it keeps its writer.
        var rewritten = (await StoredAsync(run, approved.Id)).Lines;
        Assert.Equal((PriceWriter, rewriter), (rewritten.Single(line => line.Id == first.Id).Commercial.DiscountCheck!.CheckedBy,
            rewritten.Single(line => line.Id == added).Commercial.DiscountCheck!.CheckedBy));
        LineDiscountExceptionApprovalInput[] both = [new(first.Id, "SENTETIK"), new(added, "SENTETIK")];
        Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor,
            (await Assert.ThrowsAsync<SalesRuleException>(() => ApproveAsync(run, approved.Id, "d553l-adder", adder, both))).Code);
        await ApproveAsync(run, approved.Id, "d553l-manager", "SENTETIK-manager", both);
        await SubmitAndApproveAsync(run, approved.Id, "d553l-1");

        // Rev.2: R removes the added line, then the quantity of the first is raised — its exception is asked again.
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ReviseDraftLinesAsync(run.SalesEnvelope("d553l-remove", actor: remover), Hash($"{run.Correlation}-d553l-remove"),
                SalesDraftCommands.ReviseLinesV1, approved.Id, (d, now) => d.ReviseLines(d.Version, [], [new LineRemovalInput(added)], remover,
                    "SENTETIK çıkarma", now, Day), LinesRevised, (_, _) => Task.CompletedTask);
        }

        await ReviseQuantityAsync(run, approved.Id, first.Id, "d553l-raise", "12");
        LineDiscountExceptionApprovalInput[] one = [new(first.Id, "SENTETIK 12 için")];
        // SAT-D562: who priced only the (now removed) other line is not excluded from this one; its own writer still is.
        Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor,
            (await Assert.ThrowsAsync<SalesRuleException>(() => ApproveAsync(run, approved.Id, "d553l-preparer", run.Actor, one))).Code);
        await ApproveAsync(run, approved.Id, "d553l-adder-2", adder, one);
        Assert.Equal(adder, (await StoredAsync(run, approved.Id)).Lines.Single().Commercial.DiscountCheck!.ApprovedBy);

        // Raised again: the approval is asked again; who only removed a line may give it.
        await ReviseQuantityAsync(run, approved.Id, first.Id, "d553l-raise-2", "13");
        await ApproveAsync(run, approved.Id, "d553l-remover", remover, one);
        Assert.Equal(remover, (await StoredAsync(run, approved.Id)).Lines.Single().Commercial.DiscountCheck!.ApprovedBy);
    }

    private static readonly SalesDraftStateAudit LinesRevised = new("sales.order-draft.lines-revised.v1", "ReviseLines", "SENTETIK");

    private static async Task ApproveAsync(Run run, Guid draftId, string key, string person, LineDiscountExceptionApprovalInput[] lines)
    {
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key, actor: person), Hash($"{run.Correlation}-{key}"),
            SalesDraftCommands.ApproveDiscountExceptionsV1, draftId, (target, now) =>
            {
                target.ApproveDiscountExceptions(target.Version, lines, person, now);
                return null;
            }, DiscountApproved, _ => Task.CompletedTask, default, ReplayResult);
    }

    private static async Task SubmitAndApproveAsync(Run run, Guid draftId, string key)
    {
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-submit"), Hash($"{run.Correlation}-{key}-submit"),
            SalesDraftCommands.SubmitV1, draftId, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
        await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-approve", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-{key}-approve"),
            SalesDraftCommands.ApproveV1, draftId, (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
    }

    /// <summary>The line's approved quantity as the loading preparation reads it (the real port over the real store).</summary>
    private static async Task<string> LoadableQuantityAsync(Run run, Guid orderId, Guid lineId)
    {
        await using var scope = run.SalesStore(CompanyA);
        var context = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        context.Set(CompanyA);
        var answer = await new GoymenERP.Modules.Sales.Infrastructure.Persistence.SalesOrderLineReferencePort(scope.Store, context)
            .GetApprovedLineForLoadingAsync(orderId, lineId, Day);
        return Assert.IsType<SalesOrderLineReferenceV1>(answer.Line) is var line ? line.ShippingCapQuantityText ?? line.QuantityText : "";
    }

    private static async Task<SalesOrderDraft> StoredAsync(Run run, Guid draftId)
    {
        await using var reader = run.SalesStore(CompanyA);
        return (await reader.Store.FindDraftAsync(draftId))!;
    }

    private static async Task RequestRemainderAsync(Run run, Guid draftId, Guid line, string key, string quantity, RemainderFloor floor)
    {
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.ChangeRemainderAsync(run.SalesEnvelope(key), Hash($"{run.Correlation}-{key}"), SalesDraftCommands.RequestRemainderChangeV1, draftId,
            (d, now) => d.RequestRemainderChange(d.Version, line, RemainderChangeKind.Revise, quantity,
                decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), "SENTETIK kalan", floor, run.Actor, now),
            new("sales.order-draft.remainder-change-requested.v1", "RequestRemainderChange", "SENTETIK"), (_, _) => Task.CompletedTask);
    }
}
