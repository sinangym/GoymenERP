using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using static GoymenERP.Modules.Sales.Infrastructure.Persistence.SalesStore;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D562: who may not approve an exception, replayed from the order's immutable history. The aggregate runs the real commands, the
/// store's own audit pictures are taken before and after each, and the replay binds every actor to the lines they touched. Reviews C
/// and D (26 Dec 2026): a person leaves the order-wide exclusion only while every price or line command of theirs is proven.
/// </summary>
public sealed class SalesExceptionHistoryTests
{
    private const string Preparer = "SENTETIK-preparer", X = "SENTETIK-x", Y = "SENTETIK-y", Z = "SENTETIK-z";
    private static readonly DateOnly Day = new(2026, 12, 26);
    private static readonly DateTimeOffset T0 = new(2026, 12, 26, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid Company = Guid.NewGuid(), Kg = Guid.NewGuid(), Profile = Guid.NewGuid(), Bar = Guid.NewGuid(), Sheet = Guid.NewGuid();
    private static readonly Guid List = Guid.NewGuid();

    [Fact]
    public void SAT_D562_the_raiser_is_excluded_on_that_line_until_it_is_approved_and_free_on_the_other()
    {
        var order = new Order();
        order.Raise(X, order.A);
        order.Excluded(order.A, X).Free(order.B, X).Free(order.A, Z);
        order.Approve(Z);
        order.Raise(Y, order.A);
        order.Excluded(order.A, Y).Free(order.A, X);
        // A second raise while the approval waits: both are named.
        order.Raise(X, order.A);
        order.Excluded(order.A, X, Y);
    }

    [Fact]
    public void SAT_D562_a_price_writer_is_excluded_on_the_lines_they_priced_only()
    {
        var order = new Order();
        order.Price(X, (order.A, Fields("89")));
        order.Excluded(order.A, X).Free(order.B, X);
        order.Price(Y, (order.A, Fields("88")));
        order.Excluded(order.A, X, Y).Free(order.B, X, Y);
    }

    [Fact]
    public void SAT_D562_review_C_P1_a_changed_list_is_a_written_price_even_beside_another_lines_price()
    {
        var order = new Order();
        order.Price(X, (order.A, Fields("90", list: "92")), (order.B, Fields("80")));
        order.Excluded(order.A, X).Excluded(order.B, X);
        // Only the version of the same list: still theirs.
        order.Price(Y, (order.A, Fields("90", list: "92", version: 2)), (order.B, Fields("79")));
        order.Excluded(order.A, Y);
    }

    [Theory]
    [InlineData(X)]
    [InlineData(Z)]
    public void SAT_D562_reviews_C_D_P2_a_cleared_and_rewritten_price_forgets_neither_the_raiser_nor_the_writer(string clearedBy)
    {
        var order = new Order();
        order.Price(Y, (order.A, Fields("89")), (order.B, Fields("89")));
        order.Raise(X, order.A);
        order.Price(clearedBy, (order.A, CommercialDraftFields.None), (order.B, Fields("87")));
        order.Price(Z, (order.A, Fields("89")));
        order.Excluded(order.A, X, Y, Z);
    }

    [Fact]
    public void SAT_D562_a_line_removed_and_added_again_or_split_or_replaced_inherits_the_people_of_the_earlier_line()
    {
        var removed = new Order();
        removed.Price(Y, (removed.A, Fields("89")));
        removed.Raise(X, removed.A);
        var again = removed.Lines(Z, remove: removed.A, product: Bar);
        removed.Excluded(again, X, Y, Z).Free(removed.B, X, Y, Z);

        var split = new Order();
        split.Raise(X, split.A);
        var part = split.Lines(Z, remove: null, product: Bar);
        split.Excluded(part, X, Z).Excluded(split.A, X).Free(split.A, Z);
        // What happens to the first line later is not the new line's.
        split.Raise(Y, split.A);
        split.Free(part, Y);

        var replaced = new Order();
        replaced.Raise(X, replaced.A);
        replaced.Excluded(replaced.Lines(Z, remove: replaced.A, product: Guid.NewGuid(), replace: true), X, Z);
    }

    /// <summary>Reviews C and D: the raised line shows no exception while another line is decided — its price cleared, or set to the list.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("100")]
    public void SAT_D562_reviews_C_D_a_decision_about_another_line_never_settles_a_raise_on_a_line_without_an_exception_then(string? meanwhile)
    {
        var order = new Order();
        order.Raise(X, order.A);
        order.Price(Y, (order.A, meanwhile is null ? CommercialDraftFields.None : Fields(meanwhile)), (order.B, Fields("80")));
        order.Approve(Z);
        order.Price(Y, (order.A, Fields("90")));
        order.Excluded(order.A, X, Y).Free(order.A, Z).Excluded(order.B, Y).Free(order.B, X);
        // The decision about A itself settles X's raise.
        order.Approve(Z);
        order.Free(order.A, X).Excluded(order.A, Y);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SAT_D562_review_C_whoever_adds_a_line_without_a_price_owns_its_quantity_until_it_is_approved(bool sameProduct)
    {
        var order = new Order();
        var added = order.Lines(X, remove: null, product: sameProduct ? Bar : Guid.NewGuid(), priced: false);
        order.Price(Y, (added, Fields("90")));
        order.Excluded(added, X, Y).Free(added, Z).Free(order.A, X, Y, Z);
        order.Approve(Z);
        order.Free(added, X).Excluded(added, Y);
    }

    [Fact]
    public void SAT_D562_a_withdrawn_revision_takes_its_own_raises_along_but_not_an_earlier_one()
    {
        var order = new Order();
        order.Raise(X, order.A);
        order.Approve(Z);
        order.Raise(X, order.B); // Rev.0, still waiting for its approval below
        order.Withdraw(revision: 1);
        order.Excluded(order.B, X);
        order.Withdraw(revision: 0);
        order.Free(order.B, X);
    }

    [Fact]
    public void SAT_D562_who_asked_for_and_who_approved_a_remainder_increase_contributed_to_the_quantity()
    {
        var line = new ExceptionHistoryLine(Guid.NewGuid(), 1, Bar, null, [X, Y]);
        Assert.Equal([X, Y], ReplayExceptionHistory([], [line]).ByLine[line.Id]);
    }

    [Fact]
    public void SAT_D562_who_only_removed_a_line_or_lowered_a_quantity_is_free()
    {
        var order = new Order();
        order.Lower(X, order.A);
        order.Lines(Y, remove: order.B, product: null);
        order.Free(order.A, X, Y);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("unreadable")]
    [InlineData("other-lines")]
    [InlineData("unexplained")]
    public void SAT_D562_one_unproven_price_command_excludes_its_actor_on_every_line(string fault)
    {
        var order = new Order();
        order.Price(X, (order.A, Fields("89")));
        order.Free(order.B, X);
        order.Price(X, (order.A, Fields("88")));
        var last = order.Steps[^1];
        order.Steps[^1] = fault switch
        {
            "missing" => last with { Before = null, After = null },
            "unreadable" => last with { After = "{}" },
            "other-lines" => last with { Before = last.Before!.Replace("\"lineNo\":2", "\"lineNo\":7", StringComparison.Ordinal) },
            _ => last with { After = last.Before },
        };
        order.Excluded(order.A, X).Excluded(order.B, X).Free(order.B, Z);
    }

    private static CommercialDraftFields Fields(string price, string list = "100", int version = 1) => new(price, Kg, null,
        new PriceReferenceSnapshot(List, "SENTETIK liste", version, Day, null, "TRY", Kg, list, "95", "ExcludingVat", "0", null));

    /// <summary>An approved-exceptions order of two unrelated products and its recorded history.</summary>
    private sealed class Order
    {
        private readonly SalesOrderDraft draft;

        public Order()
        {
            draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-SNT-1", new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Kg, Day, null),
                new MoneyProfileSnapshot(Company, Kg, SalesOrderDraft.MoneyOperation, Guid.NewGuid(), "1", Day, true, Day, null, 2), T0);
            A = draft.AddLine(draft.Version, Input(Bar), T0).Id;
            B = draft.AddLine(draft.Version, Input(Sheet), T0).Id;
            Price(Preparer, (A, Fields("90")), (B, Fields("90")));
            Approve("SENTETIK-first");
        }

        public Guid A { get; }

        public Guid B { get; }

        public List<ExceptionHistoryStep> Steps { get; } = [];

        public void Price(string actor, params (Guid Line, CommercialDraftFields Fields)[] prices) =>
            Run("sales.order-draft.commercial-revised.v1", actor, CommercialPicture, () => draft.ReviseCommercial(draft.Version,
                [.. draft.Lines.Select(line => new LineCommercialInput(line.Id, prices.Where(item => item.Line == line.Id).Select(item => item.Fields)
                    .DefaultIfEmpty(line.Commercial with { DiscountCheck = null, FloorException = null }).First()))], actor, T0, SalesDiscountLimit.Undefined));

        public void Raise(string actor, Guid line) => Quantity(actor, line, 2m);

        public void Lower(string actor, Guid line) => Quantity(actor, line, -2m);

        public void Approve(string actor)
        {
            Guid[] floor = [.. draft.Lines.Where(line => SalesOrderDraft.IsBelowPriceFloor(line) && line.Commercial.FloorException is { IsApproved: false }).Select(line => line.Id)];
            Run("sales.order-draft.price-floor-exceptions-approved.v1", actor, CommercialPicture, () =>
                draft.ApprovePriceFloorExceptions(draft.Version, [.. floor.Select(line => new LinePriceFloorExceptionApprovalInput(line, "SENTETIK"))], actor, T0));
            Guid[] discount = [.. draft.Lines.Where(line => SalesOrderDraft.NeedsDiscountExceptionApproval(line) && line.Commercial.DiscountCheck is not { IsApproved: true }).Select(line => line.Id)];
            Run("sales.order-draft.discount-exceptions-approved.v1", actor, CommercialPicture, () =>
                draft.ApproveDiscountExceptions(draft.Version, [.. discount.Select(line => new LineDiscountExceptionApprovalInput(line, "SENTETIK"))], actor, T0));
        }

        /// <summary>Removes and/or adds one line in a line revision; the added line's id.</summary>
        public Guid Lines(string actor, Guid? remove, Guid? product, bool replace = false, bool priced = true)
        {
            var added = product is { } id ? Input(id, !priced ? null : SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("70", Kg, null), SalesDiscountLimit.Undefined, actor, T0)) : null;
            Run("sales.order-draft.lines-revised.v1", actor, LineRevisionPicture, () => draft.ReviseLines(draft.Version, added is null ? [] : [added],
                remove is { } line ? [new LineRemovalInput(line, replace ? added!.LineId : null)] : [], actor, "SENTETIK satır", T0, Day));
            return added?.LineId ?? Guid.Empty;
        }

        public void Withdraw(int revision) => Steps.Add(new("sales.order-draft.revision-withdrawn.v1", Preparer, draft.Version + 1, $"{{\"withdrawnRevision\":{revision}}}", "{}"));

        public Order Excluded(Guid line, params string[] people)
        {
            foreach (var person in people) Assert.False(MayApprove(person, line), $"{person} onaylayabiliyor");
            return this;
        }

        public Order Free(Guid line, params string[] people)
        {
            foreach (var person in people) Assert.True(MayApprove(person, line), $"{person} onaylayamıyor");
            return this;
        }

        private bool MayApprove(string person, Guid line)
        {
            var history = ReplayExceptionHistory(Steps, [.. draft.AllLines.Select(item => new ExceptionHistoryLine(item.Id, item.LineNo, item.Product.ProductId, item.ReplacedByLineId))]);
            // The aggregate as the store restores it for the approval: a fresh instance per question, as writers are given once.
            return !history.OrderWide.Concat(history.ByLine[line]).Contains(person);
        }

        private void Quantity(string actor, Guid line, decimal by) => Run("sales.order-draft.quantity-revised.v1", actor, QuantityPicture, () =>
            draft.ReviseQuantities(draft.Version, [.. draft.Lines.Select(item =>
            {
                var quantity = item.Quantity.Value + (item.Id == line ? by : 0m);
                return new LineQuantityInput(item.Id, quantity.ToString(CultureInfo.InvariantCulture), quantity);
            })], actor, "SENTETIK miktar", T0));

        private void Run(string type, string actor, Func<SalesOrderDraft, object> picture, Action command)
        {
            var before = JsonSerializer.Serialize(picture(draft), JsonSerializerOptions.Web);
            command();
            Steps.Add(new(type, actor, draft.Version, before, JsonSerializer.Serialize(picture(draft), JsonSerializerOptions.Web)));
        }

        private static SalesDraftLineInput Input(Guid product, CommercialDraftFields? commercial = null)
        {
            var binding = new UnitBindingSnapshot(Company, Kg, Profile, "1");
            return new(Guid.NewGuid(), new ProductSnapshot(product, "1", "SNT", "Sentetik", Day, binding, binding, binding),
                new UnitProfileSnapshot(Company, Kg, "kg", "weight", Profile, "1", true, 3, 3, true, Day, null), "10", 10m, Commercial: commercial);
        }
    }
}
