using GoymenERP.Api.ManufacturingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_output_correction_commits_both_owners_once_and_replays_the_original_fact_and_movement()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-CORRECTION", 100m);
        var authority = new CorrectionHostAuthority();
        await using var inventory = InventoryHostContext(run, CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var dispositions = new InventoryLabelDispositionReadPort(inventory, company);
        await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission(),
            labelDispositions: dispositions);
        var declaration = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 80m) with
            { OutputLine = PlanOutputLineReference.ClassLine };
        var output = await scope.Host.DeclareOutputAsync(declaration, ManufacturingHostMetadata(run, "correction-output"));
        var command = new ManufacturingInventoryOutputCorrectionPortCommandV1(seed.OrderId, output.OrderVersion,
            declaration.OutputId, Guid.NewGuid(), declaration.LabelId, output.LabelVersion, Guid.NewGuid(),
            new Kilograms(10m), "SENTETIK output correction", seed.OccurredAtUtc.AddMinutes(5));
        var metadata = ManufacturingHostMetadata(run, "correction-commit") with
            { PermissionCode = ErpPermissions.ManufacturingFactsCorrect };
        var applied = await scope.Host.CorrectOutputAsync(command, metadata);
        var replay = await scope.Host.CorrectOutputAsync(command, metadata with { CorrelationId = "correction-replay" });
        Assert.False(applied.IsReplay); Assert.True(replay.IsReplay);
        Assert.Equal(applied.OrderVersion, replay.OrderVersion);
        Assert.Equal(applied.LabelVersion, replay.LabelVersion);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.OutputReversals WHERE Id = @id", ("@id", command.ReversalId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal("70", (await dispositions.GetAsync(CompanyA, declaration.LabelId)).Disposition!.PhysicalKg);
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = N'correction-replay'"));
    }

    [SqlServerFact]
    public async Task An_output_correction_failure_after_inventory_staging_rolls_back_both_facts_audits_and_versions()
    {
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-CORRECTION-ROLLBACK", 100m);
        var authority = new CorrectionHostAuthority();
        var declaration = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 80m) with
            { OutputLine = PlanOutputLineReference.ClassLine };
        long orderVersion; long labelVersion;
        await using (var initial = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission()))
        {
            var output = await initial.Host.DeclareOutputAsync(declaration, ManufacturingHostMetadata(run, "rollback-output"));
            orderVersion = output.OrderVersion; labelVersion = output.LabelVersion;
        }
        await using var inventory = InventoryHostContext(run, CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var dispositions = new InventoryLabelDispositionReadPort(inventory, company);
        await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission(),
            (stage, _) => stage == ManufacturingInventoryReturnOutputStage.OutputCorrectionInventoryStaged
                ? Task.FromException(new SyntheticReturnOutputFailure()) : Task.CompletedTask,
            labelDispositions: dispositions);
        var command = new ManufacturingInventoryOutputCorrectionPortCommandV1(seed.OrderId, orderVersion,
            declaration.OutputId, Guid.NewGuid(), declaration.LabelId, labelVersion, Guid.NewGuid(),
            new Kilograms(10m), "SENTETIK rollback correction", seed.OccurredAtUtc.AddMinutes(5));
        var metadata = ManufacturingHostMetadata(run, "correction-rollback") with
            { PermissionCode = ErpPermissions.ManufacturingFactsCorrect };
        await Assert.ThrowsAsync<SyntheticReturnOutputFailure>(() => scope.Host.CorrectOutputAsync(command, metadata));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM manufacturing.OutputReversals WHERE Id = @id", ("@id", command.ReversalId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Movements WHERE Id = @id", ("@id", command.MovementId)));
        Assert.Equal(orderVersion, await run.ScalarAsync<long>(
            "SELECT Version FROM manufacturing.Orders WHERE Id = @id", ("@id", seed.OrderId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE CorrelationId = @correlation", ("@correlation", metadata.CorrelationId)));
        Assert.Equal(labelVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            (await dispositions.GetAsync(CompanyA, declaration.LabelId)).Disposition!.LabelVersion);
    }

    [SqlServerFact]
    public async Task A_counted_output_opens_its_label_with_pieces_and_its_correction_takes_pieces_back_from_the_label_on_real_sql()
    {
        // AK-7b (URT-D112, KLN-D119): the host hands the Manufacturing fact's pieces to Inventory in the same transaction.
        await using var run = await StartManufacturingInventoryRunAsync();
        var seed = await PrepareIssuedOrderAsync(run, "SYN-MFG-PIECE-OUTPUT", 100m);
        var authority = new CorrectionHostAuthority();
        await using var inventory = InventoryHostContext(run, CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        var dispositions = new InventoryLabelDispositionReadPort(inventory, company);
        await using var scope = ReturnOutputHostScope.Create(run, authority, new ManufacturingOutputAdmission(),
            labelDispositions: dispositions);
        var pieces = new OutputPieces(new PieceCount(48), new OutputTheoreticalKilogramsPerPiece(1.6m,
            "SENTETIK;product:1;formula:v1;unit-profile:-/1"));
        var declaration = OutputCommand(seed, seed.OrderVersion, seed.ParentLabelVersion, 80m) with
            { OutputLine = PlanOutputLineReference.ClassLine, Pieces = pieces };

        var output = await scope.Host.DeclareOutputAsync(declaration, ManufacturingHostMetadata(run, "piece-output"));

        Assert.Equal(48, await run.ScalarAsync<int>(
            "SELECT OutputPieceCount FROM manufacturing.Facts WHERE Id = @id", ("@id", declaration.OutputId)));
        Assert.Equal(48, await run.ScalarAsync<int>(
            "SELECT PieceCount FROM inventory.Balances WHERE LabelId = @id AND QuantityKg = 80", ("@id", declaration.LabelId)));
        Assert.Equal(48, await run.ScalarAsync<int>(
            "SELECT PieceCount FROM inventory.MovementLines WHERE MovementId = @id", ("@id", declaration.MovementId)));

        // The correction names the pieces it takes back (the store refuses a counted output's correction without them:
        // ManufacturingSqlServerRelationalAcceptanceTests.OutputPieces); the same count leaves the Inventory label.
        var counted = new ManufacturingInventoryOutputCorrectionPortCommandV1(seed.OrderId, output.OrderVersion,
            declaration.OutputId, Guid.NewGuid(), declaration.LabelId, output.LabelVersion, Guid.NewGuid(),
            new Kilograms(10m), "SENTETIK adetli cikti duzeltmesi", seed.OccurredAtUtc.AddMinutes(5), new PieceCount(6));
        var metadata = ManufacturingHostMetadata(run, "piece-correction") with
            { PermissionCode = ErpPermissions.ManufacturingFactsCorrect };
        var applied = await scope.Host.CorrectOutputAsync(counted, metadata);

        Assert.False(applied.IsReplay);
        Assert.Equal(6, await run.ScalarAsync<int>(
            "SELECT PieceCount FROM manufacturing.OutputReversals WHERE Id = @id", ("@id", counted.ReversalId)));
        Assert.Equal(6, await run.ScalarAsync<int>(
            "SELECT PieceCount FROM inventory.MovementLines WHERE MovementId = @id", ("@id", counted.MovementId)));
        Assert.Equal(42, await run.ScalarAsync<int>(
            "SELECT PieceCount FROM inventory.Balances WHERE LabelId = @id AND QuantityKg = 70", ("@id", declaration.LabelId)));
    }

    [SqlServerFact]
    public async Task An_order_that_already_mixes_owners_keeps_each_output_with_the_owner_of_its_own_coil()
    {
        // An order from before URT-D122 cuts our 1,000 kg coil and the customer's 400 kg coil. The owner of an output is the owner of the coil
        // it is declared on: naming the other owner is refused. What the system cannot know is which coil a piece of scrap
        // came from; scrap declared on the wrong coil is stored for that coil's owner until it is corrected.
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var ours = await SeedManufacturingParentAsync(run, "SYN-MFG-MIXED-OWN", 1000m);
        var theirs = await SeedManufacturingParentAsync(run, "SYN-MFG-MIXED-CUST", 400m,
            StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA);
        var workCenter = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) Id FROM organization.WorkCenters WHERE CompanyId = @company ORDER BY Id", ("@company", CompanyA));
        var plan = new ProductionPlan(Guid.NewGuid(), CompanyA, workCenter, ManufacturingProcess.ColdRolling,
            [
                new PlannedInput(ours.Label.Id, new Kilograms(1000m), 2),
                new PlannedInput(theirs.Label.Id, new Kilograms(400m), 2, commercialContext:
                    new PlanCommercialContextSnapshotV1(customer, Guid.NewGuid(), "party-v1", "account-v1")),
            ],
            new ProductionTarget(TargetBasis.InputMass, new Kilograms(1400m)));
        var orderId = Guid.NewGuid();
        await using var issues = ManufacturingHostScope.Create(run, CompanyA,
            new ManufacturingHostAuthority(GrantedManufacturingScope()));
        await issues.Store.SavePlanAsync(plan, ManufacturingHostMetadata(run, "mixed-plan"));
        await issues.Store.ChangeDueDateAsync(plan.Id, plan.Version, 0, TerminDay, TerminToday,
            ManufacturingHostMetadata(run, "mixed-due-date"));
        await issues.Store.ApprovePlanAsync(plan.Id, plan.Version, Guid.NewGuid(), At,
            ManufacturingHostMetadata(run, "mixed-approval"));
        await issues.Store.CreateOrderAsync(orderId, plan.Id, ManufacturingHostMetadata(run, "mixed-order"));
        var ourIssue = await issues.Host.IssueAsync(new ManufacturingInventoryInputIssueCommand(orderId, 1, Guid.NewGuid(),
            ours.Label.Id, Guid.NewGuid(), new Kilograms(1000m), At.AddMinutes(1)), ManufacturingHostMetadata(run, "mixed-issue-own"));
        // Since URT-D122 no order takes a second owner in. An order from before that is made by showing the check another owner
        // on our issue line while the customer's coil goes in, and putting ours back.
        await OurIssueOwnerAsync(StockPartyKind.Counterparty, customer);
        var theirIssue = await issues.Host.IssueAsync(new ManufacturingInventoryInputIssueCommand(orderId,
            ourIssue.OrderVersion, Guid.NewGuid(), theirs.Label.Id, Guid.NewGuid(), new Kilograms(400m), At.AddMinutes(1)),
            ManufacturingHostMetadata(run, "mixed-issue-customer"));
        await OurIssueOwnerAsync(StockPartyKind.Company, CompanyA);
        var ourSeed = new ReturnOutputSeed(orderId, ours.Label.Id, theirIssue.OrderVersion, ourIssue.ParentLabelVersion,
            StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA, ourIssue.ParentPosition.LocationId,
            At.AddMinutes(1));
        var theirSeed = ourSeed with
        {
            ParentLabelId = theirs.Label.Id, ParentLabelVersion = theirIssue.ParentLabelVersion,
            OwnerKind = StockPartyKind.Counterparty, OwnerId = customer,
        };

        await using var inventory = InventoryHostContext(run, CompanyA);
        var company = new CompanyContext(); company.Set(CompanyA);
        await using var scope = ReturnOutputHostScope.Create(run, new CorrectionHostAuthority(), new ManufacturingOutputAdmission(),
            labelDispositions: new InventoryLabelDispositionReadPort(inventory, company));
        ManufacturingInventoryOutputCommand Scrap(ReturnOutputSeed seed, long orderVersion) =>
            OutputCommand(seed, orderVersion, seed.ParentLabelVersion, 20m) with
            {
                OutputClass = OutputClass.Scrap, OutputLine = PlanOutputLineReference.ClassLine,
                Pieces = new OutputPieces(new PieceCount(4), theoretical: null),
            };

        foreach (var (coil, owner) in new[] { (ourSeed, theirSeed), (theirSeed, ourSeed) })
        {
            var crossed = Scrap(coil, coil.OrderVersion) with { OwnerKind = owner.OwnerKind, OwnerId = owner.OwnerId };
            var metadata = ManufacturingHostMetadata(run, "mixed-crossed-" + owner.OwnerKind);
            var refused = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() =>
                scope.Host.DeclareOutputAsync(crossed, metadata));
            Assert.Equal((409, InventoryManufacturingRealizationCodesV1.ParentLabelContextConflict), (refused.Status, refused.Code));
            await AssertNoOutputEffectAsync(run, coil, crossed, metadata.CorrelationId);
        }

        var customerScrap = Scrap(theirSeed, theirSeed.OrderVersion);
        var right = await scope.Host.DeclareOutputAsync(customerScrap, ManufacturingHostMetadata(run, "mixed-right"));
        Assert.Equal(1, await OwnedAsync(customerScrap.LabelId, StockPartyKind.Counterparty, customer));

        // The customer's scrap declared on OUR coil: accepted, and ours on paper.
        var wrong = Scrap(ourSeed, right.OrderVersion);
        var misplaced = await scope.Host.DeclareOutputAsync(wrong, ManufacturingHostMetadata(run, "mixed-wrong-coil"));
        Assert.Equal(1, await OwnedAsync(wrong.LabelId, StockPartyKind.Company, CompanyA));
        var order = (await scope.Store.FindOrderAsync(orderId))!;
        Assert.Equal((980m, 380m), (order.BalanceOf(ours.Label.Id).Unexplained, order.BalanceOf(theirs.Label.Id).Unexplained));

        // The correction takes it off our coil and it is declared on the customer's.
        var corrected = await scope.Host.CorrectOutputAsync(new ManufacturingInventoryOutputCorrectionPortCommandV1(orderId,
            misplaced.OrderVersion, wrong.OutputId, Guid.NewGuid(), wrong.LabelId, misplaced.LabelVersion, Guid.NewGuid(),
            new Kilograms(20m), "SENTETIK yanlis rulo", At.AddMinutes(9), new PieceCount(4)),
            ManufacturingHostMetadata(run, "mixed-correct") with { PermissionCode = ErpPermissions.ManufacturingFactsCorrect });
        var again = Scrap(theirSeed, corrected.OrderVersion) with { OccurredAtUtc = At.AddMinutes(10) };
        await scope.Host.DeclareOutputAsync(again, ManufacturingHostMetadata(run, "mixed-again"));
        Assert.Equal((0, 1), (await OwnedAsync(wrong.LabelId, StockPartyKind.Company, CompanyA),
            await OwnedAsync(again.LabelId, StockPartyKind.Counterparty, customer)));

        async Task OurIssueOwnerAsync(StockPartyKind kind, Guid owner) => Assert.Equal(1, await run.ScalarAsync<int>(
            "UPDATE line SET OwnerKind = @k, OwnerId = @o FROM inventory.MovementLines line JOIN inventory.Movements movement "
            + "ON movement.Id = line.MovementId WHERE movement.SourceId = @order AND line.LabelId = @l; SELECT @@ROWCOUNT",
            ("@k", (int)kind), ("@o", owner), ("@order", orderId), ("@l", ours.Label.Id)));

        Task<int> OwnedAsync(Guid labelId, StockPartyKind kind, Guid owner) => run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Balances WHERE LabelId = @l AND OwnerKind = @k AND OwnerId = @o "
            + "AND QuantityKg = 20 AND PieceCount = 4", ("@l", labelId), ("@k", (int)kind), ("@o", owner));
    }

    [SqlServerFact]
    public async Task An_order_takes_in_no_roll_of_another_owner_until_the_first_owners_roll_went_back_whole()
    {
        // URT-D122: the plan names our 1,000 kg coil and the customer's 400 kg coil. The first one issued decides the owner.
        await using var run = await StartManufacturingInventoryRunAsync();
        var customer = Guid.NewGuid();
        var ours = await SeedManufacturingParentAsync(run, "SYN-MFG-MIXED-OWN", 1000m);
        var theirs = await SeedManufacturingParentAsync(run, "SYN-MFG-MIXED-CUST", 400m,
            StockPartyKind.Counterparty, customer, StockPartyKind.Company, CompanyA);
        var workCenter = await run.ScalarAsync<Guid>(
            "SELECT TOP (1) Id FROM organization.WorkCenters WHERE CompanyId = @company ORDER BY Id", ("@company", CompanyA));
        var plan = new ProductionPlan(Guid.NewGuid(), CompanyA, workCenter, ManufacturingProcess.ColdRolling,
            [
                new PlannedInput(ours.Label.Id, new Kilograms(1000m), 2),
                new PlannedInput(theirs.Label.Id, new Kilograms(400m), 2, commercialContext:
                    new PlanCommercialContextSnapshotV1(customer, Guid.NewGuid(), "party-v1", "account-v1")),
            ],
            new ProductionTarget(TargetBasis.InputMass, new Kilograms(1400m)));
        var orderId = Guid.NewGuid();
        await using var issues = ManufacturingHostScope.Create(run, CompanyA,
            new ManufacturingHostAuthority(GrantedManufacturingScope()));
        await issues.Store.SavePlanAsync(plan, ManufacturingHostMetadata(run, "mixed-plan"));
        await issues.Store.ChangeDueDateAsync(plan.Id, plan.Version, 0, TerminDay, TerminToday,
            ManufacturingHostMetadata(run, "mixed-due-date"));
        await issues.Store.ApprovePlanAsync(plan.Id, plan.Version, Guid.NewGuid(), At,
            ManufacturingHostMetadata(run, "mixed-approval"));
        await issues.Store.CreateOrderAsync(orderId, plan.Id, ManufacturingHostMetadata(run, "mixed-order"));
        var ourIssue = await issues.Host.IssueAsync(new ManufacturingInventoryInputIssueCommand(orderId, 1, Guid.NewGuid(),
            ours.Label.Id, Guid.NewGuid(), new Kilograms(1000m), At.AddMinutes(1)), ManufacturingHostMetadata(run, "mixed-issue-own"));

        var refused = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() => IssueTheirsAsync(ourIssue.OrderVersion, "mixed-refused"));
        Assert.Equal((409, InventoryManufacturingRealizationCodesV1.AllocationOwnerMismatch), (refused.Status, refused.Code));
        Assert.Equal(400m, await TheirStockAsync());

        await using var scope = ReturnOutputHostScope.Create(run, new ManufacturingHostAuthority(GrantedManufacturingScope()),
            new ManufacturingOutputAdmission());
        var ourSeed = new ReturnOutputSeed(orderId, ours.Label.Id, ourIssue.OrderVersion, ourIssue.ParentLabelVersion,
            StockPartyKind.Company, CompanyA, StockPartyKind.Company, CompanyA, ourIssue.ParentPosition.LocationId, At.AddMinutes(1));
        var part = await scope.Host.ReturnAsync(ReturnCommand(ourSeed, 999m), ManufacturingHostMetadata(run, "mixed-part-back"));
        refused = await Assert.ThrowsAsync<InventoryManufacturingRealizationException>(() => IssueTheirsAsync(part.OrderVersion, "mixed-refused-2"));
        Assert.Equal(InventoryManufacturingRealizationCodesV1.AllocationOwnerMismatch, refused.Code);

        var whole = await scope.Host.ReturnAsync(ReturnCommand(ourSeed with
        {
            OrderVersion = part.OrderVersion, ParentLabelVersion = part.ParentLabelVersion,
        }, 1m), ManufacturingHostMetadata(run, "mixed-whole-back"));
        await IssueTheirsAsync(whole.OrderVersion, "mixed-taken");
        Assert.Equal(0m, await TheirStockAsync());

        Task<ManufacturingInventoryInputIssueResult> IssueTheirsAsync(long orderVersion, string key) => issues.Host.IssueAsync(
            new ManufacturingInventoryInputIssueCommand(orderId, orderVersion, Guid.NewGuid(), theirs.Label.Id, Guid.NewGuid(),
                new Kilograms(400m), At.AddMinutes(3)), ManufacturingHostMetadata(run, key));
        Task<decimal> TheirStockAsync() => run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(QuantityKg), 0) FROM inventory.Balances WHERE LabelId = @l", ("@l", theirs.Label.Id));
    }

    private sealed class CorrectionHostAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { ErpPermissions.ManufacturingFactsRecord, ErpPermissions.ManufacturingFactsCorrect });
            Assert.Equal(CompanyA, companyId);
            return Task.FromResult(GrantedManufacturingScope());
        }
    }
}
