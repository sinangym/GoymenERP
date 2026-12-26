using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D553 / SAT-D562 on a REAL SQL Server through the real Sales service and store: the discount approval
/// reads, in the approval command itself, everyone who prepared the order or wrote THIS line's price or discount. (1) The preparer writes 80, X writes 79, Y writes 78: X is refused (an intermediate writer the line no longer
/// names), in any letter case or spacing, and nothing is written; Z approves. (2) W writes the list price without a discount (no
/// check is needed), V adds a discount over the limit: W is refused, Z approves. The refusal says why in the user's words.
/// </summary>
public sealed partial class SalesDiscountExceptionSqlServerRelationalAcceptanceTests
{
    private const string WriterX = "SENTETIK-writer-x";
    private const string WriterY = "SENTETIK-writer-y";
    private const string ApproverZ = "SENTETIK-approver-z";

    [SqlServerFact]
    public async Task SAT_D553_every_writer_of_the_order_in_any_revision_is_refused_and_another_person_approves_on_real_sql()
    {
        await using var run = await Run.StartAsync();

        // (1) 80 by the preparer → 79 by X → 78 by Y (list-less prices: every one needs the exception approval).
        var intermediate = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15");
        intermediate = await WritePriceAsync(run, intermediate, WriterX, new CommercialDraftFields("79", KgUnit, "15"), SalesDiscountLimit.Undefined);
        intermediate = await WritePriceAsync(run, intermediate, WriterY, new CommercialDraftFields("78", KgUnit, "15"), SalesDiscountLimit.Undefined);
        Assert.Equal(WriterY, Assert.Single(intermediate.Lines).Commercial.DiscountCheck!.CheckedBy);
        foreach (var person in new[] { WriterX, $" {WriterX.ToUpperInvariant()} ", WriterY, run.Actor })
        {
            await AssertWriterRefusedAsync(run, intermediate, person);
        }

        await ApproveAsAsync(run, intermediate, ApproverZ);

        // (2) W writes the list price without a discount (no check), V adds 15 % over the 10 % limit.
        var reference = new PriceReferenceSnapshot(Guid.NewGuid(), "SENTETIK liste", 1, Day.AddDays(-1), Day.AddDays(30),
            "TRY", KgUnit, "100", null, "ExcludingVat", "0", null);
        var listed = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"));
        listed = await WritePriceAsync(run, listed, "SENTETIK-list-writer-w", new CommercialDraftFields("100", KgUnit, null, reference),
            SalesDiscountLimit.Defined(10m, MoneyProfile, 1));
        Assert.Null(Assert.Single(listed.Lines).Commercial.DiscountCheck);
        listed = await WritePriceAsync(run, listed, "SENTETIK-discount-writer-v", new CommercialDraftFields("100", KgUnit, "15", reference),
            SalesDiscountLimit.Defined(10m, MoneyProfile, 1));
        Assert.Equal("SENTETIK-discount-writer-v", Assert.Single(listed.Lines).Commercial.DiscountCheck!.CheckedBy);
        await AssertWriterRefusedAsync(run, listed, "SENTETIK-list-writer-w");
        await AssertWriterRefusedAsync(run, listed, "SENTETIK-discount-writer-v");
        await ApproveAsAsync(run, listed, ApproverZ);
    }

    /// <summary>
    /// SAT-D562, two lines A and B: (1) Q raises A — the earlier approval drops and Q may not give the new one
    /// (nothing written), Z may; (2) R then raises B — Q, who worked on A only, approves B, and R may not; (3) X rewrites A's price —
    /// X may not approve A's exception, but once R raises B, X approves B; (4) on the approved order Q raises A and withdraws the revision —
    /// the approval stands again, and when R raises A, Q may approve it.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_the_raiser_of_a_line_is_refused_another_person_approves_and_an_unrelated_lines_editor_may_on_real_sql()
    {
        const string raiserQ = "SENTETIK-raiser-q";
        const string raiserR = "SENTETIK-raiser-r";
        await using var run = await Run.StartAsync();
        var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15", lines: 2);
        var (a, b) = (draft.Lines[0].Id, draft.Lines[1].Id);
        await ApproveNextAsync(run, draft, ApproverZ);

        // (1)
        draft = await RaiseAsync(run, draft.Id, a, raiserQ);
        Assert.Equal((false, true), (Check(draft, a).IsApproved, Check(draft, b).IsApproved));
        await AssertWriterRefusedAsync(run, draft, raiserQ);
        await AssertWriterRefusedAsync(run, draft, $" {raiserQ.ToUpperInvariant()} ");
        await ApproveNextAsync(run, draft, ApproverZ);

        // (2)
        draft = await RaiseAsync(run, draft.Id, b, raiserR);
        await AssertWriterRefusedAsync(run, draft, raiserR);
        await ApproveNextAsync(run, draft, raiserQ);

        // (3) The price revision asks both lines again; X is refused for A, and approves B when only B waits.
        draft = await PricesAsync(run, draft.Id, WriterX, (a, new CommercialDraftFields("99", KgUnit, "15")));
        await AssertWriterRefusedAsync(run, draft, WriterX);
        await ApproveNextAsync(run, draft, ApproverZ);
        draft = await RaiseAsync(run, draft.Id, b, raiserR);
        await ApproveNextAsync(run, draft, WriterX);

        // (4)
        await using (var raw = run.SalesStore(CompanyA))
        {
            foreach (var (command, actor, change) in new (string, string, Action<SalesOrderDraft, DateTimeOffset>)[]
                     {
                         (SalesDraftCommands.SubmitV1, run.Actor, (actual, now) => actual.Submit(actual.Version, run.Actor, now)),
                         (SalesDraftCommands.ApproveV1, "SENTETIK-order-approver", (actual, now) => actual.Approve(actual.Version, "SENTETIK-order-approver", now)),
                     })
            {
                var key = $"{command}-{Guid.NewGuid():N}";
                Assert.NotNull(await raw.Store.UpdateDraftStateAsync(run.SalesEnvelope(key, actor: actor), Hash(key), command, draft.Id, change,
                    new SalesDraftStateAudit("sales.order-draft.state.v1", "State", "SENTETIK")));
            }
        }

        draft = await RaiseAsync(run, draft.Id, a, raiserQ);
        Assert.False(Check(draft, a).IsApproved);
        await using (var raw = run.SalesStore(CompanyA))
        {
            var key = $"withdraw-{Guid.NewGuid():N}";
            draft = (await raw.Store.WithdrawPendingRevisionAsync(run.SalesEnvelope(key, actor: raiserQ), Hash(key), draft.Id,
                (actual, now) => actual.WithdrawPendingRevision(actual.Version, raiserQ, "SENTETIK vazgeçildi", new Dictionary<Guid, decimal>(), now),
                new SalesDraftStateAudit("sales.order-draft.revision-withdrawn.v1", "WithdrawRevision", "SENTETIK"), (_, _) => Task.CompletedTask))!.Draft;
        }

        Assert.Equal(("Approved", true), (draft.ApprovalState.ToString(), Check(draft, a).IsApproved));
        draft = await RaiseAsync(run, draft.Id, a, raiserR);
        await AssertWriterRefusedAsync(run, draft, raiserR);
        await ApproveNextAsync(run, draft, raiserQ);
    }

    /// <summary>
    /// inceleme (26 Dec 2026): in ONE command X moves A to another list (100 → 92, so 90 looks like a small discount) and writes B's
    /// price. X wrote both prices: refused for A's discount exception AND its floor exception, like for B's; Z approves both.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_whoever_changes_a_lines_list_beside_another_lines_price_is_refused_on_both_exceptions_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15", lines: 2);
        var (a, b) = (draft.Lines[0].Id, draft.Lines[1].Id);
        draft = await PricesAsync(run, draft.Id, WriterY, (a, Listed("90", "100")), (b, Listed("90", "100")));
        await DecideAsync(run, draft.Id, ApproverZ, floor: true, a, b);
        await DecideAsync(run, draft.Id, ApproverZ, floor: false, a, b);

        draft = await PricesAsync(run, draft.Id, WriterX, (a, Listed("90", "92")), (b, Listed("80", "100")));
        foreach (var floor in new[] { true, false })
        {
            var refused = await Assert.ThrowsAsync<SalesRuleException>(() => DecideAsync(run, draft.Id, WriterX, floor, a, b));
            Assert.Equal((floor ? SalesRuleCodes.PriceFloorExceptionSameActor : SalesRuleCodes.DiscountExceptionSameActor, (Guid?)a), (refused.Code, refused.LineId));
        }

        await DecideAsync(run, draft.Id, ApproverZ, floor: true, a, b);
        await DecideAsync(run, draft.Id, ApproverZ, floor: false, a, b);
    }

    /// <summary>
    /// Reviews C and D P2: X priced both lines and Q raised A; Z clears A's price and writes it again. Neither the raise nor the earlier
    /// writer is forgotten: Q and X are refused on A although both are named on B or nowhere; another person approves.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_a_cleared_and_rewritten_price_forgets_neither_the_raiser_nor_the_earlier_writer_on_real_sql()
    {
        const string raiserQ = "SENTETIK-raiser-q";
        await using var run = await Run.StartAsync();
        var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15", lines: 2);
        var (a, b) = (draft.Lines[0].Id, draft.Lines[1].Id);
        draft = await PricesAsync(run, draft.Id, WriterX, (a, new("99", KgUnit, "15")), (b, new("99", KgUnit, "15")));
        await DecideAsync(run, draft.Id, "SENTETIK-first-approver", floor: false, a, b);
        await RaiseAsync(run, draft.Id, a, raiserQ);
        await PricesAsync(run, draft.Id, ApproverZ, (a, CommercialDraftFields.None));
        draft = await PricesAsync(run, draft.Id, ApproverZ, (a, new("99", KgUnit, "15")));
        foreach (var person in new[] { raiserQ, WriterX, ApproverZ, run.Actor })
        {
            Assert.Equal((SalesRuleCodes.DiscountExceptionSameActor, (Guid?)a), await RefusalAsync(run, draft.Id, person, a, b));
        }

        await DecideAsync(run, draft.Id, "SENTETIK-first-approver", floor: false, a, b);
    }

    /// <summary>
    /// The same people when the line itself is removed and the same product added again (or a part of it added beside it): X priced and
    /// Q raised the first line, Z removes it and adds the product anew — X, Q and Z are refused on the new line; another person approves.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_a_line_removed_and_added_again_or_split_inherits_its_people_on_real_sql()
    {
        const string raiserQ = "SENTETIK-raiser-q", first = "SENTETIK-first-approver";
        await using var run = await Run.StartAsync();
        foreach (var remove in new[] { true, false })
        {
            var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15");
            var line = Assert.Single(draft.Lines);
            await PricesAsync(run, draft.Id, WriterX, (line.Id, new("99", KgUnit, "15")));
            await RaiseAsync(run, draft.Id, line.Id, raiserQ);
            if (!remove) await DecideAsync(run, draft.Id, first, floor: false, line.Id);
            if (!remove) await RaiseAsync(run, draft.Id, line.Id, raiserQ);
            var added = Guid.NewGuid();
            await using (var raw = run.SalesStore(CompanyA))
            {
                var key = $"lines-{Guid.NewGuid():N}";
                draft = (await raw.Store.ReviseDraftLinesAsync(run.SalesEnvelope(key, actor: ApproverZ), Hash(key), SalesDraftCommands.ReviseLinesV1, draft.Id,
                    (actual, now) => actual.ReviseLines(actual.Version, [new SalesDraftLineInput(added, line.Product, line.OrderUnit, "5", 5m,
                        Commercial: SalesOrderDraft.WithDiscountLimitCheck(new("98", KgUnit, "15"), SalesDiscountLimit.Undefined, ApproverZ, now))],
                        remove ? [new LineRemovalInput(line.Id)] : [], ApproverZ, "SENTETIK satır", now, Day),
                    new SalesDraftStateAudit("sales.order-draft.lines-revised.v1", "ReviseLines", "SENTETIK"), (_, _) => Task.CompletedTask))!.Draft;
            }

            Guid[] waiting = remove ? [added] : [added, line.Id];
            foreach (var person in new[] { WriterX, raiserQ, ApproverZ })
            {
                Assert.Equal((SalesRuleCodes.DiscountExceptionSameActor, (Guid?)added), await RefusalAsync(run, draft.Id, person, waiting));
            }

            await DecideAsync(run, draft.Id, first, floor: false, waiting);
        }
    }

    /// <summary>
    /// inceleme (v2, P2-A): R raises A; Q clears A's price and prices B; Z's decision is about B alone; Q writes A's price back. Z decided
    /// nothing about A, so R is still refused on A. Someone who touched only B's side of the order (S raised B) may approve A.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_a_decision_about_another_line_releases_nobody_and_an_unrelated_person_approves_on_real_sql()
    {
        const string raiserR = "SENTETIK-raiser-r", writerQ = "SENTETIK-writer-q", raiserS = "SENTETIK-raiser-s";
        await using var run = await Run.StartAsync();
        var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15", lines: 2);
        var (a, b) = (draft.Lines[0].Id, draft.Lines[1].Id);
        await DecideAsync(run, draft.Id, ApproverZ, floor: false, a, b);
        await RaiseAsync(run, draft.Id, a, raiserR);
        await RaiseAsync(run, draft.Id, b, raiserS);
        await PricesAsync(run, draft.Id, writerQ, (a, CommercialDraftFields.None), (b, new("90", KgUnit, "15")));
        await DecideAsync(run, draft.Id, ApproverZ, floor: false, b);
        draft = await PricesAsync(run, draft.Id, writerQ, (a, new("100", KgUnit, "15")));
        // A price revision asks every line's check again; B is decided once more by Z only after the refusals about A.
        foreach (var person in new[] { raiserR, writerQ })
        {
            Assert.Equal((SalesRuleCodes.DiscountExceptionSameActor, (Guid?)a), await RefusalAsync(run, draft.Id, person, a, b));
        }

        await DecideAsync(run, draft.Id, raiserS, floor: false, a, b);
    }

    /// <summary>
    /// inceleme (v2, P2-B), an ordinary flow: R adds 90 of the same product WITHOUT a price beside an approved line of 10; Q prices it. R
    /// owns the quantity and Q the price: both are refused, Z approves.
    /// </summary>
    [SqlServerFact]
    public async Task SAT_D562_whoever_adds_a_line_without_a_price_is_refused_once_another_person_prices_it_on_real_sql()
    {
        const string adderR = "SENTETIK-adder-r", writerQ = "SENTETIK-writer-q";
        await using var run = await Run.StartAsync();
        var draft = await run.StoredDraftAsync(CompanyA, Guid.NewGuid().ToString("N"), discountPercent: "15");
        var line = Assert.Single(draft.Lines);
        await DecideAsync(run, draft.Id, ApproverZ, floor: false, line.Id);
        var added = Guid.NewGuid();
        await using (var raw = run.SalesStore(CompanyA))
        {
            var key = $"lines-{Guid.NewGuid():N}";
            Assert.NotNull(await raw.Store.ReviseDraftLinesAsync(run.SalesEnvelope(key, actor: adderR), Hash(key), SalesDraftCommands.ReviseLinesV1, draft.Id,
                (actual, now) => actual.ReviseLines(actual.Version, [new SalesDraftLineInput(added, line.Product, line.OrderUnit, "90", 90m)], [], adderR,
                    "SENTETIK fiyatsız satır", now, Day),
                new SalesDraftStateAudit("sales.order-draft.lines-revised.v1", "ReviseLines", "SENTETIK"), (_, _) => Task.CompletedTask));
        }

        await PricesAsync(run, draft.Id, writerQ, (added, new("100", KgUnit, "15")));
        foreach (var person in new[] { adderR, writerQ })
        {
            Assert.Equal((SalesRuleCodes.DiscountExceptionSameActor, (Guid?)added), await RefusalAsync(run, draft.Id, person, added, line.Id));
        }

        await DecideAsync(run, draft.Id, ApproverZ, floor: false, added, line.Id);
    }

    private static CommercialDraftFields Listed(string price, string list) => new(price, KgUnit, null, new PriceReferenceSnapshot(
        Guid.Parse("a1a1a1a1-0000-4000-8000-000000000001"), "SENTETIK liste", 1, Day.AddDays(-1), Day.AddDays(30), "TRY", KgUnit, list, "95", "ExcludingVat", "0", null));

    /// <summary>A price revision through the real store: the named lines change, the others are sent as they are.</summary>
    private static async Task<SalesOrderDraft> PricesAsync(Run run, Guid draftId, string actor, params (Guid Line, CommercialDraftFields Fields)[] prices)
    {
        await using var raw = run.SalesStore(CompanyA);
        var key = $"prices-{Guid.NewGuid():N}";
        return (await raw.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key, actor: actor), Hash(key), SalesDraftCommands.ReviseCommercialV1, draftId,
            (actual, now) => actual.ReviseCommercial(actual.Version, [.. actual.Lines.Select(line => new LineCommercialInput(line.Id,
                prices.Where(price => price.Line == line.Id).Select(price => price.Fields)
                    .DefaultIfEmpty(line.Commercial with { DiscountCheck = null, FloorException = null }).First()))], actor, now, SalesDiscountLimit.Undefined),
            new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK fiyat"), _ => Task.CompletedTask))!.Draft;
    }

    /// <summary>The discount or the floor approval of the named lines through the real store's approval command.</summary>
    private static async Task DecideAsync(Run run, Guid draftId, string actor, bool floor, params Guid[] lines)
    {
        await using var raw = run.SalesStore(CompanyA);
        var key = $"decide-{Guid.NewGuid():N}";
        Assert.NotNull(await raw.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key, actor: actor), Hash(key),
            floor ? SalesDraftCommands.ApprovePriceFloorExceptionsV1 : SalesDraftCommands.ApproveDiscountExceptionsV1, draftId, (actual, now) =>
            {
                if (floor) actual.ApprovePriceFloorExceptions(actual.Version, [.. lines.Select(line => new LinePriceFloorExceptionApprovalInput(line, "SENTETIK"))], actor, now);
                else actual.ApproveDiscountExceptions(actual.Version, [.. lines.Select(line => new LineDiscountExceptionApprovalInput(line, "SENTETIK"))], actor, now);
                return null;
            }, floor ? new SalesDraftStateAudit("sales.order-draft.price-floor-exceptions-approved.v1", "ApprovePriceFloorExceptions", "SENTETIK")
                : new SalesDraftStateAudit("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"),
            _ => Task.CompletedTask, default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection));
    }

    private static async Task<(string Code, Guid? LineId)> RefusalAsync(Run run, Guid draftId, string actor, params Guid[] lines)
    {
        var refused = await Assert.ThrowsAsync<SalesRuleException>(() => DecideAsync(run, draftId, actor, floor: false, lines));
        return (refused.Code, refused.LineId);
    }

    private static DiscountLimitCheckSnapshot Check(SalesOrderDraft draft, Guid line) =>
        draft.Lines.Single(candidate => candidate.Id == line).Commercial.DiscountCheck!;

    private static async Task<SalesOrderDraft> RaiseAsync(Run run, Guid draftId, Guid lineId, string actor)
    {
        await using var raw = run.SalesStore(CompanyA);
        var key = $"raise-{Guid.NewGuid():N}";
        return (await raw.Store.ReviseDraftQuantityAsync(run.SalesEnvelope(key, actor: actor), Hash(key), SalesDraftCommands.ReviseQuantityV1, draftId,
            (actual, now) => actual.ReviseQuantities(actual.Version, [.. actual.Lines.Select(line =>
            {
                var quantity = line.Quantity.Value + (line.Id == lineId ? 2m : 0m);
                return new LineQuantityInput(line.Id, quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), quantity);
            })], actor, "SENTETIK artış", now),
            new SalesDraftStateAudit("sales.order-draft.quantity-revised.v1", "ReviseQuantity", "SENTETIK artış"), (_, _) => Task.CompletedTask))!.Draft;
    }

    private static async Task ApproveNextAsync(Run run, SalesOrderDraft draft, string person)
    {
        var decisions = await DiscountDecisionCount(run, draft.Id);
        await using var scope = SafeDiscountScope(run, actor: person);
        Assert.False((await scope.Service.ApproveDiscountExceptionsAsync(draft.Id, SafeDiscountRequest(draft),
            SafeDiscountMetadata($"approve-{Guid.NewGuid():N}"))).IsReplay);
        Assert.Equal(decisions + 1, await DiscountDecisionCount(run, draft.Id));
    }

    private static async Task<SalesOrderDraft> WritePriceAsync(Run run, SalesOrderDraft draft, string writer, CommercialDraftFields fields,
        SalesDiscountLimit limit)
    {
        await using var raw = run.SalesStore(CompanyA);
        var key = $"{writer}-{Guid.NewGuid():N}";
        var line = Assert.Single(draft.Lines);
        var revised = await raw.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key, actor: writer), Hash(key), SalesDraftCommands.ReviseCommercialV1,
            draft.Id, (actual, now) => actual.ReviseCommercial(actual.Version, [new LineCommercialInput(line.Id, fields)], writer, now, limit),
            new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK fiyat"), _ => Task.CompletedTask);
        return revised!.Draft;
    }

    private static async Task AssertWriterRefusedAsync(Run run, SalesOrderDraft draft, string person)
    {
        var decisions = await DiscountDecisionCount(run, draft.Id);
        await using var scope = SafeDiscountScope(run, actor: person);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => scope.Service.ApproveDiscountExceptionsAsync(draft.Id,
            SafeDiscountRequest(draft), SafeDiscountMetadata($"refused-{Guid.NewGuid():N}")));
        Assert.Equal((422, SalesRuleCodes.DiscountExceptionSameActor), (refused.Status, Assert.Single(refused.Errors).Code));
        Assert.Equal(decisions, await DiscountDecisionCount(run, draft.Id));
        Assert.Equal("Bu siparişi hazırladığınız, bu satırın (ya da aynı ürünün önceki satırının) fiyatını veya iskontosunu girdiğiniz ya da miktarını artırdığınız için onaylayamazsınız. Başka bir yetkili onaylamalı.",
            SalesOrderDraft.SameActorRefusal);
    }

    private static async Task ApproveAsAsync(Run run, SalesOrderDraft draft, string person)
    {
        await using var scope = SafeDiscountScope(run, actor: person);
        var approved = await scope.Service.ApproveDiscountExceptionsAsync(draft.Id, SafeDiscountRequest(draft),
            SafeDiscountMetadata($"approve-{Guid.NewGuid():N}"));
        Assert.False(approved.IsReplay);
        Assert.Equal(1, await DiscountDecisionCount(run, draft.Id));
    }
}
