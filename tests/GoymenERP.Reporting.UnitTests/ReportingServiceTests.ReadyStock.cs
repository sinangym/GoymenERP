using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK data only. YOL-D144: the read-only "Hazır stok" report.</summary>
public sealed partial class ReportingServiceTests
{
    private static readonly string[] ReadyStockRead = [ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead];
    private static readonly Guid ReadyProduct = Guid.Parse("f0000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyLocation = Guid.Parse("f1000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyOrder = Guid.Parse("f2000000-0000-4000-8000-000000000401");
    private static readonly Guid ReadyOrderLine = Guid.Parse("f3000000-0000-4000-8000-000000000401");

    private static Guid ReadyLabel(int number) => Guid.Parse($"f4000000-0000-4000-8000-{400 + number:D12}");

    private static Guid ReadyAllocation(int number) => Guid.Parse($"f5000000-0000-4000-8000-{400 + number:D12}");

    private static ReportingReadyStockSourceLabelV1 ReadyLabelRow(int number, string code, string physical, string allocated, string available,
        string blocked, string pieceState = "NotTracked", int? physicalPieces = null, int? allocatedPieces = null, int? availablePieces = null,
        int? blockedPieces = null, params ReportingReadyStockSourceAllocationV1[] allocations) =>
        new(ReadyLabel(number), code, ReadyProduct, ReadyLocation, physical, blocked, allocated, available, pieceState, physicalPieces, blockedPieces,
            allocatedPieces, availablePieces, allocations, "Company", ReportingHarness.Company, "Own", null, null);

    /// <summary>The five owner cells of an own row (AG-038) and its empty free-quantity state.</summary>
    private static readonly string?[] OwnCells = ["Own", "Company", ReportingHarness.Company.ToString("D"), null, null, null];

    private static ReportingHarness WithReadyStock()
    {
        var harness = new ReportingHarness();
        // Owner order is not the report order: the report orders by label code.
        harness.ReadyStock.Labels.Add(ReadyLabelRow(2, "SYN-RS-002", "12.125", "4.5", "5.625", "2", "Tracked", 10, 3, 5, 2,
            new ReportingReadyStockSourceAllocationV1(ReadyAllocation(1), "4.5", 3, "sales.order-line", ReadyOrder, ReadyOrderLine)));
        harness.ReadyStock.Labels.Add(ReadyLabelRow(1, "SYN-RS-001", "7", "0", "7", "0"));
        harness.ReadyStock.Labels.Add(ReadyLabelRow(3, "SYN-RS-003", "3", "1", "2", "0", "Incomplete", 5, null, null, 0,
            new ReportingReadyStockSourceAllocationV1(ReadyAllocation(2), "1", null, "manufacturing.plan-input", null, null)));
        harness.ReadyStock.Totals = new("22.125", "2", "5.5", "14.625", 1, 1, 10, 2, 3, 5);
        // Base-unit labels in their own unit (metres, pieces), never converted to kilograms.
        harness.ReadyStock.BaseUnitLabels.Add(new(ReadyLabel(5), "SYN-RS-004", ReadyProduct, ReadyLocation, ReadyPiece, "adet", "10", "0", "0", "10", [], "Company",
            ReportingHarness.Company, "Own", null, null));
        harness.ReadyStock.BaseUnitLabels.Add(new(ReadyLabel(4), "SYN-RS-002M", ReadyProduct, ReadyLocation, ReadyMetre, "m", "15", "2.5", "4", "8.5",
            [new ReportingReadyStockSourceBaseUnitAllocationV1(ReadyAllocation(3), "4", "sales.order-line", ReadyOrder, ReadyOrderLine)], "Company",
            ReportingHarness.Company, "Own", null, null));
        harness.ReadyStock.BaseUnitTotals = [new(ReadyPiece, "adet", 1, "10", "0", "0", "10"), new(ReadyMetre, "m", 1, "15", "2.5", "4", "8.5")];
        return harness;
    }

    private static readonly Guid ReadyMetre = Guid.Parse("564b68b4-02a8-5e72-af2a-4f5cb9b91702");
    private static readonly Guid ReadyPiece = Guid.Parse("5e0cbe45-61cc-541a-834a-366355de36e5");

    private static Task<ReportingTableV1> RunReadyStock(ReportingHarness harness, int? page = null, int? pageSize = null) =>
        harness.Service(Reader, ReadyStockRead).RunAsync("ready-stock", new Dictionary<string, string?>(), page, pageSize);

    [Fact]
    public async Task The_ready_stock_report_is_listed_only_for_the_stock_position_reads_and_asks_nothing_without_them()
    {
        var harness = WithReadyStock();
        foreach (var missing in ReadyStockRead)
        {
            var held = ReadyStockRead.Where(permission => permission != missing).ToArray();
            Assert.DoesNotContain((await harness.Service(Reader, held).ListReportsAsync()).Reports, report => report.Id == "ready-stock");
            Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
                harness.Service(Reader, held).RunAsync("ready-stock", new Dictionary<string, string?>(), null, null))).StatusCode);
        }

        Assert.Empty(harness.ReadyStock.Asked);
        var listed = (await harness.Service(Reader, ReadyStockRead).ListReportsAsync()).Reports.Single(report => report.Id == "ready-stock");
        Assert.Equal(("inventory", false), (listed.OwnerModule, listed.CanExport));
    }

    [Fact]
    public async Task The_ready_stock_report_lists_labels_in_code_order_with_their_allocation_rows_and_the_owners_four_cards()
    {
        var harness = WithReadyStock();
        var table = await RunReadyStock(harness);
        Assert.Equal(new[] { ReportingHarness.Company }, harness.ReadyStock.Asked.ToArray());
        Assert.Equal(ReportingCatalogV1.Find("ready-stock")!.Columns.Select(column => column.Id), table.Columns);
        Assert.Equal(new[] { "Label", "Label", "Allocation", "BaseUnitLabel", "Allocation", "Label", "Allocation", "BaseUnitLabel" },
            table.Rows.Select(row => row[0]).ToArray());
        Assert.Equal(new[] { "SYN-RS-001", "SYN-RS-002", "SYN-RS-002", "SYN-RS-002M", "SYN-RS-002M", "SYN-RS-003", "SYN-RS-003", "SYN-RS-004" },
            table.Rows.Select(row => row[1]).ToArray());
        // A free label: not highlighted, kilograms only (kg-only label: no piece figure).
        Assert.Equal(new string?[] { "Label", "SYN-RS-001", ReadyLabel(1).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "false", "7", "0", "7", "0", "NotTracked", null, null, null, null, null, null, null, null, null, null, null, null, null }.Concat(OwnCells).ToArray(),
            table.Rows[0].ToArray());
        // An allocated piece-tracking label and its sales allocation row with the order link.
        Assert.Equal(new string?[] { "true", "12.125", "4.5", "5.625", "2", "Tracked", "10", "3", "5", "2", null, null, null, null, null, null, null,
            null, null }.Concat(OwnCells).ToArray(), table.Rows[1].Skip(5).ToArray());
        Assert.Equal(new string?[] { "Allocation", "SYN-RS-002", ReadyLabel(2).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "true", null, "4.5", null, null, null, null, "3", null, null, null, null, null, null, null, "sales.order-line", ReadyOrder.ToString("D"),
            ReadyOrderLine.ToString("D"), ReadyAllocation(1).ToString("D") }.Concat(OwnCells).ToArray(), table.Rows[2].ToArray());
        // A base-unit label in its own unit: the kg and piece columns stay empty (never converted), the unit and its four
        // quantities are set; its allocation row carries the allocated quantity in the same unit and the order link.
        Assert.Equal(new string?[] { "BaseUnitLabel", "SYN-RS-002M", ReadyLabel(4).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "true", null, null, null, null, null, null, null, null, null, "m", "15", "4", "8.5", "2.5", null, null, null, null }.Concat(OwnCells).ToArray(),
            table.Rows[3].ToArray());
        Assert.Equal(new string?[] { "Allocation", "SYN-RS-002M", ReadyLabel(4).ToString("D"), ReadyProduct.ToString("D"), ReadyLocation.ToString("D"),
            "true", null, null, null, null, null, null, null, null, null, "m", null, "4", null, null, "sales.order-line", ReadyOrder.ToString("D"),
            ReadyOrderLine.ToString("D"), ReadyAllocation(3).ToString("D") }.Concat(OwnCells).ToArray(), table.Rows[4].ToArray());
        Assert.Equal(new string?[] { "false", null, null, null, null, null, null, null, null, null, "adet", "10", "0", "10", "0" },
            table.Rows[7].Skip(5).Take(15).ToArray());
        // Another demand keeps only its kind (no order link); unknown pieces stay unknown.
        Assert.Equal(new string?[] { "true", "3", "1", "2", "0", "Incomplete", "5", null, null, "0" }, table.Rows[5].Skip(5).Take(10).ToArray());
        Assert.Equal(new string?[] { "manufacturing.plan-input", null, null, ReadyAllocation(2).ToString("D") }, table.Rows[6].Skip(20).Take(4).ToArray());
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("readyPhysicalKg", "22.125"), new ReportingSummaryItemV1("readyAllocatedKg", "5.5"),
            new ReportingSummaryItemV1("readyAvailableKg", "14.625"), new ReportingSummaryItemV1("readyBlockedKg", "2"),
            new ReportingSummaryItemV1("readyPhysicalPieces", "10"), new ReportingSummaryItemV1("readyAllocatedPieces", "3"),
            new ReportingSummaryItemV1("readyAvailablePieces", "5"), new ReportingSummaryItemV1("readyBlockedPieces", "2"),
            // Four cards per base unit, in unit-code order; metres and pieces are never added together or to kilograms.
            new ReportingSummaryItemV1("readyPhysicalBase:adet", "10"), new ReportingSummaryItemV1("readyAllocatedBase:adet", "0"),
            new ReportingSummaryItemV1("readyAvailableBase:adet", "10"), new ReportingSummaryItemV1("readyBlockedBase:adet", "0"),
            new ReportingSummaryItemV1("readyPhysicalBase:m", "15"), new ReportingSummaryItemV1("readyAllocatedBase:m", "4"),
            new ReportingSummaryItemV1("readyAvailableBase:m", "8.5"), new ReportingSummaryItemV1("readyBlockedBase:m", "2.5"),
            new ReportingSummaryItemV1("labels", "5"), new ReportingSummaryItemV1("thirdPartyLabels", "0"), new ReportingSummaryItemV1("allocatedLabels", "3"),
            new ReportingSummaryItemV1("pieceTrackedLabels", "1"), new ReportingSummaryItemV1("pieceIncompleteLabels", "1"),
            new ReportingSummaryItemV1("baseUnitLabels", "2"), new ReportingSummaryItemV1("pageRows", "8"),
        }, table.Summary.ToArray());
        Assert.Empty(table.SourceStatuses);

        // A page is a slice of the whole ordered list; the cards stay the whole list's.
        var second = await RunReadyStock(harness, 2, 2);
        Assert.Equal(new[] { "Allocation", "BaseUnitLabel" }, second.Rows.Select(row => row[0]).ToArray());
        Assert.True(second.HasMore);
        Assert.Contains(new ReportingSummaryItemV1("readyPhysicalKg", "22.125"), second.Summary);
    }

    [Fact]
    public async Task Piece_cards_appear_only_when_a_label_records_pieces_and_an_empty_stock_is_a_recorded_empty_report()
    {
        var harness = new ReportingHarness();
        harness.ReadyStock.Labels.Add(ReadyLabelRow(1, "SYN-RS-001", "7", "0", "7", "0"));
        harness.ReadyStock.Totals = new("7", "0", "0", "7", 0, 0, 0, 0, 0, 0);
        var table = await RunReadyStock(harness);
        Assert.DoesNotContain(table.Summary, item => item.Id.EndsWith("Pieces", StringComparison.Ordinal));
        Assert.DoesNotContain(table.Summary, item => item.Id.Contains("Base:", StringComparison.Ordinal));
        Assert.Contains(new ReportingSummaryItemV1("baseUnitLabels", "0"), table.Summary);
        Assert.Empty(table.SourceStatuses);

        var empty = new ReportingHarness();
        empty.ReadyStock.Totals = new("0", "0", "0", "0", 0, 0, 0, 0, 0, 0);
        var none = await RunReadyStock(empty);
        Assert.Empty(none.Rows);
        Assert.Contains(new ReportingSummaryItemV1("readyPhysicalKg", "0"), none.Summary);
    }

    [Fact]
    public async Task A_company_over_the_label_bound_is_refused_and_never_shown_as_a_cut_list()
    {
        var harness = WithReadyStock();
        harness.ReadyStock.TooManyLabels = true;
        Assert.Equal((503, ReportingProblemCodesV1.SourceTooManyLabels), await Code(() => RunReadyStock(harness)));
    }

    [Fact]
    public async Task A_malformed_ready_stock_owner_answer_fails_the_whole_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeReadyStock> arrange)
        {
            var harness = WithReadyStock();
            arrange(harness.ReadyStock);
            return await Code(() => RunReadyStock(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.AnswerAs = ReportingHarness.OtherCompany));
        Assert.Equal(unavailable, await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Unavailable));
        Assert.Equal((403, "forbidden"), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.Denied));
        Assert.Equal((503, ReportingProblemCodesV1.SourceNotConnected), await RunWith(source => source.Outcome = ReportingSourceOutcomeV1.NotConnected));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = null));
        // The same label twice; a label without stock (KLN-D146); the screen's identity broken; a non-invariant amount.
        Assert.Equal(unavailable, await RunWith(source => source.Labels.Add(source.Labels[1])));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalKg = "0", AvailableKg = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { AvailableKg = "6" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalKg = "7,0" }));
        // Allocations that do not add up to the allocated part, an allocation without its order, an order on another demand.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with
        {
            Allocations = [source.Labels[0].Allocations[0] with { RemainingKg = "4" }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with
        {
            Allocations = [source.Labels[0].Allocations[0] with { SalesOrderId = null }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[2] = source.Labels[2] with
        {
            Allocations = [source.Labels[2].Allocations[0] with { SalesOrderId = ReadyOrder, SalesOrderLineId = ReadyOrderLine }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { Allocations = source.Labels[0].Allocations }));
        // Piece figures that do not fit their state, and cards that are not the sums of the rows.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { PhysicalPieces = 4 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { AvailablePieces = 6 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[2] = source.Labels[2] with { AllocatedPieces = 1 }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { PieceState = "Estimated" }));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = source.Totals! with { AvailableKg = "14.6" }));
        Assert.Equal(unavailable, await RunWith(source => source.Totals = source.Totals! with { PhysicalPieces = 15 }));
    }

    [Fact]
    public async Task A_malformed_base_unit_owner_answer_fails_the_whole_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeReadyStock> arrange)
        {
            var harness = WithReadyStock();
            arrange(harness.ReadyStock);
            return await Code(() => RunReadyStock(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels.Add(source.BaseUnitLabels[0] with { LabelId = ReadyLabel(1) })));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[0] = source.BaseUnitLabels[0] with { Physical = "0", Available = "0" }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[1] = source.BaseUnitLabels[1] with { Available = "9" }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[1] = source.BaseUnitLabels[1] with
        {
            Allocations = [source.BaseUnitLabels[1].Allocations[0] with { RemainingQuantity = "3" }],
        }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[1] = source.BaseUnitLabels[1] with
        {
            Allocations = [source.BaseUnitLabels[1].Allocations[0] with { AllocationId = ReadyAllocation(1) }],
        }));
        // A unit named two ways, two units under one code, an empty unit code.
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels.Add(source.BaseUnitLabels[1] with
        {
            LabelId = ReadyLabel(6), LabelCode = "SYN-RS-006", UnitCode = "metre", Allocations = [], Allocated = "0", Available = "12.5",
        })));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[0] = source.BaseUnitLabels[0] with { UnitCode = "m" }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[0] = source.BaseUnitLabels[0] with { UnitCode = " " }));
        // Per-unit cards that are not the sums of that unit's rows, a missing unit, a unit added to another.
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitTotals[1] = source.BaseUnitTotals[1] with { Available = "8" }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitTotals[1] = source.BaseUnitTotals[1] with { Labels = 2 }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitTotals.RemoveAt(0)));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitTotals =
            [new(ReadyMetre, "m", 2, "25", "2.5", "4", "18.5")]));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitTotals[0] = source.BaseUnitTotals[0] with { UnitCode = "pcs" }));
    }

    [Fact]
    public async Task A_permission_revoked_while_the_ready_stock_owner_read_ran_releases_nothing()
    {
        var harness = WithReadyStock();
        var authority = new FakeAuthority(ReadyStockRead) { RevokeAfter = ReadyStockRead.Length };
        var refused = await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReportingHarness.Company, authority).RunAsync("ready-stock", new Dictionary<string, string?>(), null, null));
        Assert.Equal(403, refused.StatusCode);
        Assert.Single(harness.ReadyStock.Asked);
    }

    [Fact]
    public async Task A_ready_stock_export_keeps_row_kind_label_and_allocation_and_writes_the_screen_texts()
    {
        var harness = WithReadyStock();
        var request = new ReportingExportRequestV1("xlsx", new Dictionary<string, string?>(), 1, 100, ["labelCode", "allocatedKg", "salesOrderId"]);
        Assert.Equal(403, (await Assert.ThrowsAsync<ReportingException>(() =>
            harness.Service(Reader, ReadyStockRead).ExportAsync("ready-stock", request))).StatusCode);
        var csv = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock",
            request with { Format = "csv" });
        var lines = Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3).Split("\r\n");
        Assert.Equal("Etiket,Tahsisli kg,Sipariş kimliği,Satır türü,Etiket kimliği,Tahsisli,Tahsis kimliği,Stok sahipliği", lines[0]);
        Assert.Equal($"SYN-RS-002,4.5,{ReadyOrder:D},Tahsis,{ReadyLabel(2):D},Evet,{ReadyAllocation(1):D},Kendi stoğumuz", lines[3]);
        Assert.Equal(8, csv.RowCount);
        var xlsx = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock", request);
        Assert.Equal(8, xlsx.RowCount);

        // A base-unit label exports in its own unit: the unit and its quantity, never a kilogram figure.
        var units = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock",
            request with { Format = "csv", Columns = ["labelCode", "unitCode", "physicalQuantity", "physicalKg"] });
        var unitLines = Encoding.UTF8.GetString(units.Content, 3, units.Content.Length - 3).Split("\r\n");
        Assert.Equal("Etiket,Birim,Fiziksel miktar (birimiyle),Fiziksel kg,Satır türü,Etiket kimliği,Tahsisli,Tahsis kimliği,Stok sahipliği",
            unitLines[0]);
        Assert.Equal($"SYN-RS-002M,m,15,,Temel birimli etiket,{ReadyLabel(4):D},Evet,,Kendi stoğumuz", unitLines[4]);
    }

    private static readonly Guid ReadyCustomer = Guid.Parse("f6000000-0000-4000-8000-000000000401");

    /// <summary>AG-038: company 1,000 kg + customer 400 kg (and customer metres), the customer named by Counterparty.</summary>
    private static ReportingHarness WithOwnAndCustomerStock()
    {
        var harness = new ReportingHarness();
        harness.ReadyStock.Labels.Add(ReadyLabelRow(1, "SYN-RS-OWN", "1000", "0", "1000", "0"));
        harness.ReadyStock.Labels.Add(ReadyLabelRow(2, "SYN-RS-CUS", "400", "0", "400", "0") with
        {
            OwnerKind = "Counterparty", OwnerId = ReadyCustomer, Ownership = "ThirdParty", OwnerCode = "SYN-C-001", OwnerName = "SENTETIK Müşteri A.Ş.",
        });
        harness.ReadyStock.BaseUnitLabels.Add(new(ReadyLabel(3), "SYN-RS-CUS-M", ReadyProduct, ReadyLocation, ReadyMetre, "m", "8", "0", "0", "8", [],
            "Counterparty", ReadyCustomer, "ThirdParty", null, null));
        harness.ReadyStock.Totals = new("1000", "0", "0", "1000", 0, 0, 0, 0, 0, 0);
        harness.ReadyStock.ThirdPartyTotals = new("400", "0", "0", "400", 0, 0, 0, 0, 0, 0);
        harness.ReadyStock.ThirdPartyBaseUnitTotals = [new(ReadyMetre, "m", 1, "8", "0", "0", "8")];
        return harness;
    }

    [Fact]
    public async Task Our_stock_cards_total_only_the_companys_own_goods_and_customer_stock_is_a_separate_group_never_added()
    {
        var table = await RunReadyStock(WithOwnAndCustomerStock());

        // 1,000 kg own and 400 kg emanet: the own cards say 1,000 and the third-party cards 400; nowhere 1,400.
        Assert.Equal(new[]
        {
            new ReportingSummaryItemV1("readyPhysicalKg", "1000"), new ReportingSummaryItemV1("readyAllocatedKg", "0"),
            new ReportingSummaryItemV1("readyAvailableKg", "1000"), new ReportingSummaryItemV1("readyBlockedKg", "0"),
            new ReportingSummaryItemV1("readyThirdPartyPhysicalKg", "400"), new ReportingSummaryItemV1("readyThirdPartyAllocatedKg", "0"),
            new ReportingSummaryItemV1("readyThirdPartyAvailableKg", "400"), new ReportingSummaryItemV1("readyThirdPartyBlockedKg", "0"),
            new ReportingSummaryItemV1("readyThirdPartyPhysicalBase:m", "8"), new ReportingSummaryItemV1("readyThirdPartyAllocatedBase:m", "0"),
            new ReportingSummaryItemV1("readyThirdPartyAvailableBase:m", "8"), new ReportingSummaryItemV1("readyThirdPartyBlockedBase:m", "0"),
            new ReportingSummaryItemV1("labels", "3"), new ReportingSummaryItemV1("thirdPartyLabels", "2"),
            new ReportingSummaryItemV1("allocatedLabels", "0"), new ReportingSummaryItemV1("pieceTrackedLabels", "0"),
            new ReportingSummaryItemV1("pieceIncompleteLabels", "0"), new ReportingSummaryItemV1("baseUnitLabels", "1"),
            new ReportingSummaryItemV1("pageRows", "3"),
        }, table.Summary.ToArray());
        Assert.DoesNotContain(table.Summary, item => item.Value == "1400");
        // Every row carries its owner: the customer's code and name from Counterparty; without them, kind and id only.
        Assert.Equal(new[] { "SYN-RS-CUS", "SYN-RS-CUS-M", "SYN-RS-OWN" }, table.Rows.Select(row => row[1]).ToArray());
        Assert.Equal(new string?[] { "ThirdParty", "Counterparty", ReadyCustomer.ToString("D"), "SYN-C-001", "SENTETIK Müşteri A.Ş.", null },
            table.Rows[0].Skip(24).ToArray());
        Assert.Equal(new string?[] { "ThirdParty", "Counterparty", ReadyCustomer.ToString("D"), null, null, null }, table.Rows[1].Skip(24).ToArray());
        Assert.Equal(OwnCells, table.Rows[2].Skip(24).ToArray());

        // The export writes the screen's owner texts.
        var harness = WithOwnAndCustomerStock();
        var csv = await harness.Service(Reader, [.. ReadyStockRead, ErpPermissions.ReportingExport]).ExportAsync("ready-stock",
            new ReportingExportRequestV1("csv", new Dictionary<string, string?>(), 1, 100, ["labelCode", "ownerKind", "ownerName", "physicalKg"]));
        var lines = Encoding.UTF8.GetString(csv.Content, 3, csv.Content.Length - 3).Split("\r\n");
        Assert.Equal("Etiket,Mal sahibi türü,Mal sahibi,Fiziksel kg,Satır türü,Etiket kimliği,Tahsisli,Tahsis kimliği,Stok sahipliği", lines[0]);
        Assert.Equal($"SYN-RS-CUS,Cari (müşteri / fason / emanet),SENTETIK Müşteri A.Ş.,400,Etiket,{ReadyLabel(2):D},Hayır,,Müşteri / fason / emanet malı",
            lines[1]);
    }

    [Fact]
    public async Task A_wrong_ownership_mark_or_card_fails_the_report_closed()
    {
        async Task<(int, string)> RunWith(Action<FakeReadyStock> arrange)
        {
            var harness = WithOwnAndCustomerStock();
            arrange(harness.ReadyStock);
            return await Code(() => RunReadyStock(harness));
        }

        var unavailable = (503, ReportingProblemCodesV1.SourceUnavailable);
        // The mark must follow the owner: customer goods marked own, our goods marked third-party, another company marked own.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { Ownership = "Own" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { Ownership = "ThirdParty" }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { OwnerId = ReportingHarness.OtherCompany }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { OwnerKind = "Unknown" }));
        Assert.Equal(unavailable, await RunWith(source => source.BaseUnitLabels[0] = source.BaseUnitLabels[0] with { OwnerId = Guid.Empty }));
        // A name without its code, or a Counterparty name on a company owner, is not Counterparty's answer.
        Assert.Equal(unavailable, await RunWith(source => source.Labels[1] = source.Labels[1] with { OwnerCode = null }));
        Assert.Equal(unavailable, await RunWith(source => source.Labels[0] = source.Labels[0] with { OwnerCode = "X", OwnerName = "Y" }));
        // The own cards may not hide the customer's 400 kg, nor the third-party cards drop it.
        Assert.Equal(unavailable, await RunWith(source => source.Totals = new("1400", "0", "0", "1400", 0, 0, 0, 0, 0, 0)));
        Assert.Equal(unavailable, await RunWith(source => source.ThirdPartyTotals = new("0", "0", "0", "0", 0, 0, 0, 0, 0, 0)));
        Assert.Equal(unavailable, await RunWith(source => source.ThirdPartyTotals = null));
        Assert.Equal(unavailable, await RunWith(source => source.ThirdPartyBaseUnitTotals = []));
        // A broken URT-D22 record does not excuse a malformed answer: its allocations must still add up.
        Assert.Equal(unavailable, await RunWith(source =>
        {
            source.Labels[1] = source.Labels[1] with
            {
                AllocatedKg = "50", AvailableKg = "350",
                Allocations = [new ReportingReadyStockSourceAllocationV1(ReadyAllocation(9), "40", null, "sales.order-line", ReadyOrder, ReadyOrderLine)],
            };
            source.ThirdPartyTotals = new("400", "0", "50", "350", 0, 0, 0, 0, 0, 0);
        }));

        // A fason service order on the customer's own goods is legitimate (LOJ-D1..D5) and listed in the third-party group.
        var fason = WithOwnAndCustomerStock();
        fason.ReadyStock.Labels[1] = fason.ReadyStock.Labels[1] with
        {
            AllocatedKg = "50", AvailableKg = "350",
            Allocations = [new ReportingReadyStockSourceAllocationV1(ReadyAllocation(9), "50", null, "sales.subcontract-service-order-line", null, null)],
        };
        fason.ReadyStock.ThirdPartyTotals = new("400", "0", "50", "350", 0, 0, 0, 0, 0, 0);
        var table = await RunReadyStock(fason);
        Assert.Contains(new ReportingSummaryItemV1("readyThirdPartyAllocatedKg", "50"), table.Summary);
        Assert.Contains(new ReportingSummaryItemV1("readyAllocatedKg", "0"), table.Summary);
    }

    [Fact]
    public async Task Customer_goods_allocated_to_a_sales_order_are_listed_not_calculable_and_mark_the_third_party_free_total_incomplete()
    {
        // URT-D22 negative case: 1,000 kg own + 400 kg emanet, and a broken 50 kg sales order allocation on the emanet goods (and
        // 2 m on the customer's metres). One broken record must not close everyone's report (no 503).
        var harness = WithOwnAndCustomerStock();
        harness.ReadyStock.Labels[1] = harness.ReadyStock.Labels[1] with
        {
            AllocatedKg = "50", AvailableKg = "350",
            Allocations = [new ReportingReadyStockSourceAllocationV1(ReadyAllocation(9), "50", null, "sales.order-line", ReadyOrder, ReadyOrderLine)],
        };
        harness.ReadyStock.ThirdPartyTotals = new("400", "0", "50", "350", 0, 0, 0, 0, 0, 0);
        harness.ReadyStock.BaseUnitLabels[0] = harness.ReadyStock.BaseUnitLabels[0] with
        {
            Allocated = "2", Available = "6",
            Allocations = [new ReportingReadyStockSourceBaseUnitAllocationV1(ReadyAllocation(10), "2", "sales.order-line", ReadyOrder, ReadyOrderLine)],
        };
        harness.ReadyStock.ThirdPartyBaseUnitTotals = [new(ReadyMetre, "m", 1, "8", "0", "2", "6")];
        var table = await RunReadyStock(harness);

        // Own stock is untouched: 1,000 kg, free 1,000.
        Assert.Contains(new ReportingSummaryItemV1("readyPhysicalKg", "1000"), table.Summary);
        Assert.Contains(new ReportingSummaryItemV1("readyAvailableKg", "1000"), table.Summary);
        // The third-party free totals are withheld (never a silently wrong number) and said to be incomplete.
        Assert.DoesNotContain(table.Summary, item => item.Id == "readyThirdPartyAvailableKg" || item.Id == "readyThirdPartyAvailableBase:m");
        Assert.Contains(new ReportingSummaryItemV1("readyThirdPartyAvailableIncomplete", "2"), table.Summary);
        Assert.Contains(new ReportingSummaryItemV1("readyThirdPartyPhysicalKg", "400"), table.Summary);
        Assert.Contains(new ReportingSummaryItemV1("readyThirdPartyAllocatedKg", "50"), table.Summary);
        Assert.Contains(new ReportingSummaryItemV1("readyThirdPartyPhysicalBase:m", "8"), table.Summary);
        Assert.DoesNotContain(table.Summary, item => item.Id == "readyAvailableIncomplete");
        // The rows are listed in the third-party group: free quantity empty (not 0), the reason on the label and its sales allocation.
        var columns = ReportingCatalogV1.Find("ready-stock")!.Columns.Select(column => column.Id).ToList();
        int At(string id) => columns.IndexOf(id);
        Assert.Equal(new[] { "Label", "Allocation", "BaseUnitLabel", "Allocation", "Label" }, table.Rows.Select(row => row[0]).ToArray());
        var customerKg = table.Rows[0];
        Assert.Equal(("ThirdParty", "400", "50", (string?)null, "SalesAllocationOnThirdParty"), (customerKg[At("ownership")],
            customerKg[At("physicalKg")], customerKg[At("allocatedKg")], customerKg[At("availableKg")], customerKg[At("availableState")]));
        Assert.Equal("SalesAllocationOnThirdParty", table.Rows[1][At("availableState")]);
        var customerMetre = table.Rows[2];
        Assert.Equal(("8", (string?)null, "SalesAllocationOnThirdParty"), (customerMetre[At("physicalQuantity")], customerMetre[At("availableQuantity")],
            customerMetre[At("availableState")]));
        Assert.Equal(("1000", (string?)null), (table.Rows[4][At("availableKg")], table.Rows[4][At("availableState")]));
        Assert.Equal("Hesaplanamadı: müşteri malına satış tahsisi var",
            ReportingTextsTrV1.CellValue("ready-stock", "availableState", "SalesAllocationOnThirdParty"));

        // Read failures, permission and company mismatches stay closed exactly as before.
        harness.ReadyStock.Outcome = ReportingSourceOutcomeV1.Unavailable;
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Code(() => RunReadyStock(harness)));
        harness.ReadyStock.Outcome = ReportingSourceOutcomeV1.Found;
        harness.ReadyStock.AnswerAs = ReportingHarness.OtherCompany;
        Assert.Equal((503, ReportingProblemCodesV1.SourceUnavailable), await Code(() => RunReadyStock(harness)));
    }
}
