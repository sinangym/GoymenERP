using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Balances;
using GoymenERP.Modules.Inventory.Domain.CustomerReceipts;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Quantities;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using static GoymenERP.Inventory.UnitTests.InventoryFixture;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>URT-D38 (AG-042): the customer goods receipt and its undo. Every number here is synthetic.</summary>
public sealed class CustomerGoodsReceiptTests
{
    private static readonly DateOnly Today = new(2026, 12, 22);

    [Fact]
    public void A_received_piece_belongs_to_the_customer_is_kept_by_the_company_and_posts_one_receipt()
    {
        var receipt = Receipt(Line("MM-1", 1250.5m, pieces: 12));
        var line = Assert.Single(receipt.Lines);

        var movement = receipt.ReceiptOf(line, At);
        var posted = Assert.Single(movement.Lines);

        Assert.Equal((line.Id, StockMovementKind.Receipt), (movement.Id, movement.Kind));
        Assert.Equal((StockPartyKind.Counterparty, CustomerC), (posted.Position.Owner.Kind, posted.Position.Owner.Id));
        Assert.Equal((StockPartyKind.Company, CompanyA), (posted.Position.Custodian.Kind, posted.Position.Custodian.Id));
        Assert.Equal((StockDirection.In, 1250.5m, 12, BlockState.Free),
            (posted.Direction, posted.Quantity.Value, posted.Pieces?.Value, posted.Position.Block));
    }

    [Fact]
    public void The_undo_takes_exactly_the_received_piece_out_once_and_a_second_undo_finds_no_stock()
    {
        var ledger = new StockLedger();
        var receipt = Receipt(Line("MM-1", 1250.5m, pieces: 12));
        var line = Assert.Single(receipt.Lines);
        var position = receipt.PositionOf(line);
        ledger.Apply(receipt.ReceiptOf(line, At));

        StockMovement Undo() => CustomerGoodsReceipt.ReversalOf(Guid.NewGuid(), receipt.Id, line.Id, position, line.Quantity,
            line.Pieces, At);
        ledger.Apply(Undo());

        Assert.Equal(0m, ledger.QuantityAt(position).Value);
        Assert.Throws<InventoryRuleException>(() => { ledger.Apply(Undo()); });
        Assert.Equal(18, (int)StockMovementKind.CustomerGoodsReceiptReversal);
    }

    [Fact]
    public void The_reversal_kind_is_one_free_outgoing_line()
    {
        Assert.Throws<InventoryRuleException>(() => Movement(StockMovementKind.CustomerGoodsReceiptReversal,
            In(Position(owner: OwnedByCustomer), 10m)));
        Assert.Throws<InventoryRuleException>(() => Movement(StockMovementKind.CustomerGoodsReceiptReversal,
            Out(Position(owner: OwnedByCustomer), 10m), Out(Position(owner: OwnedByCustomer), 5m)));
    }

    [Theory]
    [InlineData(null, "2026-12-20", "T-1", InventoryRuleCodes.CustomerReceiptDocumentRequired)]
    [InlineData("  ", "2026-12-20", "T-1", InventoryRuleCodes.CustomerReceiptDocumentRequired)]
    [InlineData("IRS-1", null, "T-1", InventoryRuleCodes.CustomerReceiptDocumentRequired)]
    [InlineData("IRS-1", "2026-12-20", null, InventoryRuleCodes.CustomerReceiptWeighingRequired)]
    public void The_document_with_its_date_and_the_weighing_ticket_are_mandatory_together(string? number, string? date,
        string? ticket, string code)
    {
        var refusal = Assert.Throws<InventoryRuleException>(() => new CustomerGoodsReceiptEvidence(number, Date(date), ticket));
        Assert.Equal(code, refusal.Code);
    }

    /// <summary>Q-20261222-11 = A: goods with both papers are received at once; a waiting record always names what is missing.</summary>
    [Fact]
    public void A_waiting_record_names_its_missing_paper_its_reference_and_its_responsible_person()
    {
        var waiting = Arrival(documentMissing: true, weighingMissing: false);

        Assert.Equal(("GEC-1", true, false, "SENTETIK Sorumlu", 5000m), (waiting.TemporaryReference, waiting.DocumentMissing,
            waiting.WeighingMissing, waiting.ResponsiblePerson, waiting.DeclaredQuantity?.Value));
        Assert.Throws<InventoryRuleException>(() => Arrival(documentMissing: false, weighingMissing: false));
        Assert.Throws<InventoryRuleException>(() => Arrival(reference: " "));
        Assert.Throws<InventoryRuleException>(() => Arrival(responsible: null));
        Assert.Throws<InventoryRuleException>(() => Arrival(owner: CompanyA));
    }

    [Fact]
    public void The_company_cannot_be_its_own_customer_and_a_label_code_is_received_once()
    {
        Assert.Throws<InventoryRuleException>(() => Receipt(CompanyA, Line("MM-1", 10m)));
        Assert.Throws<InventoryRuleException>(() => Receipt());
        Assert.Throws<InventoryRuleException>(() => Receipt(Line("MM-1", 10m), Line("mm-1", 20m)));
        Assert.Throws<InventoryRuleException>(() => Receipt(Line("MM-1", 10m, company: CompanyB)));
    }

    [Fact]
    public void The_store_keeps_one_line_per_receipt_movement_and_one_undo_per_line()
    {
        using var db = Db();
        var model = db.GetService<IDesignTimeModel>().Model;
        var receipt = model.FindEntityType(typeof(CustomerGoodsReceiptRow))!;
        var line = model.FindEntityType(typeof(CustomerGoodsReceiptLineRow))!;
        var reversal = model.FindEntityType(typeof(CustomerGoodsReceiptReversalRow))!;

        Assert.All([receipt, line, reversal], entity => Assert.NotEmpty(entity.GetDeclaredQueryFilters()));
        Assert.Equal(["CompanyId", "LineId"], line.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Equal(["CompanyId", "LineId"], reversal.FindPrimaryKey()!.Properties.Select(property => property.Name));
        Assert.Contains(line.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(MovementRow));
        Assert.Contains(reversal.GetForeignKeys(), key => key.PrincipalEntityType.ClrType == typeof(MovementRow));
        // Q-20261222-11 = A: the schema itself holds no receipt without both papers, and one receipt per waiting record.
        Assert.False(receipt.FindProperty(nameof(CustomerGoodsReceiptRow.DocumentNumber))!.IsNullable);
        Assert.False(receipt.FindProperty(nameof(CustomerGoodsReceiptRow.DocumentDate))!.IsNullable);
        Assert.False(receipt.FindProperty(nameof(CustomerGoodsReceiptRow.WeighingTicketNumber))!.IsNullable);
        var completed = Assert.Single(receipt.GetIndexes(), index => index.Properties.Any(property => property.Name == "ArrivalId")
            && index.Properties.All(property => property.Name != "OwnerPartyId"));
        Assert.Equal((true, "[ArrivalId] IS NOT NULL"), (completed.IsUnique, completed.GetFilter()));
        var arrival = model.FindEntityType(typeof(CustomerGoodsArrivalRow))!;
        Assert.NotEmpty(arrival.GetDeclaredQueryFilters());
        Assert.All(arrival.GetForeignKeys(), key => Assert.StartsWith("Organization", key.PrincipalEntityType.ClrType.Name, StringComparison.Ordinal));
        Assert.Equal(InventoryDbContext.CustomerGoodsReceiptEvidenceCheck,
            Assert.Single(receipt.GetCheckConstraints(), check => check.Name == "CK_CustomerGoodsReceipts_Evidence").Sql);
    }

    [Fact]
    public void The_migration_only_adds_and_its_Down_refuses_first_while_a_receipt_or_reversal_exists()
    {
        var migration = new AddCustomerGoodsReceipts();

        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql;
        Assert.Contains("THROW 52633", guard, StringComparison.Ordinal);
        Assert.Contains("[inventory].[CustomerGoodsArrivals]", guard, StringComparison.Ordinal);
        Assert.Contains("[inventory].[CustomerGoodsReceipts]", guard, StringComparison.Ordinal);
        Assert.Contains("[Kind] > 16", guard, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>());
        Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(["CustomerGoodsArrivals", "CustomerGoodsReceiptLines", "CustomerGoodsReceiptReversals", "CustomerGoodsReceipts"],
            migration.UpOperations.OfType<CreateTableOperation>().Select(table => table.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(false, true, true, 401)]
    [InlineData(true, false, true, 403)]
    [InlineData(true, true, false, 403)]
    public async Task Nothing_is_read_without_a_fresh_company_wide_grant(bool authenticated, bool granted, bool companyWide, int status)
    {
        using var db = Db();
        var company = new CompanyContext();
        company.Set(CompanyA);
        var store = new InventoryStore(db, company, new Collector(), new InventoryKilogramScale(null!), TimeProvider.System);
        // The database does not exist: reaching it would not answer with these codes.
        var service = new InventoryCustomerGoodsReceiptService(store, company, new User(authenticated),
            new Authority(granted, companyWide), TimeProvider.System);
        var transport = new InventoryCommandMetadata("actor", "x", [], "corr", null, "key", "Web");

        var record = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.RecordAsync(
            new(Guid.NewGuid(), CustomerC, Guid.NewGuid(), Warehouse1, Today, []), transport));
        var undo = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.ReverseLineAsync(
            Guid.NewGuid(), Guid.NewGuid(), new("1", "Yanlış kabul"), transport));
        var read = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.ListAsync());

        var wait = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.RecordArrivalAsync(
            new(Guid.NewGuid(), CustomerC, Guid.NewGuid(), Warehouse1, At, "GEC-1", true, false, "SENTETIK Sorumlu"), transport));
        var waiting = await Assert.ThrowsAsync<InventoryCustomerGoodsReceiptException>(() => service.ListArrivalsAsync());

        Assert.Equal((status, status, status), (record.Status, undo.Status, read.Status));
        Assert.Equal((status, status), (wait.Status, waiting.Status));
    }

    private static CustomerGoodsArrival Arrival(bool documentMissing = true, bool weighingMissing = false, string? reference = " GEC-1 ",
        string? responsible = "SENTETIK Sorumlu", Guid? owner = null) =>
        new(Guid.NewGuid(), CompanyA, owner ?? CustomerC, Warehouse1, At, reference, documentMissing, weighingMissing, responsible,
            Kilograms.Positive(5000m));

    private static CustomerGoodsReceipt Receipt(params CustomerGoodsReceiptLine[] lines) => Receipt(CustomerC, lines);

    private static CustomerGoodsReceipt Receipt(Guid owner, params CustomerGoodsReceiptLine[] lines) =>
        new(Guid.NewGuid(), CompanyA, owner, Warehouse1, Today, new CustomerGoodsReceiptEvidence("IRS-1", Today, "T-1"), null, lines);

    private static CustomerGoodsReceiptLine Line(string code, decimal kilograms, int? pieces = null, Guid? company = null)
    {
        var lot = new MaterialLot(Guid.NewGuid(), company ?? CompanyA, CoilProduct, "D-1", null);
        return new(Guid.NewGuid(), lot, new MaterialLabel(Guid.NewGuid(), company ?? CompanyA, code, CoilProduct, lot.Id, "1",
            heatNumber: "D-1"), Kilograms.Positive(kilograms), pieces is { } count ? PieceCount.Positive(count) : null);
    }

    private static DateOnly? Date(string? value) =>
        value is null ? null : DateOnly.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static InventoryDbContext Db()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new InventoryDbContext(new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer("Server=unused.invalid;Database=unused;Connect Timeout=1;").Options, company);
    }

    private sealed class Collector : IAuditEventCollector
    {
        public void Enqueue(AuditEventDraft draft) => throw new InvalidOperationException("A refused command enqueues no audit.");
    }

    private sealed class User(bool authenticated) : ICurrentUser
    {
        public bool IsAuthenticated => authenticated;
        public string? UserId => "actor";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class Authority(bool granted, bool companyWide) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(granted, companyWide, new HashSet<string>(), new HashSet<Guid>(),
                new HashSet<Guid>(), new HashSet<Guid>()));
    }
}
