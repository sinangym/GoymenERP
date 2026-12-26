using System.Data.Common;
using System.Globalization;
using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain;
using GoymenERP.Modules.Inventory.Domain.Labels;
using GoymenERP.Modules.Inventory.Domain.Lots;
using GoymenERP.Modules.Inventory.Domain.Movements;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Plans;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InventoryKilograms = GoymenERP.Modules.Inventory.Domain.Quantities.Kilograms;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    private static readonly Guid InventoryHostProduct =
        Guid.Parse("9b000000-0000-4000-8000-000000000451");
    private const string InventoryHostProductVersion = "synthetic-manufacturing-host-v1";
    private static readonly Guid InventoryHostLotA =
        Guid.Parse("9b000000-0000-4000-8000-000000000452");
    private static readonly Guid InventoryHostLotB =
        Guid.Parse("9b000000-0000-4000-8000-000000000453");

    [SqlServerFact]
    public async Task Manufacturing_input_issue_commits_one_fact_one_physical_effect_and_replays_across_transport_keys()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var parent = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-COMMIT", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id, expectedLabelVersion: 2,
            quantity: 25m);
        var firstMetadata = ManufacturingHostMetadata(run, "commit-first");

        var recorded = await scope.Host.IssueAsync(command, firstMetadata);
        Assert.Equal(ManufacturingWriteOutcome.Recorded, await scope.Store.RecordWorkInProgressAsync(
            command.OrderId, recorded.OrderVersion, Guid.NewGuid(), command.ParentLabelId,
            new Kilograms(5m), command.OccurredAtUtc.AddMinutes(1),
            ManufacturingHostMetadata(run, "advance-order")));
        var sameKeyMetadata = firstMetadata with { CorrelationId = $"mfg-host-same-key-{Guid.NewGuid():N}" };
        var differentKeyMetadata = ManufacturingHostMetadata(run, "commit-different-key");
        var sameKeyReplay = await scope.Host.IssueAsync(command, sameKeyMetadata);
        var differentKeyReplay = await scope.Host.IssueAsync(command, differentKeyMetadata);

        Assert.False(recorded.IsReplay);
        Assert.True(sameKeyReplay.IsReplay);
        Assert.True(differentKeyReplay.IsReplay);
        Assert.Equal(2, recorded.OrderVersion);
        Assert.Equal(recorded.OrderVersion, sameKeyReplay.OrderVersion);
        Assert.Equal(recorded.OrderVersion, differentKeyReplay.OrderVersion);
        Assert.Equal(3, recorded.ParentLabelVersion);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.IssueId)));
        Assert.Equal(3L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", command.OrderId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(75m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @label AND Block = 1",
            ("@label", command.ParentLabelId)));
        Assert.Equal(3L, await run.ScalarAsync<long>(
            "SELECT Version FROM inventory.Labels WHERE Id = @label", ("@label", command.ParentLabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.IssueId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", firstMetadata.CorrelationId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId IN (@sameKey, @differentKey)",
            ("@sameKey", sameKeyMetadata.CorrelationId),
            ("@differentKey", differentKeyMetadata.CorrelationId)));

        // A fact written before this host existed must not be silently completed later. The
        // participant reaches its staged callback, the host rejects the incomplete pair, and the
        // attempted Inventory movement rolls back while the old Manufacturing fact remains.
        var legacy = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id, 3, 5m);
        var legacyMetadata = ManufacturingHostMetadata(run, "legacy-fact");
        Assert.Equal(ManufacturingWriteOutcome.Recorded, await scope.Store.IssueInputAsync(
            legacy.OrderId, legacy.ExpectedOrderVersion, legacy.IssueId, legacy.ParentLabelId,
            legacy.Quantity, legacy.OccurredAtUtc, legacyMetadata));
        var legacyError = await Assert.ThrowsAsync<ManufacturingInventoryInputIssueHostException>(() =>
            scope.Host.IssueAsync(legacy, ManufacturingHostMetadata(run, "legacy-retry")));
        Assert.Equal(ManufacturingInventoryInputIssueHostCodes.IncompleteRealization, legacyError.Code);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", legacy.IssueId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", legacy.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", legacy.IssueId)));
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_uses_the_orders_exact_customer_context_and_replays_one_effect()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var account = Guid.NewGuid();
        var commercial = new PlanCommercialContextSnapshotV1(
            customer, account, " party-v1 ", "account-v1/α");
        var parent = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-CUSTOMER", 100m,
            StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id,
            expectedLabelVersion: 2, quantity: 25m, commercialContext: commercial);
        var metadata = ManufacturingHostMetadata(run, "customer-issue");

        var recorded = await scope.Host.IssueAsync(command, metadata);
        var replayMetadata = ManufacturingHostMetadata(run, "customer-issue-replay");
        var replay = await scope.Host.IssueAsync(command, replayMetadata);

        Assert.False(recorded.IsReplay);
        Assert.True(replay.IsReplay);
        Assert.Equal((StockPartyKind.Counterparty.ToString(), customer, StockPartyKind.Company.ToString(), CompanyA),
            (recorded.ParentPosition.OwnerKind, recorded.ParentPosition.OwnerId,
                recorded.ParentPosition.CustodianKind, recorded.ParentPosition.CustodianId));
        Assert.Equal(recorded.ParentPosition, replay.ParentPosition);
        Assert.Equal(customer, await run.ScalarAsync<Guid>(
            "SELECT CommercialPartyId FROM manufacturing.OrderInputs "
            + "WHERE OrderId = @order AND ParentRollId = @label",
            ("@order", command.OrderId), ("@label", command.ParentLabelId)));
        Assert.Equal(account, await run.ScalarAsync<Guid>(
            "SELECT CommercialCompanyPartyAccountId FROM manufacturing.OrderInputs "
            + "WHERE OrderId = @order AND ParentRollId = @label",
            ("@order", command.OrderId), ("@label", command.ParentLabelId)));
        Assert.Equal(" party-v1 ", await run.ScalarAsync<string>(
            "SELECT CommercialPartyVersion FROM manufacturing.OrderInputs "
            + "WHERE OrderId = @order AND ParentRollId = @label",
            ("@order", command.OrderId), ("@label", command.ParentLabelId)));
        Assert.Equal("account-v1/α", await run.ScalarAsync<string>(
            "SELECT CommercialAccountVersion FROM manufacturing.OrderInputs "
            + "WHERE OrderId = @order AND ParentRollId = @label",
            ("@order", command.OrderId), ("@label", command.ParentLabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.IssueId)));
        Assert.Equal(2L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", command.OrderId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.MovementLines WHERE MovementId = @movement "
            + "AND OwnerKind = @ownerKind AND OwnerId = @ownerId "
            + "AND CustodianKind = @custodianKind AND CustodianId = @custodianId",
            ("@movement", command.MovementId), ("@ownerKind", (int)StockPartyKind.Counterparty),
            ("@ownerId", customer), ("@custodianKind", (int)StockPartyKind.Company),
            ("@custodianId", CompanyA)));
        Assert.Equal(75m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @label AND Block = 1",
            ("@label", command.ParentLabelId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.IssueId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", metadata.CorrelationId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", replayMetadata.CorrelationId)));
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_refuses_missing_or_mismatched_customer_context_without_any_effect()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var account = Guid.NewGuid();
        var matching = new PlanCommercialContextSnapshotV1(customer, account, "party-v1", "account-v1");
        var foreign = new PlanCommercialContextSnapshotV1(Guid.NewGuid(), account, "party-v1", "account-v1");
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var port = (IManufacturingInventoryInputIssuePortV1)scope.Host;

        var cases = new (string Code, StockPartyKind OwnerKind, Guid OwnerId, StockPartyKind CustodianKind,
            Guid CustodianId, PlanCommercialContextSnapshotV1? CommercialContext)[]
        {
            ("NO-SNAPSHOT", StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA, null),
            ("FOREIGN-SNAPSHOT", StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA, foreign),
            ("THIRD-PARTY-CUSTODY", StockPartyKind.Counterparty, customer,
                StockPartyKind.Counterparty, customer, matching),
            // ASSUMPTION-LOJD32-1: our own roll in an outside store comes back on a transfer first.
            ("OWN-GOODS-OUTSIDE", StockPartyKind.Company, CompanyA, StockPartyKind.Counterparty, customer, null),
            ("COMMERCIAL-CONTEXT-COMPANY-OWNER", StockPartyKind.Company, CompanyA,
                StockPartyKind.Company, CompanyA, matching),
        };

        foreach (var (code, ownerKind, ownerId, custodianKind, custodianId, commercial) in cases)
        {
            var parent = await SeedManufacturingParentAsync(run, code, 100m,
                ownerKind, ownerId, custodianKind, custodianId);
            var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id,
                expectedLabelVersion: 2, quantity: 25m, commercialContext: commercial);
            var portCommand = new ManufacturingInventoryInputIssuePortCommandV1(
                command.OrderId,
                command.ExpectedOrderVersion,
                command.IssueId,
                command.ParentLabelId,
                command.MovementId,
                command.Quantity,
                command.OccurredAtUtc);
            var metadata = ManufacturingHostMetadata(run, $"refused-{code}");

            var refused = await Assert.ThrowsAsync<ManufacturingInventoryRealizationPortException>(() =>
                port.IssueAsync(portCommand, metadata, CancellationToken.None));
            Assert.Equal(
                (ManufacturingApiStatus.Conflict, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict),
                (refused.Status, refused.Code));

            // The same attempt again is refused again: the rollback left no command record to replay.
            var retried = await Assert.ThrowsAsync<ManufacturingInventoryInputIssueHostException>(() =>
                scope.Host.IssueAsync(command, metadata));
            Assert.Equal(ManufacturingCustomerOwnedInputGuardV1.RefusalCode, retried.Code);

            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.IssueId)));
            Assert.Equal(1L, await run.ScalarAsync<long>(
                "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", command.OrderId)));
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.IssueId)));
            Assert.Equal(2L, await run.ScalarAsync<long>(
                "SELECT Version FROM inventory.Labels WHERE Id = @label", ("@label", command.ParentLabelId)));
            Assert.Equal(100m, await run.ScalarAsync<decimal>(
                "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @label",
                ("@label", command.ParentLabelId)));
            Assert.Equal(0, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
                ("@correlation", metadata.CorrelationId)));
        }
    }

    /// <summary>URT-D126: 5.200 kg went out and 3.000 came back. The order takes 3.000 at most; the 2.200 stay outside and visible.</summary>
    [SqlServerFact]
    public async Task An_order_of_our_own_consumes_only_what_came_back_and_nothing_that_lies_outside()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var places = new ManufacturingHostPlaces(run);
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, new ManufacturingHostAuthority(GrantedManufacturingScope()),
            places: places, refusals: new ManufacturingHostRefusals(run));
        var subcontractor = Guid.NewGuid();
        var back = await SeedManufacturingParentAsync(run, "SYN-D126-BACK", 3000m);
        var outside = await SeedManufacturingParentAsync(run, "SYN-D126-OUT", 2200m, StockPartyKind.Company, CompanyA,
            StockPartyKind.Counterparty, subcontractor);

        var whole = await SeedManufacturingOrderAsync(run, scope.Store, back.Label.Id, 2, 5200m);
        var tooMuch = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.IssueAsync(whole, ManufacturingHostMetadata(run, "whole")));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.PhysicalStockInsufficient), (tooMuch.Status, tooMuch.Code));
        var rest = await SeedManufacturingOrderAsync(run, scope.Store, outside.Label.Id, 2, 2200m);
        Assert.Equal(ManufacturingCustomerOwnedInputGuardV1.RefusalCode, (await Assert.ThrowsAsync<ManufacturingInventoryInputIssueHostException>(() =>
            scope.Host.IssueAsync(rest, ManufacturingHostMetadata(run, "rest")))).Code);

        // A warehouse of others keeps the goods whatever its kind, even when they were entered there as held by ourselves.
        var command = await SeedManufacturingOrderAsync(run, scope.Store, back.Label.Id, 2, 3000m);
        foreach (var kind in new[] { "'Subcontractor'", "'Storage'", "NULL" })
        {
            await MovePlaceAsync($"UPDATE organization.Locations SET IsExternal = 1, ExternalKind = {kind} WHERE Id = @id");
            Assert.Equal(ManufacturingCustomerOwnedInputGuardV1.RefusalCode, (await Assert.ThrowsAsync<ManufacturingInventoryInputIssueHostException>(() =>
                scope.Host.IssueAsync(command, ManufacturingHostMetadata(run, "external")))).Code);
        }

        await MovePlaceAsync("UPDATE organization.Locations SET IsExternal = 0, ExternalKind = NULL WHERE Id = @id");
        places.Broken = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.IssueAsync(command, ManufacturingHostMetadata(run, "unreadable")))).Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM manufacturing.Facts"));

        places.Broken = false;
        var metadata = ManufacturingHostMetadata(run, "back");
        Assert.False((await scope.Host.IssueAsync(command, metadata)).IsReplay);
        Assert.Equal((0m, 2200m), (await HeldAsync(back), await HeldAsync(outside)));
        places.Broken = true;
        Assert.True((await scope.Host.IssueAsync(command, metadata)).IsReplay);

        async Task MovePlaceAsync(string sql)
        {
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var update = new SqlCommand(sql, connection);
            update.Parameters.AddWithValue("@id", back.LocationId);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }

        Task<decimal> HeldAsync(ManufacturingParentSeed seed) => run.ScalarAsync<decimal>(
            "SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LabelId = @label", ("@label", seed.Label.Id));
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_refuses_inventory_orphan_without_backfilling_manufacturing()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var parent = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-INVENTORY-ORPHAN", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id, 2, 25m);
        var metadata = ManufacturingHostMetadata(run, "inventory-orphan");

        var orphan = await CommitInventoryOrphanAsync(run, command, metadata, expectedLabelVersion: 2);
        Assert.False(orphan.IsReplay);
        var auditCount = await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", metadata.CorrelationId));

        var error = await Assert.ThrowsAsync<ManufacturingInventoryInputIssueHostException>(() =>
            scope.Host.IssueAsync(command, metadata));

        Assert.Equal(ManufacturingInventoryInputIssueHostCodes.IncompleteRealization, error.Code);
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.IssueId)));
        Assert.Equal(1L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", command.OrderId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.IssueId)));
        Assert.Equal(75m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @label AND Block = 1",
            ("@label", command.ParentLabelId)));
        Assert.Equal(3L, await run.ScalarAsync<long>(
            "SELECT Version FROM inventory.Labels WHERE Id = @label", ("@label", command.ParentLabelId)));
        Assert.Equal(auditCount, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", metadata.CorrelationId)));
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_rolls_back_both_owners_when_inventory_stage_fails()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var parent = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-STAGE-ROLLBACK", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority,
            (stage, _) => stage == ManufacturingInventoryIssueStage.InventoryStaged
                ? Task.FromException(new SyntheticManufacturingHostFailure())
                : Task.CompletedTask);
        var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id, 2, 25m);
        var metadata = ManufacturingHostMetadata(run, "inventory-stage-failure");

        await Assert.ThrowsAsync<SyntheticManufacturingHostFailure>(() => scope.Host.IssueAsync(command, metadata));

        await AssertNoManufacturingInventoryIssueEffectAsync(run, command, metadata.CorrelationId, 100m, 2L);
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_rolls_back_both_owners_when_final_authority_is_revoked()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var parent = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-AUTH-ROLLBACK", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope(), PermissionScope.Denied);
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var command = await SeedManufacturingOrderAsync(run, scope.Store, parent.Label.Id, 2, 25m);
        var metadata = ManufacturingHostMetadata(run, "authority-revoked");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => scope.Host.IssueAsync(command, metadata));

        Assert.Equal(2, authority.Calls);
        await AssertNoManufacturingInventoryIssueEffectAsync(run, command, metadata.CorrelationId, 100m, 2L);
    }

    [SqlServerFact]
    public async Task Manufacturing_input_issue_refuses_stale_and_foreign_parent_references_without_partial_fact()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var stale = await SeedManufacturingParentAsync(run, "SYN-MFG-HOST-STALE", 100m);
        var authority = new ManufacturingHostAuthority(GrantedManufacturingScope());
        await using var scope = ManufacturingHostScope.Create(run, CompanyA, authority);
        var staleCommand = await SeedManufacturingOrderAsync(run, scope.Store, stale.Label.Id, 2, 10m);
        await using (var inventory = InventoryHostStore(run, CompanyA))
        {
            await inventory.Movements.RecordMovementAsync(
                InventoryHostMovement(CompanyA, StockMovementKind.Issue,
                    new StockSourceReference("synthetic.manufacturing-host-stale", Guid.NewGuid()),
                    InventoryHostOut(InventoryHostPosition(
                        CompanyA, stale.LocationId, stale.Label, BlockState.Free), 1m)),
                InventoryHostMetadata(run) with
                {
                    CorrelationId = $"mfg-host-stale-prerequisite-{Guid.NewGuid():N}",
                });
        }

        var staleError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.IssueAsync(staleCommand, ManufacturingHostMetadata(run, "stale-parent")));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.LabelVersionConflict),
            (staleError.Status, staleError.Code));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", staleCommand.IssueId)));
        Assert.Equal(1L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", staleCommand.OrderId)));
        Assert.Equal(99m, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @label AND Block = 1",
            ("@label", stale.Label.Id)));

        var foreign = await SeedManufacturingForeignLabelAsync(run, "SYN-MFG-HOST-FOREIGN");
        var foreignCommand = await SeedManufacturingOrderAsync(run, scope.Store, foreign.Id, 2, 10m);
        var foreignError = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
            scope.Host.IssueAsync(foreignCommand, ManufacturingHostMetadata(run, "foreign-parent")));
        Assert.Equal((404, InventoryManufacturingRealizationCodesV1.InvalidReference),
            (foreignError.Status, foreignError.Code));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", foreignCommand.IssueId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", foreignCommand.MovementId)));
    }

    private static async Task<ManufacturingInventoryInputIssueCommand> SeedManufacturingOrderAsync(
        Run run,
        ManufacturingStore store,
        Guid parentLabelId,
        long expectedLabelVersion,
        decimal quantity,
        PlanCommercialContextSnapshotV1? commercialContext = null,
        SlittingSpec? slitting = null)
    {
        var workCenterId = slitting is not null ? await run.WorkCenterOfKindAsync(CompanyA, "Slitting") : await run.ScalarAsync<Guid>(
            "SELECT TOP (1) Id FROM organization.WorkCenters WHERE CompanyId = @company ORDER BY Id",
            ("@company", CompanyA));
        var plan = new ProductionPlan(Guid.NewGuid(), CompanyA, workCenterId,
            slitting is null ? ManufacturingProcess.ColdRolling : ManufacturingProcess.Slitting,
            [new PlannedInput(parentLabelId, new Kilograms(quantity), expectedLabelVersion,
                technicalSnapshot: slitting is null ? null : new(InventoryHostProduct, "1", Guid.NewGuid(), "SAC", "r1", Guid.NewGuid(), "1", "T",
                    "r1", CompanyA, Guid.NewGuid(), "kg", Guid.NewGuid(), "1", TerminDay, 1.000m, 1_250m),
                commercialContext: commercialContext)],
            new ProductionTarget(TargetBasis.InputMass, new Kilograms(quantity)), slitting);
        var orderId = Guid.NewGuid();
        await store.SavePlanAsync(plan, ManufacturingHostMetadata(run, "seed-plan"));
        // URT-D66 (2): a plan without a termin is not approved; the termin does not move the plan version.
        await store.ChangeDueDateAsync(plan.Id, plan.Version, 0, TerminDay, TerminToday,
            ManufacturingHostMetadata(run, "seed-due-date"));
        // U2-d (URT-D2): another user approves than the actor who saved the plan.
        await store.ApprovePlanAsync(plan.Id, plan.Version, Guid.NewGuid(), At,
            slitting is null ? null : new PlanParameterSnapshotV1(Guid.NewGuid(), "0", PlanParameterSnapshotV1.CatalogSource, ManufacturingProcess.Slitting,
                null, TerminDay, null, TerminDay, [new("densityKgPerCubicMetre", "SENTETIK", 7_850m, null), new("lineSpeedMetresPerMinute", "SENTETIK", 100m, null)]),
            slitting is null ? null : new Dictionary<Guid, bool> { [parentLabelId] = true },
            ManufacturingHostMetadata(run, "seed-approval"));
        await store.CreateOrderAsync(orderId, plan.Id, ManufacturingHostMetadata(run, "seed-order"));
        return new ManufacturingInventoryInputIssueCommand(orderId, 1, Guid.NewGuid(), parentLabelId,
            Guid.NewGuid(), new Kilograms(quantity), At.AddMinutes(1));
    }

    private static async Task<Run> StartManufacturingInventoryRunAsync()
    {
        var run = await Run.StartAsync();
        try
        {
            await using (var context = InventoryHostContext(run, CompanyA))
            {
                await context.Database.MigrateAsync();
            }

            foreach (var (companyId, lotId) in new[]
                     {
                         (CompanyA, InventoryHostLotA),
                         (CompanyB, InventoryHostLotB),
                     })
            {
                await using var store = InventoryHostStore(run, companyId);
                await store.Lots.SaveLotAsync(
                    new MaterialLot(lotId, companyId, InventoryHostProduct),
                    [],
                    InventoryHostMetadata(run) with
                    {
                        CorrelationId = $"mfg-host-lot-{companyId:N}-{Guid.NewGuid():N}",
                    });
            }

            return run;
        }
        catch
        {
            await run.DisposeAsync();
            throw;
        }
    }

    private static async Task<ManufacturingParentSeed> SeedManufacturingParentAsync(
        Run run, string code, decimal quantity) =>
        await SeedManufacturingParentForCompanyAsync(run, CompanyA, code, quantity);

    private static async Task<ManufacturingParentSeed> SeedManufacturingParentAsync(
        Run run,
        string code,
        decimal quantity,
        StockPartyKind ownerKind,
        Guid ownerId,
        StockPartyKind custodianKind,
        Guid custodianId)
    {
        var location = await InventoryHostLocationOfAsync(run, CompanyA);
        var label = InventoryHostLabel(CompanyA, code);
        await using var store = InventoryHostStore(run, CompanyA);
        await store.Labels.SaveLabelAsync(label,
            InventoryHostMetadata(run) with
            {
                CorrelationId = $"mfg-host-customer-label-{Guid.NewGuid():N}",
            });
        await store.Movements.RecordMovementAsync(
            InventoryHostMovement(CompanyA, StockMovementKind.Receipt,
                new StockSourceReference("synthetic.manufacturing-host-customer-parent", Guid.NewGuid()),
                InventoryHostIn(new StockPosition(
                    CompanyA,
                    new StockOwner(ownerKind, ownerId),
                    new StockCustodian(custodianKind, custodianId),
                    location,
                    label,
                    BlockState.Free), quantity)),
            InventoryHostMetadata(run) with
            {
                CorrelationId = $"mfg-host-customer-stock-{Guid.NewGuid():N}",
            });
        return new ManufacturingParentSeed(label, location);
    }

    private static async Task<ManufacturingParentSeed> SeedManufacturingParentForCompanyAsync(
        Run run, Guid companyId, string code, decimal quantity)
    {
        var location = await InventoryHostLocationOfAsync(run, companyId);
        var label = InventoryHostLabel(companyId, code);
        await using var store = InventoryHostStore(run, companyId);
        await store.Labels.SaveLabelAsync(label,
            InventoryHostMetadata(run) with
            {
                CorrelationId = $"mfg-host-foreign-label-{Guid.NewGuid():N}",
            });
        await store.Movements.RecordMovementAsync(
            InventoryHostMovement(companyId, StockMovementKind.Receipt,
                new StockSourceReference("synthetic.manufacturing-host-parent", Guid.NewGuid()),
                InventoryHostIn(InventoryHostPosition(
                    companyId, location, label, BlockState.Free), quantity)),
            InventoryHostMetadata(run) with
            {
                CorrelationId = $"mfg-host-foreign-stock-{Guid.NewGuid():N}",
            });
        return new ManufacturingParentSeed(label, location);
    }

    private static async Task<MaterialLabel> SeedManufacturingForeignLabelAsync(Run run, string code)
    {
        var label = InventoryHostLabel(CompanyB, code);
        await using var store = InventoryHostStore(run, CompanyB);
        await store.Labels.SaveLabelAsync(label,
            InventoryHostMetadata(run) with
            {
                CorrelationId = $"mfg-host-foreign-label-{Guid.NewGuid():N}",
            });
        return label;
    }

    private static async Task<Guid> InventoryHostLocationOfAsync(Run run, Guid companyId) =>
        await run.ScalarAsync<Guid>(
            "SELECT TOP (1) Id FROM organization.Locations WHERE CompanyId = @company ORDER BY Id",
            ("@company", companyId));

    private static async Task<InventoryManufacturingInputIssueResultV1> CommitInventoryOrphanAsync(
        Run run,
        ManufacturingInventoryInputIssueCommand command,
        ManufacturingCommandMetadata metadata,
        long expectedLabelVersion)
    {
        var request = new InventoryManufacturingInputIssueRequestV1(
            CompanyA,
            command.OrderId,
            command.IssueId,
            checked(command.ExpectedOrderVersion + 1).ToString(CultureInfo.InvariantCulture),
            command.ParentLabelId,
            expectedLabelVersion.ToString(CultureInfo.InvariantCulture),
            command.MovementId,
            command.Quantity.Value.ToString("0.###", CultureInfo.InvariantCulture),
            command.OccurredAtUtc);
        var inventoryMetadata = new InventoryCommandMetadata(
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            metadata.CorrelationId,
            metadata.CausationId,
            $"manufacturing-input-issue:{CompanyA:N}:{command.OrderId:N}:{command.IssueId:N}",
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent);

        await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using var transaction = (DbTransaction)await connection.BeginTransactionAsync();
        await using var participant = await InventoryManufacturingRealizationParticipant.EnlistAsync(
            connection, transaction, CompanyA, ManufacturingSettings(run));
        var result = await participant.StageInputIssueAsync(request, inventoryMetadata);
        await transaction.CommitAsync();
        return result;
    }

    private static InventoryDbContext InventoryHostContext(Run run, Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema))
            .Options;
        return new InventoryDbContext(options, company);
    }

    private static InventoryHostStoreScope InventoryHostStore(Run run, Guid companyId)
    {
        var company = new CompanyContext();
        company.Set(companyId);
        var audit = new AuditEventCollector();
        var options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
            .Options;
        var context = new InventoryDbContext(options, company);
        var settings = new ApprovedSettingsPrerequisiteProvider(
            company, new ManufacturingHostCurrentUser(run.Actor, companyId));
        var store = new InventoryStore(
            context, company, audit, new InventoryKilogramScale(settings), TimeProvider.System);
        return new InventoryHostStoreScope(context, store);
    }

    private static MaterialLabel InventoryHostLabel(Guid companyId, string code) =>
        new(Guid.NewGuid(), companyId, code, InventoryHostProduct,
            companyId == CompanyA ? InventoryHostLotA : InventoryHostLotB, InventoryHostProductVersion);

    private static StockPosition InventoryHostPosition(
        Guid companyId, Guid locationId, MaterialLabel label, BlockState block) =>
        new(companyId,
            new StockOwner(StockPartyKind.Company, companyId),
            new StockCustodian(StockPartyKind.Company, companyId),
            locationId,
            label,
            block);

    private static StockMovementLine InventoryHostIn(StockPosition position, decimal kilograms) =>
        new(position, StockDirection.In, InventoryKilograms.Positive(kilograms));

    private static StockMovementLine InventoryHostOut(StockPosition position, decimal kilograms) =>
        new(position, StockDirection.Out, InventoryKilograms.Positive(kilograms));

    private static StockMovement InventoryHostMovement(
        Guid companyId, StockMovementKind kind, StockSourceReference source, params StockMovementLine[] lines) =>
        new(Guid.NewGuid(), companyId, kind, At, source, lines);

    private static InventoryCommandMetadata InventoryHostMetadata(Run run) => new(
        run.Actor.ToString("D"),
        ErpPermissions.ManufacturingFactsRecord,
        ["SYNTHETIC-MANUFACTURING"],
        $"manufacturing-host-inventory-{Guid.NewGuid():N}",
        null,
        $"manufacturing-host-inventory-{Guid.NewGuid():N}",
        "Integration");

    private static ISettingsPrerequisiteProvider ManufacturingSettings(Run run)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return new ApprovedSettingsPrerequisiteProvider(
            company, new ManufacturingHostCurrentUser(run.Actor, CompanyA));
    }

    private static async Task AssertNoManufacturingInventoryIssueEffectAsync(
        Run run,
        ManufacturingInventoryInputIssueCommand command,
        string correlationId,
        decimal expectedBalance,
        long expectedLabelVersion)
    {
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.Facts WHERE Id = @id", ("@id", command.IssueId)));
        Assert.Equal(1L, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", command.OrderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Commands WHERE TargetId = @id", ("@id", command.IssueId)));
        Assert.Equal(expectedBalance, await run.ScalarAsync<decimal>(
            "SELECT QuantityKg FROM inventory.Balances WHERE LabelId = @label AND Block = 1",
            ("@label", command.ParentLabelId)));
        Assert.Equal(expectedLabelVersion, await run.ScalarAsync<long>(
            "SELECT Version FROM inventory.Labels WHERE Id = @label", ("@label", command.ParentLabelId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation",
            ("@correlation", correlationId)));
    }

    private static ManufacturingCommandMetadata ManufacturingHostMetadata(Run run, string operation) => new(
        run.Actor.ToString("D"), ErpPermissions.ManufacturingFactsRecord, ["SYNTHETIC-MANUFACTURING"],
        $"manufacturing-host-{operation}-{Guid.NewGuid():N}", null,
        $"manufacturing-host-{operation}-{Guid.NewGuid():N}", "Integration");

    private static PermissionScope GrantedManufacturingScope() => new(
        true, true, new HashSet<string>(["SYNTHETIC-MANUFACTURING"], StringComparer.Ordinal),
        new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

    private sealed class ManufacturingHostAuthority(params PermissionScope[] decisions)
        : IErpAuthorityRevalidationService
    {
        private int calls;
        public int Calls => calls;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Assert.Equal(ErpPermissions.ManufacturingFactsRecord, permission);
            Assert.Equal(CompanyA, companyId);
            cancellationToken.ThrowIfCancellationRequested();
            var index = Math.Min(Interlocked.Increment(ref calls) - 1, decisions.Length - 1);
            return Task.FromResult(decisions[index]);
        }
    }

    private sealed class ManufacturingHostScope(
        ManufacturingDbContext context,
        ManufacturingStore store,
        ManufacturingInventoryInputIssueHost host) : IAsyncDisposable
    {
        public ManufacturingStore Store => store;
        public ManufacturingInventoryInputIssueHost Host => host;

        public static ManufacturingHostScope Create(
            Run run,
            Guid companyId,
            IErpAuthorityRevalidationService authority,
            Func<ManufacturingInventoryIssueStage, CancellationToken, Task>? observer = null,
            IOrganizationTransferDestinationSourceV1? places = null, IInventoryNegativeStockAttemptRecorderV1? refusals = null)
        {
            var company = new CompanyContext();
            company.Set(companyId);
            var audit = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<ManufacturingDbContext>()
                .UseSqlServer(run.Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ManufacturingDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(audit, company))
                .Options;
            var context = new ManufacturingDbContext(options, company);
            var store = new ManufacturingStore(context, company, audit, TimeProvider.System);
            var host = new ManufacturingInventoryInputIssueHost(context, store, company, authority,
                ManufacturingSettings(run), places ?? new ManufacturingHostPlaces(run), observer, negativeStockAttempts: refusals);
            return new ManufacturingHostScope(context, store, host);
        }

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }

    /// <summary>The real location cards, read on their own connection as the host does.</summary>
    private sealed class ManufacturingHostPlaces(Run run) : IOrganizationTransferDestinationSourceV1
    {
        public bool Broken { get; set; }

        public async Task<OrganizationTransferDestinationV1?> ReadAsync(Guid companyId, Guid locationId, CancellationToken cancellationToken = default)
        {
            if (Broken) throw new InvalidOperationException("SENTETIK: the location card cannot be read.");
            await using var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(companyId);
            return await services.ServiceProvider.GetRequiredService<IOrganizationTransferDestinationSourceV1>()
                .ReadAsync(companyId, locationId, cancellationToken);
        }
    }

    /// <summary>The real recorder of refused issues, on its own connection as the host has it.</summary>
    private sealed class ManufacturingHostRefusals(Run run) : IInventoryNegativeStockAttemptRecorderV1
    {
        public async Task RecordAfterRollbackAsync(Exception refusal, CancellationToken cancellationToken = default)
        {
            var company = new CompanyContext();
            company.Set(CompanyA);
            await using var reads = InventoryHostContext(run, CompanyA);
            await new InventoryNegativeStockAttempts(company, new ManufacturingHostCurrentUser(run.Actor, CompanyA),
                new ManufacturingHostAuthority(GrantedManufacturingScope()), run.Factory.Services.GetRequiredService<IServiceScopeFactory>(), reads)
                .RecordAfterRollbackAsync(refusal, cancellationToken);
        }
    }

    private sealed class InventoryHostStoreScope(InventoryDbContext context, InventoryStore store)
        : IAsyncDisposable
    {
        public IInventoryLotStore Lots => store;
        public IInventoryLabelStore Labels => store;
        public IInventoryMovementStore Movements => store;

        public ValueTask DisposeAsync() => context.DisposeAsync();
    }

    private sealed record ManufacturingParentSeed(MaterialLabel Label, Guid LocationId);

    private sealed class ManufacturingHostCurrentUser(Guid actorId, Guid companyId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actorId.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { companyId };
        public bool CanAccessCompany(Guid candidate) => AllowedCompanyIds.Contains(candidate);
    }

    private sealed class SyntheticManufacturingHostFailure : Exception;
}
