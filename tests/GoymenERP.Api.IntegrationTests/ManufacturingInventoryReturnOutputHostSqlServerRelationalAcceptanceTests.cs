using System.Data.Common;
using System.Globalization;
using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Product.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests(ITestOutputHelper output)
{
    [SqlServerFact]
    public async Task Manufacturing_return_and_output_commit_once_and_replay_after_the_order_advances()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        // Company-owned remains the compatibility path. The output is bound to its exact issued position, so a
        // Counterparty owner or custodian cannot repaint this trace.
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-RETURN-OUTPUT", 100m);
        Assert.Equal((StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA),
            (seed.OwnerKind, seed.OwnerId, seed.CustodianKind, seed.CustodianId));
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        var admission = new ManufacturingInventoryOutputAdmission(
            new ManufacturingOutputProducts(), new ManufacturingOutputLocations(seed.LocationId));
        await using var scope = ReturnOutputHostScope.Create(run, authority, admission);
        var returned = ReturnCommand(seed, 10m);
        var returnedMetadata = ManufacturingHostMetadata(run, "return-commit");

        var returnResult = await scope.Host.ReturnAsync(returned, returnedMetadata);
        var outputSeed = seed with
        {
            OrderVersion = returnResult.OrderVersion,
            ParentLabelVersion = returnResult.ParentLabelVersion,
        };
        var output = OutputCommand(outputSeed, returnResult.OrderVersion, returnResult.ParentLabelVersion, 80m);
        var outputMetadata = ManufacturingHostMetadata(run, "output-commit");
        var wrongOwner = output with { OwnerKind = StockPartyKind.Counterparty, OwnerId = customer };
        var wrongOwnerMetadata = ManufacturingHostMetadata(run, "output-wrong-owner");
        var wrongOwnerError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.DeclareOutputAsync(wrongOwner, wrongOwnerMetadata));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict),
            (wrongOwnerError.Status, wrongOwnerError.Code));
        await AssertNoOutputEffectAsync(run, outputSeed, wrongOwner, wrongOwnerMetadata.CorrelationId);

        var wrongCustodian = output with
        {
            CustodianKind = StockPartyKind.Counterparty,
            CustodianId = customer,
        };
        var wrongCustodianMetadata = ManufacturingHostMetadata(run, "output-wrong-custodian");
        var wrongCustodianError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.DeclareOutputAsync(wrongCustodian, wrongCustodianMetadata));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict),
            (wrongCustodianError.Status, wrongCustodianError.Code));
        await AssertNoOutputEffectAsync(run, outputSeed, wrongCustodian, wrongCustodianMetadata.CorrelationId);

        var outputResult = await scope.Host.DeclareOutputAsync(output, outputMetadata);

        Assert.Equal(ManufacturingWriteOutcome.Recorded, await scope.Store.RecordWorkInProgressAsync(
            seed.OrderId, outputResult.OrderVersion, Guid.NewGuid(), seed.ParentLabelId,
            new Kilograms(10m), seed.OccurredAtUtc.AddMinutes(3),
            ManufacturingHostMetadata(run, "advance-return-output-order")));
        var returnReplayMetadata = ManufacturingHostMetadata(run, "return-replay");
        var outputReplayMetadata = ManufacturingHostMetadata(run, "output-replay");
        var returnReplay = await scope.Host.ReturnAsync(returned, returnReplayMetadata);
        var outputReplay = await scope.Host.DeclareOutputAsync(output, outputReplayMetadata);

        Assert.False(returnResult.IsReplay);
        Assert.False(outputResult.IsReplay);
        Assert.True(returnReplay.IsReplay);
        Assert.True(outputReplay.IsReplay);
        Assert.Equal(3, returnResult.OrderVersion);
        Assert.Equal(returnResult.OrderVersion, returnReplay.OrderVersion);
        Assert.Equal(4, outputResult.OrderVersion);
        Assert.Equal(outputResult.OrderVersion, outputReplay.OrderVersion);
        Assert.Equal(4, returnResult.ParentLabelVersion);
        Assert.Equal(4, outputResult.ParentLabelVersion);
        Assert.Equal(2, outputResult.LabelVersion);
        Assert.Equal(5L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", returned.ReturnId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", output.OutputId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", returned.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", output.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.MovementLines WHERE MovementId = @movement "
            + "AND OwnerKind = @ownerKind AND OwnerId = @ownerId "
            + "AND CustodianKind = @custodianKind AND CustodianId = @custodianId",
            ("@movement", output.MovementId), ("@ownerKind", (int)StockPartyKind.Company),
            ("@ownerId", CompanyA), ("@custodianKind", (int)StockPartyKind.Company),
            ("@custodianId", CompanyA)));
        Assert.Equal(10m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", seed.ParentLabelId)));
        Assert.Equal(80m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", output.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", returned.ReturnId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", output.OutputId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId IN (@returnReplay, @outputReplay)",
            ("@returnReplay", returnReplayMetadata.CorrelationId),
            ("@outputReplay", outputReplayMetadata.CorrelationId)));
    }

    [SqlServerFact]
    public async Task Manufacturing_customer_input_returns_and_outputs_to_the_same_context_with_single_effect_replays()
    {
        var diagnosticPhase = "mfg_customer_arrange";
        try
        {
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var account = Guid.NewGuid();
        var commercial = new PlanCommercialContextSnapshotV1(
            customer, account, "party-v1", "account-v1");
        diagnosticPhase = "mfg_customer_issue";
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-CUSTOMER-RETURN-OUTPUT", 100m,
            StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA, commercial);
        Assert.Equal((StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA),
            (seed.OwnerKind, seed.OwnerId, seed.CustodianKind, seed.CustodianId));
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        var admission = new ManufacturingInventoryOutputAdmission(
            new ManufacturingOutputProducts(), new ManufacturingOutputLocations(seed.LocationId));
        await using var scope = ReturnOutputHostScope.Create(run, authority, admission);
        var returned = ReturnCommand(seed, 10m);
        var returnMetadata = ManufacturingHostMetadata(run, "customer-return");

        diagnosticPhase = "mfg_customer_return";
        var returnResult = await scope.Host.ReturnAsync(returned, returnMetadata);
        var outputSeed = seed with
        {
            OrderVersion = returnResult.OrderVersion,
            ParentLabelVersion = returnResult.ParentLabelVersion,
        };
        var output = OutputCommand(outputSeed, returnResult.OrderVersion, returnResult.ParentLabelVersion, 80m);

        diagnosticPhase = "mfg_customer_output";
        var wrongOwner = output with { OwnerId = Guid.NewGuid() };
        var wrongOwnerMetadata = ManufacturingHostMetadata(run, "customer-output-wrong-owner");
        var wrongOwnerError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.DeclareOutputAsync(wrongOwner, wrongOwnerMetadata));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict),
            (wrongOwnerError.Status, wrongOwnerError.Code));
        await AssertNoOutputEffectAsync(run, outputSeed, wrongOwner, wrongOwnerMetadata.CorrelationId);

        var wrongCustodian = output with
        {
            CustodianKind = StockPartyKind.Counterparty,
            CustodianId = customer,
        };
        var wrongCustodianMetadata = ManufacturingHostMetadata(run, "customer-output-wrong-custodian");
        var wrongCustodianError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.DeclareOutputAsync(wrongCustodian, wrongCustodianMetadata));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict),
            (wrongCustodianError.Status, wrongCustodianError.Code));
        await AssertNoOutputEffectAsync(run, outputSeed, wrongCustodian, wrongCustodianMetadata.CorrelationId);

        var outputMetadata = ManufacturingHostMetadata(run, "customer-output");
        var outputResult = await scope.Host.DeclareOutputAsync(output, outputMetadata);
        Assert.Equal(ManufacturingWriteOutcome.Recorded, await scope.Store.RecordWorkInProgressAsync(
            seed.OrderId, outputResult.OrderVersion, Guid.NewGuid(), seed.ParentLabelId,
            new Kilograms(10m), seed.OccurredAtUtc.AddMinutes(3),
            ManufacturingHostMetadata(run, "advance-customer-order")));
        var returnReplayMetadata = ManufacturingHostMetadata(run, "customer-return-replay");
        var outputReplayMetadata = ManufacturingHostMetadata(run, "customer-output-replay");
        diagnosticPhase = "mfg_customer_replay";
        var returnReplay = await scope.Host.ReturnAsync(returned, returnReplayMetadata);
        var outputReplay = await scope.Host.DeclareOutputAsync(output, outputReplayMetadata);

        diagnosticPhase = "mfg_customer_assert";
        Assert.False(returnResult.IsReplay);
        Assert.False(outputResult.IsReplay);
        Assert.True(returnReplay.IsReplay);
        Assert.True(outputReplay.IsReplay);
        Assert.Equal((3L, 4L, 5L), (returnResult.OrderVersion, outputResult.OrderVersion,
            await run.ScalarAsync<long>("SELECT Version FROM manufacturing.Orders WHERE Id = @id",
                ("@id", seed.OrderId))));
        Assert.Equal((4L, 4L, 2L),
            (returnResult.ParentLabelVersion, outputResult.ParentLabelVersion, outputResult.LabelVersion));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", returned.ReturnId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", output.OutputId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.MovementLines WHERE MovementId = @movement "
            + "AND OwnerKind = @ownerKind AND OwnerId = @ownerId "
            + "AND CustodianKind = @custodianKind AND CustodianId = @custodianId",
            ("@movement", returned.MovementId), ("@ownerKind", (int)StockPartyKind.Counterparty),
            ("@ownerId", customer), ("@custodianKind", (int)StockPartyKind.Company),
            ("@custodianId", CompanyA)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.MovementLines WHERE MovementId = @movement "
            + "AND OwnerKind = @ownerKind AND OwnerId = @ownerId "
            + "AND CustodianKind = @custodianKind AND CustodianId = @custodianId",
            ("@movement", output.MovementId), ("@ownerKind", (int)StockPartyKind.Counterparty),
            ("@ownerId", customer), ("@custodianKind", (int)StockPartyKind.Company),
            ("@custodianId", CompanyA)));
        Assert.Equal(10m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", seed.ParentLabelId)));
        Assert.Equal(80m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", output.LabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", returned.ReturnId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", output.OutputId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", returnMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'manufacturing.input.returned.v1' "
            + "AND EntityType = N'Manufacturing.ProductionOrder'",
            ("@correlation", returnMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'inventory.movement.recorded.v1' "
            + "AND EntityType = N'Inventory.StockMovement'",
            ("@correlation", returnMetadata.CorrelationId)));
        // URT-S20: the output's lineage edges add their own audit event in the same transaction; URT-S21: so does the
        // output label's own code.
        Assert.Equal(7, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'manufacturing.output.label-code.recorded.v1' "
            + "AND EntityType = N'Manufacturing.ProductionOrder'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'manufacturing.output.lineage.recorded.v1' "
            + "AND EntityType = N'Manufacturing.ProductionOrder'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'inventory.label-transformation.recorded.v1' "
            + "AND EntityType = N'Inventory.LabelTransformation'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'manufacturing.output.declared.v1' "
            + "AND EntityType = N'Manufacturing.ProductionOrder'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'inventory.lot.registered.v1' "
            + "AND EntityType = N'Inventory.MaterialLot'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'inventory.label.registered.v1' "
            + "AND EntityType = N'Inventory.MaterialLabel'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation "
            + "AND EventType = N'inventory.movement.recorded.v1' "
            + "AND EntityType = N'Inventory.StockMovement'",
            ("@correlation", outputMetadata.CorrelationId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId IN (@returnReplay, @outputReplay)",
            ("@returnReplay", returnReplayMetadata.CorrelationId),
            ("@outputReplay", outputReplayMetadata.CorrelationId)));
        }
        catch
        {
            output.WriteLine("CI_SAFE_DIAGNOSTIC:" + diagnosticPhase);
            throw;
        }
    }

    [SqlServerFact]
    public async Task Manufacturing_return_rolls_back_both_owners_when_inventory_stage_fails()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-RETURN-ROLLBACK", 50m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission(),
            (stage, _) => stage == ManufacturingInventoryReturnOutputStage.ReturnInventoryStaged
                ? Task.FromException(new SyntheticReturnOutputFailure())
                : Task.CompletedTask);
        var command = ReturnCommand(seed, 10m);
        var metadata = ManufacturingHostMetadata(run, "return-stage-failure");

        await Assert.ThrowsAsync<SyntheticReturnOutputFailure>(() => scope.Host.ReturnAsync(command, metadata));

        await AssertNoReturnEffectAsync(run, seed, command, metadata.CorrelationId);
    }

    [SqlServerFact]
    public async Task Outputs_entered_together_get_consecutive_label_codes_and_refuse_a_half_recorded_list()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-OUTPUT-BATCH", 100m);
        await using var scope = ReturnOutputHostScope.Create(run, new ManufacturingHostAuthority(GrantedManufacturingScope()),
            new ManufacturingOutputAdmission(), labelCodePolicy: new BatchLabelCodes());
        IManufacturingInventoryReturnOutputPortV1 port = scope.Host;
        ManufacturingInventoryOutputPortCommandV1[] rows = [Row(0, 60m), Row(1, 30m), Row(2, 10m)];

        Assert.False(await port.DeclareOutputsAsync(rows, ManufacturingHostMetadata(run, "output-batch"), CancellationToken.None));
        Assert.True(await port.DeclareOutputsAsync(rows, ManufacturingHostMetadata(run, "output-batch-again"), CancellationToken.None));
        var codes = new List<string?>();
        foreach (var row in rows)
            codes.Add(await run.ScalarAsync<string>("SELECT Code FROM inventory.Labels WHERE Id = @id", ("@id", row.LabelId)));
        Assert.Equal(["SYN-1", "SYN-2", "SYN-3"], codes);

        // Two of these are already recorded, the third is not: the list is not completed behind the user's back.
        var half = await Assert.ThrowsAsync<ManufacturingInventoryOutputRowRefusedException>(() => port.DeclareOutputsAsync(
            [rows[0], rows[1], Row(3, 1m)], ManufacturingHostMetadata(run, "output-batch-half"), CancellationToken.None));
        Assert.Equal((2, ManufacturingStoreCodes.FactIdConflict), (half.Index, Assert.IsType<ManufacturingStoreException>(half.Refusal).Code));
        Assert.Equal((3, 3), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Facts WHERE OrderId = @id AND Kind = 3", ("@id", seed.OrderId)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.OutputLabelCodes WHERE OrderId = @id", ("@id", seed.OrderId))));

        ManufacturingInventoryOutputPortCommandV1 Row(int index, decimal kg) => new(seed.OrderId, seed.OrderVersion + index, Guid.NewGuid(),
            seed.ParentLabelId, seed.ParentLabelVersion, OutputClass.GoodProduct, InventoryHostProduct, "1", Guid.NewGuid(), Guid.NewGuid(), null,
            null, null, [], seed.OwnerKind.ToString(), seed.OwnerId, seed.CustodianKind.ToString(), seed.CustodianId, seed.LocationId, "Free",
            Guid.NewGuid(), new Kilograms(kg), seed.OccurredAtUtc.AddMinutes(2));
    }

    private sealed class BatchLabelCodes : IManufacturingOutputLabelCodePolicyReadPortV1
    {
        public Task<ManufacturingOutputLabelCodePolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult(new ManufacturingOutputLabelCodePolicyV1("SYN-{n}"));
    }

    [SqlServerFact]
    public async Task An_output_takes_its_account_class_from_the_product_card_unless_somebody_chose_one()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-OUTPUT-CLASS", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());

        var fromCard = await DeclareAsync(new(true, false), OutputClass.GoodProduct, null);
        Assert.Equal(("FinishedProduced", "ProductCard"), await ClassAsync(fromCard));
        // Slit coil: may be sold or go on to the profile line. The card cannot say, the person can.
        Assert.Null(await ClassAsync(await DeclareAsync(new(true, true), OutputClass.GoodProduct, null)));
        Assert.Equal(("SemiFinished", "Recorder"), await ClassAsync(await DeclareAsync(new(true, true), OutputClass.GoodProduct, "SemiFinished")));
        Assert.Equal(("SemiFinished", "ProductCard"), await ClassAsync(await DeclareAsync(new(false, true), OutputClass.SecondQuality, null)));
        Assert.Null(await ClassAsync(await DeclareAsync(new(null, true), OutputClass.GoodProduct, null)));
        Assert.Null(await ClassAsync(await DeclareAsync(null, OutputClass.GoodProduct, null)));
        Assert.Null(await ClassAsync(await DeclareAsync(new(true, false), OutputClass.Scrap, null)));

        // The same coil made for a sales order is finished, unless it is another product, not good enough for it or somebody says otherwise.
        Assert.Equal(1, await LinkAsync(Guid.NewGuid()));
        Assert.Null(await ClassAsync(await DeclareAsync(new(true, true), OutputClass.GoodProduct, null)));
        await LinkAsync(InventoryHostProduct);
        Assert.Equal(("FinishedProduced", "ProductCard"), await ClassAsync(await DeclareAsync(new(true, true), OutputClass.GoodProduct, null)));
        Assert.Equal(("SemiFinished", "Recorder"), await ClassAsync(await DeclareAsync(new(true, true), OutputClass.GoodProduct, "SemiFinished")));
        Assert.Null(await ClassAsync(await DeclareAsync(new(true, true), OutputClass.SecondQuality, null)));
        Assert.Null(await ClassAsync(await DeclareAsync(new(true, null), OutputClass.GoodProduct, null)));

        Task<int> LinkAsync(Guid product) => run.ScalarAsync<int>(FormattableString.Invariant($"""
            UPDATE plans SET SalesOrderId = NEWID(), SalesOrderLineId = NEWID(), SalesCustomerPartyId = NEWID(), SalesCustomerAccountId = NEWID(),
                SalesProductId = '{product}', SalesOrderLineRevision = 1, SalesOrderLinkedBy = 'SENTETIK', SalesOrderLinkedAtUtc = SYSDATETIMEOFFSET(),
                SalesOrderLinkRevision = SalesOrderLinkRevision + 1
            FROM manufacturing.Plans plans JOIN manufacturing.Orders orders ON orders.PlanId = plans.Id WHERE orders.Id = '{seed.OrderId}';
            SELECT @@ROWCOUNT
            """));

        async Task<ManufacturingInventoryOutputCommand> DeclareAsync(ProductionOutputCardMarksV1? marks, OutputClass outputClass, string? chosen)
        {
            await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission(), cardMarks: new CardMarks(marks));
            var command = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 5m) with { OutputClass = outputClass, AccountClass = chosen };
            var result = await scope.Host.DeclareOutputAsync(command, ManufacturingHostMetadata(run, "output-class"));
            seed = seed with { OrderVersion = result.OrderVersion, ParentLabelVersion = result.ParentLabelVersion };
            return command;
        }

        async Task<(string, string)?> ClassAsync(ManufacturingInventoryOutputCommand command)
        {
            var stored = await run.ScalarAsync<string>("SELECT ISNULL((SELECT CONCAT(AccountClass, '|', Basis) FROM inventory.OutputAccountClasses WHERE LabelId = @label), '')",
                ("@label", command.LabelId));
            return stored.Split('|') is [var accountClass, var basis] ? (accountClass, basis) : null;
        }
    }

    private sealed class CardMarks(ProductionOutputCardMarksV1? marks) : IProductionOutputCardMarksV1
    {
        public Task<ProductionOutputCardMarksV1?> ReadAsync(Guid productId, CancellationToken cancellationToken)
        {
            Assert.Equal(InventoryHostProduct, productId);
            return Task.FromResult(marks);
        }
    }

    [SqlServerFact]
    public async Task Manufacturing_output_rolls_back_both_owners_when_fresh_admission_is_revoked()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-OUTPUT-ROLLBACK", 50m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        var admission = new ManufacturingOutputAdmission(true, false);
        await using var scope = ReturnOutputHostScope.Create(run, authority, admission);
        var command = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 40m);
        var metadata = ManufacturingHostMetadata(run, "output-admission-revoked");

        await Assert.ThrowsAsync<SyntheticOutputAdmissionFailure>(() =>
            scope.Host.DeclareOutputAsync(command, metadata));

        Assert.Equal(2, admission.Calls);
        await AssertNoOutputEffectAsync(run, seed, command, metadata.CorrelationId);
    }

    [SqlServerFact]
    public async Task Manufacturing_return_refuses_a_legacy_fact_without_backfilling_inventory()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-RETURN-LEGACY", 50m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission());
        var command = ReturnCommand(seed, 10m);
        Assert.Equal(ManufacturingWriteOutcome.Recorded, await scope.Store.ReturnUnusedInputAsync(
            command.OrderId, command.ExpectedOrderVersion, command.ReturnId, command.ParentLabelId,
            command.Quantity, command.OccurredAtUtc, ManufacturingHostMetadata(run, "legacy-return-fact")));

        var error = await Assert.ThrowsAsync<ManufacturingInventoryReturnOutputHostException>(() =>
            scope.Host.ReturnAsync(command, ManufacturingHostMetadata(run, "legacy-return-retry")));

        Assert.Equal(ManufacturingInventoryReturnOutputHostCodes.IncompleteRealization, error.Code);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.ReturnId)));
        Assert.Equal(3L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.ReturnId)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", seed.ParentLabelId)));
    }

    [SqlServerFact]
    public async Task Manufacturing_output_refuses_an_inventory_orphan_without_backfilling_the_fact()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-OUTPUT-ORPHAN", 50m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        var admission = new ManufacturingOutputAdmission();
        await using var scope = ReturnOutputHostScope.Create(run, authority, admission);
        var command = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 40m);
        var metadata = ManufacturingHostMetadata(run, "output-inventory-orphan");
        var orphan = await CommitOutputOrphanAsync(run, command, metadata);
        Assert.False(orphan.IsReplay);
        var auditCount = await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", metadata.CorrelationId));

        var error = await Assert.ThrowsAsync<ManufacturingInventoryReturnOutputHostException>(() =>
            scope.Host.DeclareOutputAsync(command, metadata));

        Assert.Equal(ManufacturingInventoryReturnOutputHostCodes.IncompleteRealization, error.Code);
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.OutputId)));
        Assert.Equal(2L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.OutputId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Labels WHERE Id = @id", ("@id", command.LabelId)));
        Assert.Equal(40m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", command.LabelId)));
        Assert.Equal(auditCount, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", metadata.CorrelationId)));
    }

    private static async Task<ReturnOutputSeed> PrepareIssuedOrderAsync(Run run, string code, decimal quantity)
        => await PrepareIssuedOrderAsync(run, code, quantity,
            StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA, commercialContext: null);

    private static async Task<ReturnOutputSeed> PrepareIssuedOrderAsync(
        Run run,
        string code,
        decimal quantity,
        StockPartyKind ownerKind,
        Guid ownerId,
        StockPartyKind custodianKind,
        Guid custodianId,
        PlanCommercialContextSnapshotV1? commercialContext = null,
        SlittingSpec? slitting = null)
    {
        var parent = await SeedManufacturingParentAsync(run, code, quantity,
            ownerKind, ownerId, custodianKind, custodianId);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var issueScope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var issue = await SeedManufacturingOrderAsync(
            run, issueScope.Store, parent.Label.Id, expectedLabelVersion: 2, quantity: quantity,
            commercialContext: commercialContext, slitting: slitting);
        var issued = await issueScope.Host.IssueAsync(issue, ManufacturingHostMetadata(run, "prepare-issued-order"));
        return new ReturnOutputSeed(
            issue.OrderId, issue.ParentLabelId, issued.OrderVersion, issued.ParentLabelVersion,
            Enum.Parse<StockPartyKind>(issued.ParentPosition.OwnerKind, ignoreCase: false),
            issued.ParentPosition.OwnerId,
            Enum.Parse<StockPartyKind>(issued.ParentPosition.CustodianKind, ignoreCase: false),
            issued.ParentPosition.CustodianId,
            issued.ParentPosition.LocationId,
            issue.OccurredAtUtc);
    }

    private static ManufacturingInventoryInputReturnCommand ReturnCommand(ReturnOutputSeed seed, decimal quantity) =>
        new(seed.OrderId, seed.OrderVersion, Guid.NewGuid(), seed.ParentLabelId, seed.ParentLabelVersion,
            Guid.NewGuid(), new Kilograms(quantity), seed.OccurredAtUtc.AddMinutes(1));

    private static ManufacturingInventoryOutputCommand OutputCommand(
        ReturnOutputSeed seed, long orderVersion, long parentLabelVersion, decimal quantity) => new(
        seed.OrderId,
        orderVersion,
        Guid.NewGuid(),
        seed.ParentLabelId,
        parentLabelVersion,
        OutputClass.GoodProduct,
        InventoryHostProduct,
        "1",
        Guid.NewGuid(),
        Guid.NewGuid(),
        $"SYN-MFG-OUTPUT-{Guid.NewGuid():N}",
        "SYN-HEAT",
        "SYN-COIL",
        [],
        seed.OwnerKind,
        seed.OwnerId,
        seed.CustodianKind,
        seed.CustodianId,
        seed.LocationId,
        BlockState.Free,
        Guid.NewGuid(),
        new Kilograms(quantity),
        seed.OccurredAtUtc.AddMinutes(2));

    private static async Task<InventoryManufacturingOutputResultV2> CommitOutputOrphanAsync(
        Run run, ManufacturingInventoryOutputCommand command, ManufacturingCommandMetadata metadata)
    {
        // The orphan is staged exactly as the host stages it (URT-S16: the V2 request with the remnant
        // classification resolved by the fixed mapping), so only the missing Manufacturing fact differs.
        Assert.True(ManufacturingOutputClassMappingV1.TryMap(command.OutputClass, command.RemnantClassification,
            out var label));
        var request = new InventoryManufacturingOutputRequestV2(
            CompanyA,
            command.OrderId,
            command.OutputId,
            checked(command.ExpectedOrderVersion + 1).ToString(CultureInfo.InvariantCulture),
            command.ParentLabelId,
            command.ExpectedParentLabelVersion.ToString(CultureInfo.InvariantCulture),
            label.InventoryOutputClass,
            command.ProductId,
            command.ExpectedProductVersion,
            command.LotId,
            command.LabelId,
            command.LabelCode ?? throw new InvalidOperationException("The orphan output carries an entered label code."),
            command.HeatNumber,
            command.CoilNumber,
            command.RequiredDocuments,
            command.OwnerKind,
            command.OwnerId,
            command.CustodianKind,
            command.CustodianId,
            command.LocationId,
            command.InitialBlock,
            command.MovementId,
            command.Quantity.Value.ToString("0.###", CultureInfo.InvariantCulture),
            command.OccurredAtUtc,
            label.ProductionStatus is null ? null : (InventoryLabelClassificationV1?)label.Classification);
        var inventoryMetadata = new InventoryCommandMetadata(
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            metadata.CorrelationId,
            metadata.CausationId,
            $"mfg-output:{CompanyA:N}:{command.OrderId:N}:{command.OutputId:N}",
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent);
        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var participant = await InventoryManufacturingRealizationParticipant.EnlistAsync(
            connection, transaction, CompanyA, ManufacturingSettings(run));
        var result = await participant.StageOutputAsync(request, inventoryMetadata);
        await transaction.CommitAsync();
        return result;
    }

    private static async Task AssertNoReturnEffectAsync(
        Run run, ReturnOutputSeed seed, ManufacturingInventoryInputReturnCommand command, string correlationId)
    {
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.ReturnId)));
        Assert.Equal(seed.OrderVersion, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.ReturnId)));
        Assert.Equal(0m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @id AND Block = 1",
            ("@id", seed.ParentLabelId)));
        Assert.Equal(seed.ParentLabelVersion, await run.ScalarAsync<long>(
            "SELECT Version FROM inventory.Labels WHERE Id = @id", ("@id", seed.ParentLabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", correlationId)));
    }

    private static async Task AssertNoOutputEffectAsync(
        Run run, ReturnOutputSeed seed, ManufacturingInventoryOutputCommand command, string correlationId)
    {
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.OutputId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.OutputLineageEdges WHERE OutputId = @id OR OutputLabelId = @label",
            ("@id", command.OutputId), ("@label", command.LabelId)));
        Assert.Equal(seed.OrderVersion, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.OutputId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Labels WHERE Id = @id", ("@id", command.LabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Lots WHERE Id = @id", ("@id", command.LotId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", correlationId)));
    }

    private sealed class ReturnOutputHostScope(
        ManufacturingDbContext context,
        ManufacturingStore store,
        ManufacturingInventoryReturnOutputHost host) : IAsyncDisposable
    {
        public ManufacturingStore Store => store;
        public ManufacturingInventoryReturnOutputHost Host => host;

        public static ReturnOutputHostScope Create(
            Run run,
            IErpAuthorityRevalidationService authority,
            IManufacturingInventoryOutputAdmission admission,
            Func<ManufacturingInventoryReturnOutputStage, CancellationToken, Task>? observer = null,
            IManufacturingOutputLabelCodePolicyReadPortV1? labelCodePolicy = null,
            IInventoryLabelDispositionReadPortV1? labelDispositions = null,
            IProductionOutputCardMarksV1? cardMarks = null)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            var audit = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<ManufacturingDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ManufacturingDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
                .Options;
            var context = new ManufacturingDbContext(options, company);
            var store = new ManufacturingStore(context, company, audit, TimeProvider.System);
            var host = new ManufacturingInventoryReturnOutputHost(
                context, store, company, authority, ManufacturingSettings(run), admission, observer, labelCodePolicy, labelDispositions: labelDispositions, cardMarks: cardMarks);
            return new ReturnOutputHostScope(context, store, host);
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }

    private sealed class ManufacturingOutputAdmission(params bool[] decisions)
        : IManufacturingInventoryOutputAdmission
    {
        private int calls;
        public int Calls => calls;

        public Task ValidateAsync(
            Guid companyId, ManufacturingInventoryOutputCommand command, CancellationToken cancellationToken)
        {
            Assert.Equal(CompanyA, companyId);
            Assert.NotEqual(Guid.Empty, command.ProductId);
            cancellationToken.ThrowIfCancellationRequested();
            var index = Math.Min(Interlocked.Increment(ref calls) - 1, decisions.Length - 1);
            if (decisions.Length > 0 && !decisions[index])
            {
                throw new SyntheticOutputAdmissionFailure();
            }

            return Task.CompletedTask;
        }
    }

    private sealed record ReturnOutputSeed(
        Guid OrderId,
        Guid ParentLabelId,
        long OrderVersion,
        long ParentLabelVersion,
        StockPartyKind OwnerKind,
        Guid OwnerId,
        StockPartyKind CustodianKind,
        Guid CustodianId,
        Guid LocationId,
        DateTimeOffset OccurredAtUtc);

    private sealed class ManufacturingOutputProducts : IProductStockEligibilityV1
    {
        public Task<ProductStockEligibilityV1> EvaluateAsync(
            ProductStockSelectionV1 selection,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new ProductStockEligibilityV1(
                new ProductStockSnapshotV1(
                    selection.ProductId,
                    selection.ExpectedProductVersion,
                    "SYN-MFG-OUTPUT",
                    "Sentetik üretim çıktısı",
                    new ProductSalesUnitProfileV1(
                        CompanyA,
                        Guid.Parse("77000000-0000-0000-0000-000000000001"),
                        Guid.Parse("77000000-0000-0000-0000-000000000002"),
                        "1"),
                    selection.EffectiveOn),
                []));
        }
    }

    private sealed class ManufacturingOutputLocations(Guid expectedLocationId)
        : IOrganizationLocationStatusReaderV1
    {
        public Task<OrganizationLocationStatusV1?> ReadAsync(
            Guid companyId,
            Guid locationId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<OrganizationLocationStatusV1?>(
                companyId == CompanyA && locationId == expectedLocationId
                    ? new OrganizationLocationStatusV1(locationId, true, false)
                    : null);
        }
    }

    private sealed class SyntheticReturnOutputFailure : Exception;
    private sealed class SyntheticOutputAdmissionFailure : Exception;
}
