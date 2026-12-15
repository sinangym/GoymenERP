using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// hubvogal H-9: the draft READ carries the active lines' quantities summed per order unit; different units are never added
/// together or converted (S-3), and a command answer never carries the totals. SENTETIK.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    [Fact]
    public void Quantity_totals_add_lines_of_the_same_unit_and_keep_every_other_unit_apart_in_line_order()
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000011",
            new SalesDraftHeader(Party, Account, Currency, Day, DueTerms: TestDueTerms.PointDue30),
            new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Guid.NewGuid(), "3", Day, true,
                new DateOnly(2026, 9, 1), null, 2), DateTimeOffset.UtcNow);
        var kg = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, new DateOnly(2026, 9, 1), null);
        var hour = new UnitProfileSnapshot(Company, SettingsUnitIdentitiesV1.Hour, "saat", "time", KgProfile, "4", false, 2, 2, true,
            new DateOnly(2026, 9, 1), null);
        void Add(UnitProfileSnapshot unit, string quantity, bool goods)
        {
            var binding = new UnitBindingSnapshot(Company, unit.UnitId, unit.ProfileId, unit.ProfileVersion);
            draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(),
                new ProductSnapshot(goods ? Product : Guid.NewGuid(), "7", goods ? "GDC-001" : "HZM-BOYA", "Sentetik kalem", Day,
                    goods ? binding : null, binding, binding), unit, quantity, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture)),
                DateTimeOffset.UtcNow);
        }

        Add(kg, "1000.5", goods: true);
        Add(hour, "12", goods: false);
        Add(kg, "499.5", goods: true);

        var totals = Modules.Sales.Application.SalesDraftService.QuantityTotals(draft);

        Assert.Equal(
            [
                new SalesOrderDraftQuantityTotalV1(KgUnit, "kg", "weight", true, "1500.0"),
                new SalesOrderDraftQuantityTotalV1(SettingsUnitIdentitiesV1.Hour, "saat", "time", false, "12"),
            ],
            totals);
    }

    [Fact]
    public async Task The_draft_read_carries_the_unit_totals_and_a_command_answer_does_not()
    {
        var world = new World();
        var created = await world.Service().CreateDraftAsync(Request(lines: 2), Metadata("k-h9-totals"));

        Assert.Null(created.Detail.QuantityTotals);
        Assert.DoesNotContain("quantityTotals", System.Text.Json.JsonSerializer.Serialize(created, SalesDraftJson.Options), StringComparison.Ordinal);

        var detail = await world.Service().GetDraftDetailAsync(created.Detail.Draft.Id);
        // 1.25 + 2.25 in the one kilogram order unit.
        Assert.Equal([new SalesOrderDraftQuantityTotalV1(KgUnit, "kg", detail.QuantityTotals![0].DimensionCode, true, "3.50")], detail.QuantityTotals);
    }
}
