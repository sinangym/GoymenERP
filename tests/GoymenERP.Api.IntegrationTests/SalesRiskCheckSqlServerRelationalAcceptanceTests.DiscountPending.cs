using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// finding on a REAL SQL Server through the REAL Sales store: the discount-exception approval
/// names the over-limit lines NOT YET approved. Rev.0 has A at a list-less price with its exception approved; Rev.1 adds X at a
/// list-less price — only X is approved (naming A, or leaving X out, is refused and nothing is written) and the order submits.
/// Rev.2 is a price revision (it names every line and, under today's rule, replaces every named line's check): A gets a new
/// price, X keeps its price, and both are asked again — naming one is refused. After a reload the approvals are what was written.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit DiscountApproved = new("sales.order-draft.discount-exceptions-approved.v1",
        "ApproveDiscountExceptions", "SENTETIK");

    [SqlServerFact]
    public async Task A2_finding_4_only_the_over_limit_lines_not_yet_approved_are_named_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync(CompanyA, new Customer(Guid.NewGuid(), Guid.NewGuid()), "f4", "10");
        var lineA = Assert.Single(approved.Lines).Id;
        var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
        var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
        var x = new SalesDraftLineInput(Guid.NewGuid(), new ProductSnapshot(OtherProductForCash, "7", "GDC-002", "Sentetik bant 2", Day, binding,
            binding, binding), unit, "5", 5m, Day.AddDays(3), Commercial: SalesOrderDraft.WithDiscountLimitCheck(
                new CommercialDraftFields("12.50", KgUnit, null), SalesDiscountLimit.Undefined, "SENTETIK-preparer", T0));

        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ReviseDraftLinesAsync(run.SalesEnvelope("f4x-lines"), Hash($"{run.Correlation}-f4-lines"), SalesDraftCommands.ReviseLinesV1,
                approved.Id, (d, now) => d.ReviseLines(d.Version, [x], [], run.Actor, "SENTETIK ek satır", now, Day), LinesRevisedForCash,
                (_, _) => Task.CompletedTask);

            // Naming the approved A (alone or beside X) is refused; nothing is written.
            foreach (var (key, inputs) in new (string, LineDiscountExceptionApprovalInput[])[]
            {
                ("f4x-only-a", [new(lineA, "SENTETIK")]),
                ("f4x-a-and-x", [new(lineA, "SENTETIK"), new(x.LineId, "SENTETIK")]),
            })
            {
                var refused = await Assert.ThrowsAsync<SalesRuleException>(() => ApproveExceptionsAsync(scope, run, key, approved.Id, inputs));
                Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, refused.Code);
            }

            var withX = await ApproveExceptionsAsync(scope, run, "f4x-x", approved.Id, [new(x.LineId, "SENTETIK ek satır fiyatı")]);
            Assert.All(withX!.Draft.Lines, line => Assert.True(line.Commercial.DiscountCheck!.IsApproved));
            var submitted = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("f4x-submit"), Hash($"{run.Correlation}-f4-submit"),
                SalesDraftCommands.SubmitV1, approved.Id, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            Assert.Equal(InternalApprovalState.PendingApproval, submitted!.Draft.ApprovalState);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("f4x-approve", actor: "SENTETIK-approver"),
                Hash($"{run.Correlation}-f4-approve"), SalesDraftCommands.ApproveV1, approved.Id,
                (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
        }

        // Rev.0's approval and X's: the refused attempts wrote none.
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId] = @id "
            + "AND [EventType] = N'sales.order-draft.discount-exceptions-approved.v1'", ("@id", approved.Id.ToString("D"))));

        // Rev.2: a price revision (A 12.60, X unchanged) drops both approvals today, so both are named.
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("f4x-price"), Hash($"{run.Correlation}-f4-price"),
                SalesDraftCommands.ReviseCommercialV1, approved.Id, (d, now) => d.ReviseCommercial(d.Version,
                    [new LineCommercialInput(lineA, SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("12.60", KgUnit, null),
                        SalesDiscountLimit.Undefined, run.Actor, now)),
                     new LineCommercialInput(x.LineId, d.Lines.Single(line => line.Id == x.LineId).Commercial)], run.Actor, now),
                new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK"), _ => Task.CompletedTask);
            var missing = await Assert.ThrowsAsync<SalesRuleException>(() => ApproveExceptionsAsync(scope, run, "f4x-a-again", approved.Id,
                [new(lineA, "SENTETIK")]));
            Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, missing.Code);
            await ApproveExceptionsAsync(scope, run, "f4x-both", approved.Id, [new(lineA, "SENTETIK yeni fiyat"), new(x.LineId, "SENTETIK")]);
        }

        await using (var reader = run.SalesStore(CompanyA))
        {
            var stored = (await reader.Store.FindDraftAsync(approved.Id))!;
            Assert.Equal((2, 2), (stored.Revision, stored.Lines.Count));
            Assert.All(stored.Lines, line => Assert.True(line.Commercial.DiscountCheck!.IsApproved));
            Assert.Equal("12.60", stored.Lines.Single(line => line.Id == lineA).Commercial.UnitPrice);
        }

        // Rev.0's approval, X's and A's again: three, the refused attempts wrote none.
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityId] = @id "
            + "AND [EventType] = N'sales.order-draft.discount-exceptions-approved.v1'", ("@id", approved.Id.ToString("D"))));
    }

    private static Task<SalesDraftStateResult?> ApproveExceptionsAsync(SalesScope scope, Run run, string key, Guid draftId,
        LineDiscountExceptionApprovalInput[] inputs) =>
        scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key, actor: "SENTETIK-manager"), Hash($"{run.Correlation}-{key}"),
            SalesDraftCommands.ApproveDiscountExceptionsV1, draftId, (target, now) =>
            {
                target.ApproveDiscountExceptions(target.Version, inputs, "SENTETIK-manager", now);
                return null;
            }, DiscountApproved, _ => Task.CompletedTask, default, ReplayResult);
}
