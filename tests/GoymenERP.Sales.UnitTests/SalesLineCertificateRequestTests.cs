using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Quotes;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D556 and SAT-D558 in the aggregates, synthetic (NOT_ENV). The quote's line 1 asks for 3.1 and line 2 for
/// İstenmiyor; the order takes them; changing line 2 by a revision leaves line 1 alone and the archived revision keeps the old
/// value; a withdrawal brings it back. A piece-quoted sheet takes a kg price on the quote by the order's own rule.
/// </summary>
public sealed class SalesLineCertificateRequestTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 12, 24);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid PieceUnit = Guid.Parse("66666666-6666-4666-8666-666666666601");
    private static readonly Guid KilogramUnit = Guid.Parse("66666666-6666-4666-8666-666666666602");
    private static readonly Guid Profile = Guid.Parse("77777777-7777-4777-8777-777777777777");

    private static readonly UnitProfileSnapshot Piece = new(Company, PieceUnit, "adet", "count", Profile, "1", false, 0, 0, true,
        new DateOnly(2026, 9, 1), null);
    private static readonly UnitProfileSnapshot Kilogram = new(Company, KilogramUnit, "kg", "weight", Profile, "1", true, 3, 3, true,
        new DateOnly(2026, 9, 1), null);

    private static readonly MoneyProfileSnapshot Money = new(Company, Currency, SalesOrderDraft.MoneyOperation,
        Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3", Day, true, new DateOnly(2026, 9, 1), null, 2);

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static ProductSnapshot Sheet() => new(Guid.NewGuid(), "7", "LVH-1", "Sentetik levha", Day,
        new UnitBindingSnapshot(Company, KilogramUnit, Profile, "1"), new UnitBindingSnapshot(Company, PieceUnit, Profile, "1"),
        new UnitBindingSnapshot(Company, PieceUnit, Profile, "1"));

    private static ProductSnapshot Coil() => new(Guid.NewGuid(), "7", "RLO-1", "Sentetik rulo", Day,
        new UnitBindingSnapshot(Company, KilogramUnit, Profile, "1"), new UnitBindingSnapshot(Company, KilogramUnit, Profile, "1"),
        new UnitBindingSnapshot(Company, KilogramUnit, Profile, "1"));

    private static SalesOrderDraft Order() => SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000556",
        new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, DueTerms: TestDueTerms.PointDue30), Money, T0);

    private static SalesDraftLineInput OrderLine(string? certificate, string quantity = "10") => new(Guid.NewGuid(), Coil(), Kilogram,
        quantity, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), CertificateRequest: certificate);

    private static SalesQuoteLineInput QuoteLine(string? certificate, ProductSnapshot? product = null, UnitProfileSnapshot? unit = null,
        string? price = null, Guid? priceUnit = null) =>
        new(Guid.NewGuid(), product ?? Coil(), unit ?? Kilogram, "10", 10m, price, priceUnit, CertificateRequest: certificate);

    private static SalesQuote Quote(IReadOnlyList<SalesQuoteLineInput> lines, Guid kilogramUnit = default) =>
        SalesQuote.Create(Guid.NewGuid(), Company, "TK-2026-000556", new SalesQuoteHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day),
            Money, [], new SalesQuoteTerms(), lines, "SENTETIK-quoter", T0, kilogramUnit);

    [Fact]
    public void SAT_D556_the_codes_are_the_shared_four_and_no_choice_reads_Belirtilmedi()
    {
        Assert.Equal(["NotSpecified", "NotRequired", "Type31", "Type32"], MaterialCertificateRequestsV1.All);
        var draft = Order();
        var unset = draft.AddLine(draft.Version, OrderLine(null), T0);
        Assert.Equal(MaterialCertificateRequestsV1.NotSpecified, unset.CertificateRequest);
        foreach (var code in MaterialCertificateRequestsV1.All)
        {
            Assert.Equal(code, draft.AddLine(draft.Version, OrderLine(code), T0).CertificateRequest);
        }

        // Exact codes only: no trimming, no case folding, no screen word.
        foreach (var wrong in new[] { "", " Type31", "type31", "3.1", "Type22" })
        {
            Assert.Equal(SalesRuleCodes.CertificateRequestUnknown, CodeOf(() => draft.AddLine(draft.Version, OrderLine(wrong), T0)));
            Assert.Equal(SalesRuleCodes.CertificateRequestUnknown, CodeOf(() => Quote([QuoteLine(wrong)])));
        }
    }

    [Fact]
    public void SAT_D556_the_quote_lines_choices_stay_per_line_and_a_quote_revision_keeps_the_other_line()
    {
        var first = QuoteLine(MaterialCertificateRequestsV1.Type31);
        var second = QuoteLine(MaterialCertificateRequestsV1.NotRequired);
        var quote = Quote([first, second]);
        Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
            quote.Lines.Select(line => line.CertificateRequest));

        // Rev.1 changes line 2 only; line 1 keeps 3.1.
        quote.Revise(quote.Version, "SENTETIK-quoter", new SalesQuoteTerms(), [first, second with { CertificateRequest = MaterialCertificateRequestsV1.Type32 }], T0);
        Assert.Equal((1, MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.Type32),
            (quote.Revision, quote.Lines[0].CertificateRequest, quote.Lines[1].CertificateRequest));

        // A refused revision leaves every line as it was.
        var version = quote.Version;
        Assert.Equal(SalesRuleCodes.CertificateRequestUnknown, CodeOf(() => quote.Revise(version, "SENTETIK-quoter", new SalesQuoteTerms(),
            [first with { CertificateRequest = "3.2" }, second], T0)));
        Assert.Equal((version, MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.Type32),
            (quote.Version, quote.Lines[0].CertificateRequest, quote.Lines[1].CertificateRequest));
    }

    [Fact]
    public void SAT_D556_an_approved_order_changes_a_request_only_in_a_new_revision_with_its_reason_and_the_archive_keeps_the_old()
    {
        var draft = Order();
        var first = draft.AddLine(draft.Version, OrderLine(MaterialCertificateRequestsV1.Type31), T0);
        var second = draft.AddLine(draft.Version, OrderLine(MaterialCertificateRequestsV1.NotRequired, "20"), T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);

        // Same quantities, same requests: no change (the approval is never dropped for nothing); a reason is required.
        Assert.Equal(SalesRuleCodes.RevisionNoChange, CodeOf(() => draft.ReviseQuantities(draft.Version,
            [new(first.Id, "10", 10m, MaterialCertificateRequestsV1.Type31), new(second.Id, "20", 20m)], "SENTETIK-writer", "r", T0)));
        Assert.Equal(SalesRuleCodes.RevisionReasonRequired, CodeOf(() => draft.ReviseQuantities(draft.Version,
            [new(first.Id, "10", 10m), new(second.Id, "20", 20m, MaterialCertificateRequestsV1.Type32)], "SENTETIK-writer", " ", T0)));
        Assert.Equal(SalesRuleCodes.CertificateRequestUnknown, CodeOf(() => draft.ReviseQuantities(draft.Version,
            [new(first.Id, "10", 10m), new(second.Id, "20", 20m, "Type 3.2")], "SENTETIK-writer", "r", T0)));
        Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired, 0),
            (first.CertificateRequest, second.CertificateRequest, draft.Revision));

        // Line 2 → 3.2 by a revision: Rev.1, back to the internal approval; line 1 untouched; Rev.0 archived as it was.
        var archived = draft.ReviseQuantities(draft.Version,
            [new(first.Id, "10", 10m), new(second.Id, "20", 20m, MaterialCertificateRequestsV1.Type32)], "SENTETIK-writer", "SENTETIK müşteri 3.2 istedi", T0);
        Assert.NotNull(archived);
        Assert.Equal((1, InternalApprovalState.Preparing), (draft.Revision, draft.ApprovalState));
        Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.Type32), (first.CertificateRequest, second.CertificateRequest));
        Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
            archived.Lines.OrderBy(line => line.LineNo).Select(line => line.CertificateRequest));
        Assert.Equal("SENTETIK müşteri 3.2 istedi", archived.Reason);

        // The preparer withdraws the pending revision: the approved request comes back.
        draft.WithdrawPendingRevision(draft.Version, "SENTETIK-writer", "SENTETIK vazgeçildi", new Dictionary<Guid, decimal>(), T0);
        Assert.Equal((InternalApprovalState.Approved, MaterialCertificateRequestsV1.NotRequired), (draft.ApprovalState, second.CertificateRequest));
    }

    [Fact]
    public void SAT_D556_an_archive_older_than_the_field_reads_Belirtilmedi_and_a_withdrawal_restores_that()
    {
        var snapshot = new RevisionLineSnapshot(Guid.NewGuid(), 1, Guid.NewGuid(), "7", KilogramUnit, "10", new CommercialDraftFields(null, null, null));
        Assert.Null(snapshot.CertificateRequest);
        Assert.Equal(MaterialCertificateRequestsV1.NotSpecified, SalesOrderDraft.RequireCertificateRequest(snapshot.CertificateRequest, snapshot.LineId));
    }

    [Fact]
    public void SAT_D558_the_quote_takes_a_kg_price_on_a_piece_sheet_by_the_orders_rule_and_only_with_the_kilogram_identity()
    {
        var sheet = QuoteLine(MaterialCertificateRequestsV1.Type31, Sheet(), Piece, "25", KilogramUnit);
        // Without the kilogram identity the SAT-D541 guard stays closed, exactly as on the order.
        Assert.Equal(SalesRuleCodes.PriceUnitNotOrderUnit, CodeOf(() => Quote([sheet])));

        var quote = Quote([sheet], KilogramUnit);
        var line = Assert.Single(quote.Lines);
        Assert.True(quote.IsKilogramPricedPiece(line));
        Assert.Equal(SalesKilogramPricedPiece.Is(new CommercialDraftFields("25", KilogramUnit, null), Piece, KilogramUnit), quote.IsKilogramPricedPiece(line));
        // The order rule is the same code: a piece line priced in pieces is not kg-priced; another unit pair stays refused.
        Assert.False(Quote([QuoteLine(null, Sheet(), Piece, "1900", PieceUnit)], KilogramUnit).IsKilogramPricedPiece(Assert.Single(
            Quote([QuoteLine(null, Sheet(), Piece, "1900", PieceUnit)], KilogramUnit).Lines)));

        // A revision keeps the kg price once the identity is given (the store gives it at the rebuild).
        quote.Revise(quote.Version, "SENTETIK-quoter", new SalesQuoteTerms(), [sheet], T0);
        Assert.True(quote.IsKilogramPricedPiece(Assert.Single(quote.Lines)));
        Assert.Throws<InvalidOperationException>(() => quote.UseKilogramUnit(PieceUnit));
    }
}
