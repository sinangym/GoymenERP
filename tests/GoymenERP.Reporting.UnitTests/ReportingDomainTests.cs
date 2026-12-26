using System.IO.Compression;
using System.Text;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;

namespace GoymenERP.Reporting.UnitTests;

/// <summary>SENTETIK values only. The pure parts of the report centre: catalogue, parameters, calculators and file writers.</summary>
public sealed class ReportingDomainTests
{
    [Fact]
    public void The_manifest_names_are_registered_permissions_and_every_required_permission_is_known()
    {
        Assert.Equal(ErpPermissions.ReportingExport, ReportingPermissionManifestV1.Export);
        Assert.Equal(ErpPermissions.ReportingAuditorPackageExport, ReportingPermissionManifestV1.AuditorPackageExport);
        Assert.Equal(ErpPermissions.ReportingIntercompanyRead, ReportingPermissionManifestV1.IntercompanyRead);
        Assert.All(ReportingPermissionManifestV1.Names, name => Assert.True(ErpPermissions.IsKnown(name)));
        Assert.All(ReportingCatalogV1.Reports.SelectMany(report => report.RequiredPermissions),
            permission => Assert.True(ErpPermissions.IsKnown(permission)));
        Assert.Equal(new[] { "stock-aging", "otif", "recall", "intercompany", "party-aging", "customer-returns",
            "receivable-aging-summary", "party-balances", "ready-stock", "shipments", "dispatch-difference" },
            ReportingCatalogV1.Reports.Select(report => report.Id).ToArray());
        // ROL-D15: the separate intercompany permission, plus Finance's own reads (the dump shows sub-ledger money).
        Assert.Equal(new[] { ErpPermissions.ReportingIntercompanyRead, ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead },
            ReportingCatalogV1.Find(ReportingCatalogV1.Intercompany)!.RequiredPermissions.ToArray());
    }

    [Fact]
    public void Decided_measures_take_no_parameter()
    {
        // YOL-D29: OTIF has no tolerance; only the period is asked.
        var otif = ReportingCatalogV1.Find(ReportingCatalogV1.Otif)!;
        Assert.Equal(new[] { "from", "to" }, otif.Parameters.Select(parameter => parameter.Id).ToArray());
        // YOL-D30: the receivable/payable buckets are fixed; only the measuring date and the direction are asked.
        var party = ReportingCatalogV1.Find(ReportingCatalogV1.PartyAging)!;
        Assert.Equal(new[] { "asOf", "direction" }, party.Parameters.Select(parameter => parameter.Id).ToArray());
        Assert.Equal(new[] { ErpPermissions.FinanceOpenItemsRead, ErpPermissions.FinanceOpenItemsAmountRead }, party.RequiredPermissions.ToArray());
        // YOL-D39: stock aging has fixed buckets from the label root's entry; only the measuring date and narrowing are asked.
        var aging = ReportingCatalogV1.Find(ReportingCatalogV1.StockAging)!;
        Assert.Equal(new[] { "asOf", "productId", "locationId" }, aging.Parameters.Select(parameter => parameter.Id).ToArray());
        var missing = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(aging, new Dictionary<string, string?>()));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterRequired, "asOf"), (missing.StatusCode, missing.Code, missing.Field));
    }

    [Fact]
    public void The_customer_return_report_is_gated_as_the_sales_return_list_and_carries_the_list_summary_columns()
    {
        // KLN-D126: no new permission; the company-wide Sales return list's own gate (the return read and the price read).
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.CustomerReturns)!;
        Assert.Equal("sales", report.OwnerModule);
        Assert.Equal(new[] { ErpPermissions.SalesReturnsRead, ErpPermissions.SalesOrdersPriceRead }, report.RequiredPermissions.ToArray());
        Assert.Equal(new[] { "from", "to" }, report.Parameters.Select(parameter => parameter.Id).ToArray());
        Assert.All(report.Parameters, parameter => Assert.Equal((ReportingParameterKindV1.Date, true), (parameter.Kind, parameter.Required)));
        Assert.Equal(new[]
        {
            ("customerDocumentNo", ReportingColumnKindV1.Text), ("customerDocumentDate", ReportingColumnKindV1.Date),
            ("originalDocumentNo", ReportingColumnKindV1.Text), ("partyId", ReportingColumnKindV1.Identifier), ("state", ReportingColumnKindV1.Text),
            ("currencyId", ReportingColumnKindV1.Identifier), ("lineTotalAmount", ReportingColumnKindV1.Number),
            ("isShipmentLinked", ReportingColumnKindV1.Flag), ("needsReview", ReportingColumnKindV1.Flag), ("lineCount", ReportingColumnKindV1.Number),
            ("createdAt", ReportingColumnKindV1.Instant), ("customerReturnId", ReportingColumnKindV1.Identifier),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        Assert.Equal(["customerReturnId"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.CustomerReturns));
        // The same period bound as OTIF: ordered and at most the technical period.
        var reversed = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-11-30", ["to"] = "2026-11-01" }));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterInvalid, "to"), (reversed.StatusCode, reversed.Code, reversed.Field));
        var missing = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-11-01" }));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterRequired, "to"), (missing.StatusCode, missing.Code, missing.Field));
    }

    [Fact]
    public void The_party_balance_list_is_gated_as_the_party_ledger_and_the_party_read_takes_no_parameter_and_keeps_account_and_currency()
    {
        // YOL-D143: no new permission; the party ledger's read and amount read (every row carries amounts) and
        // the party read (the account list with party code and name comes from Counterparty).
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.PartyBalances)!;
        Assert.Equal("finance", report.OwnerModule);
        Assert.Equal(new[] { ErpPermissions.FinancePartyLedgerRead, ErpPermissions.FinancePartyLedgerAmountRead, ErpPermissions.CounterpartyPartiesRead },
            report.RequiredPermissions.ToArray());
        // All recorded facts: no period, no "only non-zero" filter.
        Assert.Empty(report.Parameters);
        Assert.Empty(ReportingParameterSetV1.Parse(report, new Dictionary<string, string?>()).Canonical);
        var unknown = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["asOf"] = "2026-12-19" }));
        Assert.Equal((400, ReportingProblemCodesV1.ParameterUnknown), (unknown.StatusCode, unknown.Code));
        Assert.Equal(new[]
        {
            ("partyCode", ReportingColumnKindV1.Text), ("partyName", ReportingColumnKindV1.Text),
            ("companyAccountId", ReportingColumnKindV1.Identifier), ("partyId", ReportingColumnKindV1.Identifier),
            ("currencyId", ReportingColumnKindV1.Identifier), ("debitTotal", ReportingColumnKindV1.Number),
            ("creditTotal", ReportingColumnKindV1.Number), ("balance", ReportingColumnKindV1.Number), ("balanceSide", ReportingColumnKindV1.Text),
            ("tryEquivalent", ReportingColumnKindV1.Number), ("tryEquivalentSide", ReportingColumnKindV1.Text),
            ("tryEquivalentState", ReportingColumnKindV1.Text), ("tryRateDay", ReportingColumnKindV1.Date), ("calculation", ReportingColumnKindV1.Text),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        Assert.Equal(["companyAccountId", "currencyId"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.PartyBalances));
        // Every column has a Turkish export header and every wire side/state an export text.
        Assert.All(report.Columns, column => Assert.NotEqual(column.Id, ReportingTextsTrV1.Header(column.Id)));
        Assert.Equal(("Toplam borç", "Toplam alacak", "Bakiye", "TL karşılığı"),
            (ReportingTextsTrV1.Header("debitTotal"), ReportingTextsTrV1.Header("creditTotal"), ReportingTextsTrV1.Header("balance"),
                ReportingTextsTrV1.Header("tryEquivalent")));
        Assert.Equal(("Borç", "Alacak", "Sıfır"), (ReportingTextsTrV1.CellValue(report.Id, "balanceSide", "Debit"),
            ReportingTextsTrV1.CellValue(report.Id, "balanceSide", "Credit"), ReportingTextsTrV1.CellValue(report.Id, "tryEquivalentSide", "Zero")));
        Assert.StartsWith("Hesaplanamadı", ReportingTextsTrV1.CellValue(report.Id, "tryEquivalentState", "Unavailable"));
        Assert.StartsWith("Hesaplanamadı", ReportingTextsTrV1.CellValue(report.Id, "calculation", "TooManyFacts"));
    }

    [Fact]
    public void The_ready_stock_report_is_gated_as_the_stock_position_screen_takes_no_parameter_and_keeps_row_kind_label_and_allocation()
    {
        // YOL-D144 (S-18 / E-23): no new permission; the stock-position screen's two reads. The order link is Inventory's own
        // allocation fact, so no Sales read is asked.
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.ReadyStock)!;
        Assert.Equal("inventory", report.OwnerModule);
        Assert.Equal(new[] { ErpPermissions.InventoryLabelsRead, ErpPermissions.InventoryBalancesRead }, report.RequiredPermissions.ToArray());
        Assert.Empty(report.Parameters);
        var unknown = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["asOf"] = "2026-12-19" }));
        Assert.Equal((400, ReportingProblemCodesV1.ParameterUnknown), (unknown.StatusCode, unknown.Code));
        Assert.Equal(new[]
        {
            ("rowKind", ReportingColumnKindV1.Text), ("labelCode", ReportingColumnKindV1.Text), ("labelId", ReportingColumnKindV1.Identifier),
            ("productId", ReportingColumnKindV1.Identifier), ("locationId", ReportingColumnKindV1.Identifier), ("allocated", ReportingColumnKindV1.Flag),
            ("physicalKg", ReportingColumnKindV1.Number), ("allocatedKg", ReportingColumnKindV1.Number), ("availableKg", ReportingColumnKindV1.Number),
            ("blockedKg", ReportingColumnKindV1.Number), ("pieceState", ReportingColumnKindV1.Text), ("physicalPieces", ReportingColumnKindV1.Number),
            ("allocatedPieces", ReportingColumnKindV1.Number), ("availablePieces", ReportingColumnKindV1.Number),
            ("blockedPieces", ReportingColumnKindV1.Number), ("unitCode", ReportingColumnKindV1.Text),
            ("physicalQuantity", ReportingColumnKindV1.Number), ("allocatedQuantity", ReportingColumnKindV1.Number),
            ("availableQuantity", ReportingColumnKindV1.Number), ("blockedQuantity", ReportingColumnKindV1.Number),
            ("demandKind", ReportingColumnKindV1.Text), ("salesOrderId", ReportingColumnKindV1.Identifier), ("salesOrderLineId", ReportingColumnKindV1.Identifier),
            ("allocationId", ReportingColumnKindV1.Identifier),
            // AG-038 (DEC-STK-001): the owner of every row.
            ("ownership", ReportingColumnKindV1.Text), ("ownerKind", ReportingColumnKindV1.Text), ("ownerId", ReportingColumnKindV1.Identifier),
            ("ownerCode", ReportingColumnKindV1.Text), ("ownerName", ReportingColumnKindV1.Text), ("availableState", ReportingColumnKindV1.Text),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        // The highlight flag is required: a highlighted row always carries its "Tahsisli" text (never colour only).
        // AG-038: the ownership is a mandatory axis of every stock row, so it is required too.
        Assert.Equal(["rowKind", "labelId", "allocated", "allocationId", "ownership"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.ReadyStock));
        Assert.Equal(("Kendi stoğumuz", "Müşteri / fason / emanet malı", "Mal sahibi"), (ReportingTextsTrV1.CellValue(report.Id, "ownership", "Own"),
            ReportingTextsTrV1.CellValue(report.Id, "ownership", "ThirdParty"), ReportingTextsTrV1.Header("ownerName")));
        Assert.All(report.Columns, column => Assert.NotEqual(column.Id, ReportingTextsTrV1.Header(column.Id)));
        Assert.Equal(("Fiziksel kg", "Tahsisli kg", "Kullanılabilir kg", "Bloklu kg"),
            (ReportingTextsTrV1.Header("physicalKg"), ReportingTextsTrV1.Header("allocatedKg"), ReportingTextsTrV1.Header("availableKg"),
                ReportingTextsTrV1.Header("blockedKg")));
        Assert.Equal(("Etiket", "Tahsis", "Satış siparişi"), (ReportingTextsTrV1.CellValue(report.Id, "rowKind", "Label"),
            ReportingTextsTrV1.CellValue(report.Id, "rowKind", "Allocation"), ReportingTextsTrV1.CellValue(report.Id, "demandKind", "sales.order-line")));
        // Base-unit labels are listed in their own unit (no longer a "not listed" count).
        Assert.Equal(("Temel birimli etiket", "Birim", "Fiziksel miktar (birimiyle)"), (ReportingTextsTrV1.CellValue(report.Id, "rowKind", "BaseUnitLabel"),
            ReportingTextsTrV1.Header("unitCode"), ReportingTextsTrV1.Header("physicalQuantity")));
        Assert.False(ReportingTextsTrV1.SourceStatusLabels.ContainsKey("baseUnitLabelsNotListed"));
    }

    [Fact]
    public void The_shipment_report_is_gated_as_the_open_order_report_plus_the_party_read_takes_no_parameter_and_keeps_order_and_line()
    {
        // YOL-D143 / S-22 (H-8, E-31): no new permission; the open-order report's read and the party read (customer code and name).
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.Shipments)!;
        Assert.Equal("sales", report.OwnerModule);
        Assert.Equal(new[] { ErpPermissions.SalesReportsRead, ErpPermissions.CounterpartyPartiesRead }, report.RequiredPermissions.ToArray());
        Assert.Empty(report.Parameters);
        var unknown = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-12-01" }));
        Assert.Equal((400, ReportingProblemCodesV1.ParameterUnknown), (unknown.StatusCode, unknown.Code));
        Assert.Equal(new[]
        {
            ("orderNumber", ReportingColumnKindV1.Text), ("orderId", ReportingColumnKindV1.Identifier), ("orderDate", ReportingColumnKindV1.Date),
            ("requestedDeliveryDate", ReportingColumnKindV1.Date), ("partyCode", ReportingColumnKindV1.Text), ("partyName", ReportingColumnKindV1.Text),
            ("partyId", ReportingColumnKindV1.Identifier), ("companyAccountId", ReportingColumnKindV1.Identifier),
            ("lineNumber", ReportingColumnKindV1.Number), ("salesOrderLineId", ReportingColumnKindV1.Identifier),
            ("productCode", ReportingColumnKindV1.Text), ("productName", ReportingColumnKindV1.Text), ("productId", ReportingColumnKindV1.Identifier),
            ("unitCode", ReportingColumnKindV1.Text), ("orderedQuantity", ReportingColumnKindV1.Number), ("shippedQuantity", ReportingColumnKindV1.Number),
            ("remainingQuantity", ReportingColumnKindV1.Number), ("readyQuantities", ReportingColumnKindV1.Text),
            ("readyAllocationCount", ReportingColumnKindV1.Number), ("readyState", ReportingColumnKindV1.Text),
            ("awaitingAcceptanceQuantity", ReportingColumnKindV1.Number), ("completedWithinTolerance", ReportingColumnKindV1.Flag),
            ("measureState", ReportingColumnKindV1.Text),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        Assert.Equal(["orderId", "salesOrderLineId"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.Shipments));
        Assert.All(report.Columns, column => Assert.NotEqual(column.Id, ReportingTextsTrV1.Header(column.Id)));
        // S17: the "hazır" column is no longer a kilogram column — it lists each unit apart.
        Assert.Equal(("Sipariş miktarı", "Sevk miktarı", "Kalan miktar", "Hazır (tahsis)"),
            (ReportingTextsTrV1.Header("orderedQuantity"), ReportingTextsTrV1.Header("shippedQuantity"), ReportingTextsTrV1.Header("remainingQuantity"),
                ReportingTextsTrV1.Header("readyQuantities")));
        Assert.Equal("250.5 kg · 12 adet", string.Join(ReportingTextsTrV1.ReadyQuantitySeparator,
            ReportingTextsTrV1.ReadyQuantity("250.5", "kg"), ReportingTextsTrV1.ReadyQuantity("12", "adet")));
        Assert.Equal(("Tahsisli stok var", "Tahsisli stok yok", "Ölçüldü"), (ReportingTextsTrV1.CellValue(report.Id, "readyState", "Allocated"),
            ReportingTextsTrV1.CellValue(report.Id, "readyState", "None"), ReportingTextsTrV1.CellValue(report.Id, "measureState", "Measured")));
    }

    [Fact]
    public void The_dispatch_difference_matrix_is_gated_by_existing_reads_takes_a_bounded_period_and_keeps_one_row_per_unit()
    {
        // YOL-D143 / S-22 (E-31): no new permission; the sales report read and the purchase order read (goods receipts).
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.DispatchDifference)!;
        Assert.Equal("logistics", report.OwnerModule);
        Assert.Equal(new[] { ErpPermissions.SalesReportsRead, ErpPermissions.PurchasingOrdersRead }, report.RequiredPermissions.ToArray());
        Assert.Equal(new[] { ("from", ReportingParameterKindV1.Date, true), ("to", ReportingParameterKindV1.Date, true) },
            report.Parameters.Select(parameter => (parameter.Id, parameter.Kind, parameter.Required)).ToArray());
        // The period is required, ordered and at most the catalogue's period bound (366 days: a full year, never more).
        var missing = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report, new Dictionary<string, string?> { ["from"] = "2026-12-01" }));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterRequired), (missing.StatusCode, missing.Code));
        var reversed = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-12-02", ["to"] = "2026-12-01" }));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterInvalid), (reversed.StatusCode, reversed.Code));
        var tooLong = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-01-01", ["to"] = "2027-01-02" }));
        Assert.Equal((422, ReportingProblemCodesV1.ParameterInvalid), (tooLong.StatusCode, tooLong.Code));
        var year = ReportingParameterSetV1.Parse(report, new Dictionary<string, string?> { ["from"] = "2026-01-01", ["to"] = "2027-01-01" });
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1)), (year.Date("from"), year.Date("to")));
        Assert.Equal(new[]
        {
            ("unitKind", ReportingColumnKindV1.Text), ("unitCode", ReportingColumnKindV1.Text), ("unitId", ReportingColumnKindV1.Identifier),
            ("salesQuantity", ReportingColumnKindV1.Number), ("customerReturnQuantity", ReportingColumnKindV1.Number),
            ("salesNetQuantity", ReportingColumnKindV1.Number), ("purchaseAcceptedQuantity", ReportingColumnKindV1.Number),
            ("purchaseCorrectedQuantity", ReportingColumnKindV1.Number), ("supplierReturnQuantity", ReportingColumnKindV1.Number),
            ("purchaseNetQuantity", ReportingColumnKindV1.Number), ("differenceQuantity", ReportingColumnKindV1.Number),
            ("salesLines", ReportingColumnKindV1.Number), ("customerReturnLines", ReportingColumnKindV1.Number),
            ("purchaseReceiptLines", ReportingColumnKindV1.Number), ("purchaseCorrectionLines", ReportingColumnKindV1.Number),
            ("supplierReturnLines", ReportingColumnKindV1.Number),
            ("salesRecordedKg", ReportingColumnKindV1.Number), ("salesKgMissingLines", ReportingColumnKindV1.Number),
            ("purchaseRecordedKg", ReportingColumnKindV1.Number), ("purchaseKgMissingLines", ReportingColumnKindV1.Number),
        }, report.Columns.Select(column => (column.Id, column.Kind)).ToArray());
        Assert.Equal(["unitKind", "unitId"], ReportingCatalogV1.RequiredColumns(ReportingCatalogV1.DispatchDifference));
        Assert.All(report.Columns, column => Assert.NotEqual(column.Id, ReportingTextsTrV1.Header(column.Id)));
        // The difference names its sign convention in its header: decision / 7875190992 "Alış − Satış" on the netted
        // totals; returns have their own columns; the recorded kg columns say they are gross.
        Assert.Equal(("Satış irsaliyesi miktarı", "Alış (mal kabul) miktarı", "Fark (Net alış − Net satış)"),
            (ReportingTextsTrV1.Header("salesQuantity"), ReportingTextsTrV1.Header("purchaseAcceptedQuantity"),
                ReportingTextsTrV1.Header("differenceQuantity")));
        Assert.Equal(("Müşteri iadesi miktarı", "Net satış miktarı (iade düşülmüş)", "Tedarikçiye iade miktarı", "Net alış miktarı (iade düşülmüş)"),
            (ReportingTextsTrV1.Header("customerReturnQuantity"), ReportingTextsTrV1.Header("salesNetQuantity"),
                ReportingTextsTrV1.Header("supplierReturnQuantity"), ReportingTextsTrV1.Header("purchaseNetQuantity")));
        Assert.Equal(("Satış kayıtlı kg (brüt)", "Mal kabul kayıtlı kg (brüt)"),
            (ReportingTextsTrV1.Header("salesRecordedKg"), ReportingTextsTrV1.Header("purchaseRecordedKg")));
        Assert.Equal(("KG", "Adet", "Metre", "Diğer birim"), (ReportingTextsTrV1.CellValue(report.Id, "unitKind", "Kilogram"),
            ReportingTextsTrV1.CellValue(report.Id, "unitKind", "Piece"), ReportingTextsTrV1.CellValue(report.Id, "unitKind", "Metre"),
            ReportingTextsTrV1.CellValue(report.Id, "unitKind", "Other")));
        // decision: the row of the supplier returns without a quantity in their line's unit says it is kilograms.
        Assert.Equal("Birim miktarı olmayan tedarikçiye iade (kg)", ReportingTextsTrV1.CellValue(report.Id, "unitKind", "UnmeasuredSupplierReturn"));
    }

    [Theory]
    [InlineData("nope", "1", 400, "reporting_parameter_unknown")]
    [InlineData("asOf", " 2026-11-22", 422, "reporting_parameter_invalid")]
    [InlineData("locationId", "not-a-guid", 422, "reporting_parameter_invalid")]
    [InlineData("asOf", "2026-13-01", 422, "reporting_parameter_invalid")]
    [InlineData("productId", "00000000-0000-0000-0000-000000000000", 422, "reporting_parameter_invalid")]
    public void A_wrong_parameter_is_refused_with_its_status_and_field(string name, string value, int status, string code)
    {
        var raw = new Dictionary<string, string?> { ["asOf"] = "2026-11-22" };
        raw[name] = value;
        var refused = Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(ReportingCatalogV1.Find("stock-aging")!, raw));
        Assert.Equal((status, code, name), (refused.StatusCode, refused.Code, refused.Field));
    }

    [Fact]
    public void A_period_is_ordered_and_bounded_and_canonical_values_are_recorded()
    {
        var report = ReportingCatalogV1.Find(ReportingCatalogV1.Intercompany)!;
        Assert.Equal("to", Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2026-11-02", ["to"] = "2026-11-01" })).Field);
        Assert.Equal("to", Assert.Throws<ReportingException>(() => ReportingParameterSetV1.Parse(report,
            new Dictionary<string, string?> { ["from"] = "2025-01-01", ["to"] = "2026-01-02" })).Field);
        var aging = ReportingParameterSetV1.Parse(ReportingCatalogV1.Find(ReportingCatalogV1.StockAging)!, new Dictionary<string, string?>
        {
            ["productId"] = "B0000000-0000-4000-8000-000000000001", ["asOf"] = "2026-11-22",
        });
        Assert.Equal(new[] { "asOf", "productId" }, aging.Canonical.Keys.ToArray());
        Assert.Equal("b0000000-0000-4000-8000-000000000001", aging.Canonical["productId"]);
    }

    [Theory]
    [InlineData(0, "0-30")]
    [InlineData(30, "0-30")]
    [InlineData(31, "31-60")]
    [InlineData(60, "31-60")]
    [InlineData(61, "61-90")]
    [InlineData(90, "61-90")]
    [InlineData(91, "90+")]
    [InlineData(-1, "after-as-of")]
    public void A_stock_age_falls_into_the_decided_bucket(int age, string bucket)
    {
        Assert.Equal(bucket, ReportingStockAgingCalculatorV1.Bucket(age));
        Assert.Equal(new[] { "0-30", "31-60", "61-90", "90+", "after-as-of" }, ReportingStockAgingCalculatorV1.Buckets.ToArray());
        Assert.Equal(21, ReportingStockAgingCalculatorV1.AgeDays(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 22)));
    }

    [Fact]
    public void Otif_is_the_whole_quantity_shipped_on_or_before_the_promised_day_without_tolerance()
    {
        var promised = new DateOnly(2026, 11, 10);
        var onTheDay = ReportingOtifCalculatorV1.Evaluate(promised, 100, [new(promised, 100)]);
        Assert.Equal((100m, 100m, (DateOnly?)promised, true), (onTheDay.ShippedQuantity, onTheDay.ShippedByPromisedDate, onTheDay.InFullDate, onTheDay.Otif));
        // Partial by the promise and the rest a day late: not OTIF (YOL-D29), the in-full date is the late day.
        var late = ReportingOtifCalculatorV1.Evaluate(promised, 100, [new(new DateOnly(2026, 11, 11), 40), new(new DateOnly(2026, 11, 9), 60)]);
        Assert.Equal((100m, 60m, (DateOnly?)new DateOnly(2026, 11, 11), false), (late.ShippedQuantity, late.ShippedByPromisedDate, late.InFullDate, late.Otif));
        // 99.9 of 100 on time is still partial: there is no tolerance.
        Assert.False(ReportingOtifCalculatorV1.Evaluate(promised, 100, [new(promised, 99.9m)]).Otif);
        var none = ReportingOtifCalculatorV1.Evaluate(promised, 100, []);
        Assert.Equal((0m, (DateOnly?)null, false), (none.ShippedQuantity, none.InFullDate, none.Otif));
        Assert.Throws<ArgumentException>(() => ReportingOtifCalculatorV1.Evaluate(promised, 100, [new(promised, 0)]));
        Assert.Equal("66.67", ReportingOtifCalculatorV1.Percent(2, 3));
        Assert.Null(ReportingOtifCalculatorV1.Percent(0, 0));
    }

    [Theory]
    [InlineData("2026-11-23", "notDue")]
    [InlineData("2026-11-22", "dueToday")]
    [InlineData("2026-11-21", "overdue1To30")]
    [InlineData("2026-10-23", "overdue1To30")]
    [InlineData("2026-10-22", "overdue31To60")]
    [InlineData("2026-09-23", "overdue31To60")]
    [InlineData("2026-09-22", "overdue61To90")]
    [InlineData("2026-08-24", "overdue61To90")]
    [InlineData("2026-08-23", "overdue90Plus")]
    [InlineData(null, "dueUnknown")]
    public void Party_aging_counts_the_delay_from_the_due_date_in_the_decided_buckets(string? due, string bucket)
    {
        var dueOn = due is null ? (DateOnly?)null : DateOnly.Parse(due, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(bucket, ReportingPartyAgingCalculatorV1.Bucket(dueOn, new DateOnly(2026, 11, 22)));
    }

    [Fact]
    public void The_csv_quotes_guards_formulas_and_writes_turkish_headers_with_a_bom()
    {
        var columns = new[] { new ReportingSheetColumnV1("partyName", ReportingColumnKindV1.Text), new ReportingSheetColumnV1("quantityKg", ReportingColumnKindV1.Number),
            new ReportingSheetColumnV1("otif", ReportingColumnKindV1.Flag) };
        var bytes = ReportingFileWritersV1.Csv(columns, [["=HYPERLINK(\"x\")", "-12.5", "true"], ["Çelik, A.Ş.", null, "false"]]);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes.Take(3).ToArray());
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("Cari unvanı,Miktar kg,Zamanında ve tam\r\n\"'=HYPERLINK(\"\"x\"\")\",-12.5,Evet\r\n\"Çelik, A.Ş.\",,Hayır\r\n", text);
        Assert.Throws<ArgumentException>(() => ReportingFileWritersV1.Csv(columns, [["only-one"]]));
    }

    // YOL-D45 (Sinan 2026-12-02, Issue #1189 7346755467): the exported file carries the screen's source statuses, so a page that
    // left data out never reads as complete; without statuses the bytes are exactly the table alone.
    [Fact]
    public void The_csv_appends_a_source_status_block_after_the_table_and_is_unchanged_without_statuses()
    {
        var columns = new[] { new ReportingSheetColumnV1("labelCode", ReportingColumnKindV1.Text), new ReportingSheetColumnV1("physicalKg", ReportingColumnKindV1.Number) };
        IReadOnlyList<IReadOnlyList<string?>> rows = [["ETK-1", "4.5"]];
        Assert.Equal(ReportingFileWritersV1.Csv(columns, rows), ReportingFileWritersV1.Csv(columns, rows, []));
        var bytes = ReportingFileWritersV1.Csv(columns, rows,
            [new("baseUnitPositionsNotAged", "7"), new("windowFull", "false"), new("ownerNote", "=unverified")]);
        Assert.Equal(bytes, ReportingFileWritersV1.Csv(columns, rows,
            [new("baseUnitPositionsNotAged", "7"), new("windowFull", "false"), new("ownerNote", "=unverified")]));
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Equal("Etiket,Fiziksel kg\r\nETK-1,4.5\r\n\r\nKaynak durumu\r\n"
            + "\"Yaşlandırmaya dahil edilmeyen temel birimli (adet, metre vb.) stok pozisyonu\",7\r\n"
            + "İz sınırı doldu,Hayır\r\nownerNote,'=unverified\r\n", text);
    }

    [Fact]
    public void The_xlsx_writes_the_source_status_block_as_text_rows_after_one_empty_row()
    {
        var columns = new[] { new ReportingSheetColumnV1("labelCode", ReportingColumnKindV1.Text), new ReportingSheetColumnV1("physicalKg", ReportingColumnKindV1.Number) };
        IReadOnlyList<IReadOnlyList<string?>> rows = [["ETK-1", "4.5"], ["ETK-2", "3"]];
        Assert.Equal(ReportingFileWritersV1.Xlsx("stock-aging", columns, rows), ReportingFileWritersV1.Xlsx("stock-aging", columns, rows, []));
        var content = ReportingFileWritersV1.Xlsx("stock-aging", columns, rows, [new("baseUnitPositionsNotAged", "7")]);
        using var archive = new ZipArchive(new MemoryStream(content));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.DoesNotContain("<row r=\"4\">", sheet);
        Assert.Contains("<row r=\"5\"><c r=\"A5\" t=\"inlineStr\"><is><t xml:space=\"preserve\">Kaynak durumu</t></is></c></row>", sheet);
        Assert.Contains("<c r=\"A6\" t=\"inlineStr\"><is><t xml:space=\"preserve\">Yaşlandırmaya dahil edilmeyen temel birimli (adet, metre vb.) stok pozisyonu</t></is></c>", sheet);
        Assert.Contains("<c r=\"B6\" t=\"inlineStr\"><is><t xml:space=\"preserve\">7</t></is></c>", sheet);
        Assert.DoesNotContain("<v>7</v>", sheet);
    }

    [Theory]
    [InlineData("9007199254740993", false)]
    [InlineData("1234567890123456", false)]
    [InlineData("0.1234567890123456", false)]
    [InlineData("-9007199254740993", false)]
    [InlineData("123456789012345", true)]
    [InlineData("1000000000000000", true)]
    [InlineData("0.00000000000000123456789012345", true)]
    [InlineData("1.2300000000000000", true)]
    public void Xlsx_preserves_exact_values_beyond_spreadsheet_significant_digit_precision(string value, bool numeric)
    {
        var columns = new[] { new ReportingSheetColumnV1("physicalKg", ReportingColumnKindV1.Number) };
        var content = ReportingFileWritersV1.Xlsx("precision", columns, [[value]]);
        Assert.Equal(content, ReportingFileWritersV1.Xlsx("precision", columns, [[value]]));
        using var archive = new ZipArchive(new MemoryStream(content));
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.Contains(numeric
            ? $"<c r=\"A2\"><v>{value}</v></c>"
            : $"<c r=\"A2\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{value}</t></is></c>", sheet);
        if (!numeric) Assert.DoesNotContain($"<v>{value}</v>", sheet);
    }

    [Fact]
    public void The_xlsx_is_a_deterministic_workbook_with_numbers_as_numbers_and_guarded_text()
    {
        var columns = new[] { new ReportingSheetColumnV1("labelCode", ReportingColumnKindV1.Text), new ReportingSheetColumnV1("physicalKg", ReportingColumnKindV1.Number) };
        IReadOnlyList<IReadOnlyList<string?>> rows = [["@SUM(A1)", "1250.5"], ["<E&T>", "n/a"]];
        var first = ReportingFileWritersV1.Xlsx("stock-aging", columns, rows);
        Assert.Equal(first, ReportingFileWritersV1.Xlsx("stock-aging", columns, rows));
        using var archive = new ZipArchive(new MemoryStream(first));
        Assert.Equal(new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/worksheets/sheet1.xml" },
            archive.Entries.Select(entry => entry.FullName).ToArray());
        using var reader = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var sheet = reader.ReadToEnd();
        Assert.Contains("<c r=\"B2\"><v>1250.5</v></c>", sheet);
        Assert.Contains("<t xml:space=\"preserve\">&apos;@SUM(A1)</t>", sheet);
        Assert.Contains("<t xml:space=\"preserve\">&lt;E&amp;T&gt;</t>", sheet);
        Assert.Contains("<c r=\"B3\" t=\"inlineStr\"><is><t xml:space=\"preserve\">n/a</t></is></c>", sheet);
        Assert.Contains("<t xml:space=\"preserve\">Fiziksel kg</t>", sheet);
        Assert.Equal("AA", ReportingFileWritersV1.ColumnName(26));
    }
}
