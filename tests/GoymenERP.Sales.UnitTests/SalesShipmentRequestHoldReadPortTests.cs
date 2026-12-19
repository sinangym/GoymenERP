using System.Globalization;
using System.Reflection;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-110 Option 3 — the Sales hold read port Logistics asks before loading or shipping: Found with every active line's hold (the
/// approved quantity only for a line that may move), NotFound for an unknown order or an unresolved company, and Unreadable —
/// never an assumed "open" — when the Sales store fails. Doubles are interface proxies; identities are synthetic.
/// </summary>
public sealed class SalesShipmentRequestHoldReadPortTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 9, 28);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");

    [Fact]
    public async Task An_approved_order_answers_every_line_open_with_its_quantity_and_a_changed_line_waits_during_a_revision()
    {
        var draft = ApprovedDraft(out var first, out var second);
        var port = new SalesShipmentRequestHoldReadPort(Context(Company), Store(draft));

        var answer = await port.ReadOrderLineHoldsAsync(draft.Id);
        Assert.Equal(SalesShipmentRequestHoldOutcomeV1.Found, answer.Outcome);
        Assert.All(answer.Lines, line => Assert.Equal("None", line.Hold));
        Assert.Equal(1.25m, answer.Lines.Single(line => line.OrderLineId == first.Id).ApprovedQuantity);

        draft.ReviseQuantities(draft.Version, [Input(first.Id, "2.5"), Input(second.Id, "3")], "synthetic-reviser", "SENTETIK",
            T0.AddHours(1));
        var during = await port.ReadOrderLineHoldsAsync(draft.Id);
        var changed = during.Lines.Single(line => line.OrderLineId == first.Id);
        Assert.Equal("LineRevisionPending", changed.Hold);
        Assert.Null(changed.ApprovedQuantity);
        Assert.Equal("None", during.Lines.Single(line => line.OrderLineId == second.Id).Hold);
    }

    [Fact]
    public async Task An_unknown_order_or_an_unresolved_company_is_not_found()
    {
        var draft = ApprovedDraft(out _, out _);

        Assert.Equal(SalesShipmentRequestHoldOutcomeV1.NotFound,
            (await new SalesShipmentRequestHoldReadPort(Context(Company), Store(null)).ReadOrderLineHoldsAsync(draft.Id)).Outcome);
        Assert.Equal(SalesShipmentRequestHoldOutcomeV1.NotFound,
            (await new SalesShipmentRequestHoldReadPort(Context(Guid.Empty), Store(draft)).ReadOrderLineHoldsAsync(draft.Id)).Outcome);
    }

    [Fact]
    public async Task A_store_failure_is_unreadable_never_open()
    {
        var port = new SalesShipmentRequestHoldReadPort(Context(Company),
            Store(null, new SalesDraftStoreException("service_unavailable", "SENTETIK arıza")));

        var answer = await port.ReadOrderLineHoldsAsync(Guid.NewGuid());

        Assert.Equal(SalesShipmentRequestHoldOutcomeV1.Unreadable, answer.Outcome);
        Assert.Empty(answer.Lines);
    }

    private static ICompanyContext Context(Guid companyId)
    {
        var proxy = DispatchProxy.Create<ICompanyContext, Proxy>();
        ((Proxy)(object)proxy).Handler = method => method.Name switch
        {
            "get_IsResolved" => companyId != Guid.Empty,
            "get_CompanyId" => companyId,
            _ => throw new NotSupportedException(method.Name),
        };
        return proxy;
    }

    private static ISalesOrderDraftStore Store(SalesOrderDraft? draft, Exception? fault = null)
    {
        var proxy = DispatchProxy.Create<ISalesOrderDraftStore, Proxy>();
        ((Proxy)(object)proxy).Handler = method => method.Name == nameof(ISalesOrderDraftStore.FindDraftAsync)
            ? fault is null ? Task.FromResult(draft) : Task.FromException<SalesOrderDraft?>(fault)
            : throw new NotSupportedException(method.Name);
        return proxy;
    }

    public class Proxy : DispatchProxy
    {
        public Func<MethodInfo, object?> Handler { get; set; } = _ => null;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!);
    }

    private static LineQuantityInput Input(Guid lineId, string text) =>
        new(lineId, text, decimal.Parse(text, CultureInfo.InvariantCulture));

    private static SalesOrderDraft ApprovedDraft(out SalesOrderDraftLine first, out SalesOrderDraftLine second)
    {
        var header = new SalesDraftHeader(Guid.Parse("33333333-3333-4333-8333-333333333333"),
            Guid.Parse("44444444-4444-4444-8444-444444444444"), Guid.Parse("55555555-5555-4555-8555-555555555555"), Day, Day.AddDays(10),
            DueTerms: TestDueTerms.PointDue30);
        var money = new MoneyProfileSnapshot(Company, Guid.Parse("55555555-5555-4555-8555-555555555555"), SalesOrderDraft.MoneyOperation,
            Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3", Day, true, new DateOnly(2026, 9, 1), null, 2);
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001", header, money, T0);
        first = draft.AddLine(draft.Version, KgLine("1.25"), T0);
        second = draft.AddLine(draft.Version, KgLine("3"), T0);
        draft.Submit(draft.Version, "synthetic-preparer", T0);
        draft.Approve(draft.Version, "synthetic-approver", T0);
        return draft;
    }

    private static SalesDraftLineInput KgLine(string quantity)
    {
        var unit = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, new DateOnly(2026, 9, 1), null);
        var binding = new UnitBindingSnapshot(Company, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Guid.Parse("99999999-9999-4999-8999-999999999999"), "7", "GDC-001", "Sentetik bant", Day, binding,
            binding, binding);
        return new SalesDraftLineInput(Guid.NewGuid(), product, unit, quantity, decimal.Parse(quantity, CultureInfo.InvariantCulture),
            Day.AddDays(3));
    }
}
