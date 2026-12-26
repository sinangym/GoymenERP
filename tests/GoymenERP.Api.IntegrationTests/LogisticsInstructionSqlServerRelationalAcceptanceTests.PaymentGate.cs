using System.Data.Common;
using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Peşin sevk kapısının Lojistik tarafı, sentetik katılımcıyla (gerçek Sales katılımcısı kendi dilimindedir).</summary>
public sealed partial class LogisticsInstructionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cash_hold_stops_the_shipment_writes_nothing_and_the_same_request_passes_once_covered()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-PAY-HOLD");
        var actor = await run.GrantAsync("SYN-PAY-ACTOR", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        var payments = new FakePayments { Hold = SalesShipmentPaymentHoldReasonV1.CashNotCovered };
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor,
            configure: services => services.AddSingleton<ISalesShipmentPaymentParticipantFactoryV1>(payments));
        using var client = HostedClientFor(host, actor, CompanyA);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        using var held = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "pay", shipmentId, movementId).Message);
        var heldBody = await held.Content.ReadAsStringAsync();
        var shippedWhileHeld = await run.ScalarAsync<decimal>(
            "SELECT Shipped FROM logistics.LoadingInstructionLines WHERE LineId = @id", ("@id", fixture.LineId));
        payments.Hold = null;
        using var covered = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "pay", shipmentId, movementId).Message);

        Assert.True(held.StatusCode == HttpStatusCode.Conflict, heldBody);
        Assert.Contains(SalesShipmentPaymentProblemCodesV1.CashNotCovered, heldBody);
        Assert.Equal(0m, shippedWhileHeld);
        Assert.True(covered.StatusCode == HttpStatusCode.OK, await covered.Content.ReadAsStringAsync());
        var line = Assert.Single(payments.Staged[^1].Lines);
        Assert.Equal((fixture.LineId, 6m, 5m, "2"), (line.InstructionLineId, decimal.Parse(line.PlannedQuantity, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(line.LoadedQuantity!, System.Globalization.CultureInfo.InvariantCulture), payments.Staged[^1].ShipmentQuantity));
        Assert.Null(line.ShippedQuantity);
    }

    [SqlServerFact]
    public async Task An_approved_shipment_cancellation_reverses_the_payment_use_in_the_same_transaction()
    {
        await using var run = await Run.StartAsync();
        var payments = new FakePayments();
        await using var cancel = await PendingCancellation.StartAsync(run, "SYN-PAY-CANCEL",
            services => services.AddSingleton<ISalesShipmentPaymentParticipantFactoryV1>(payments));

        using var approved = await cancel.ApproveAsync("SYN-PAY-CANCEL-APPROVE");

        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        Assert.Equal(cancel.ShipmentId, Assert.Single(payments.Reversed).ShipmentId);
    }

    [SqlServerFact]
    public async Task A_deadlock_victim_shipment_is_a_concurrent_change_that_writes_nothing_and_can_be_sent_again()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-PAY-DEADLOCK");
        var actor = await run.GrantAsync("SYN-PAY-DEADLOCK-ACTOR", CompanyA, LogisticsPermissionManifestV1.ShipmentsRecord,
            ErpPermissions.InventoryPhysicalAllocationWrite);
        var payments = new FakePayments { DeadlockOnce = true };
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), actor,
            configure: services => services.AddSingleton<ISalesShipmentPaymentParticipantFactoryV1>(payments));
        using var client = HostedClientFor(host, actor, CompanyA);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        using var victim = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "deadlock", shipmentId, movementId).Message);
        var body = await victim.Content.ReadAsStringAsync();
        using var again = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "deadlock", shipmentId, movementId).Message);

        Assert.True(victim.StatusCode == HttpStatusCode.Conflict, body);
        Assert.Contains(LogisticsProblemCodesV1.ConcurrentChange, body);
        Assert.True(again.StatusCode == HttpStatusCode.OK, await again.Content.ReadAsStringAsync());
    }

    [SqlServerFact]
    public async Task A_covered_cash_shipment_skips_the_credit_limit_gate_and_a_hold_is_not_opened_by_a_valid_exception()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-PAY-NOLIMIT");
        var grant = await GrantRealizationAsync(run, $"SYN-PAY-nolimit-{Guid.NewGuid():N}");
        // A cash customer has no limit: the limit gate would refuse, and a valid exception waits on the order.
        var gate = new HostedRiskGate
        {
            Result = SalesShipmentRiskResultV1.Unavailable,
            HoldReason = SalesShipmentRiskHoldReasonV1.CreditLimitNotSet,
            Status = SalesShipmentRiskExceptionStatusV1.Valid,
            ExceptionNo = 7,
            ValidOn = Day,
        };
        var payments = new FakePayments { Hold = SalesShipmentPaymentHoldReasonV1.CashNotCovered };
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), grant.Subject, riskGate: gate,
            configure: services => services.AddSingleton<ISalesShipmentPaymentParticipantFactoryV1>(payments));
        using var client = HostedClientFor(host, grant.Subject, CompanyA);
        var shipmentId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        using var held = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "nolimit", shipmentId, movementId).Message);
        payments.Hold = null;
        using var shipped = await client.SendAsync(CreateHostedShipmentRequest(fixture, "1", "nolimit", shipmentId, movementId).Message);

        Assert.Equal(HttpStatusCode.Conflict, held.StatusCode);
        Assert.True(shipped.StatusCode == HttpStatusCode.OK, await shipped.Content.ReadAsStringAsync());
        Assert.Empty(gate.Requests);
        Assert.Equal(0, await run.ScalarAsync<int>(ExceptionUseCount));
        Assert.Equal(1, await run.ScalarAsync<int>(OutboxCount));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents "
            + "WHERE EventType = N'logistics.loading-instruction.shipment-recorded.v1' AND AfterJson LIKE N'%cash_covered_by_collections%'"));
    }

    [SqlServerFact]
    public async Task A_credit_terms_answer_never_skips_the_credit_limit_gate()
    {
        await using var run = await Run.StartAsync();
        var fixture = await SeedHostedShipmentAsync(run, "SYN-PAY-CREDIT");
        var grant = await GrantRealizationAsync(run, $"SYN-PAY-credit-{Guid.NewGuid():N}");
        var gate = new HostedRiskGate
        {
            Result = SalesShipmentRiskResultV1.Unavailable,
            HoldReason = SalesShipmentRiskHoldReasonV1.CreditLimitNotSet,
        };
        var payments = new FakePayments { Terms = SalesPaymentTermsV1.Credit };
        await using var host = HostedShipmentHost(run, fixture, new HostedAllocationReads(fixture), grant.Subject, riskGate: gate,
            configure: services => services.AddSingleton<ISalesShipmentPaymentParticipantFactoryV1>(payments));
        using var client = HostedClientFor(host, grant.Subject, CompanyA);

        using var refused = await client.SendAsync(
            CreateHostedShipmentRequest(fixture, "1", "credit", Guid.NewGuid(), Guid.NewGuid()).Message);

        Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
        Assert.Single(gate.Requests);
        Assert.Equal(0, await run.ScalarAsync<int>(OutboxCount));
    }

    private sealed class FakePayments : ISalesShipmentPaymentParticipantFactoryV1, ISalesShipmentPaymentParticipantV1
    {
        public SalesShipmentPaymentHoldReasonV1? Hold { get; set; }
        public bool DeadlockOnce { get; set; }
        public SalesPaymentTermsV1 Terms { get; set; } = SalesPaymentTermsV1.Cash;
        public List<SalesShipmentPaymentStageRequestV1> Staged { get; } = [];
        public List<SalesShipmentPaymentReverseRequestV1> Reversed { get; } = [];

        public Task<ISalesShipmentPaymentParticipantV1> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult<ISalesShipmentPaymentParticipantV1>(this);

        public Task<SalesShipmentPaymentGateReadV1> StageAsync(SalesShipmentPaymentStageRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
            CancellationToken cancellationToken = default)
        {
            Staged.Add(request);
            if (DeadlockOnce)
            {
                DeadlockOnce = false;
                throw DeadlockVictimException();
            }

            return Task.FromResult(new SalesShipmentPaymentGateReadV1(request.LoadingInstructionId, request.ShipmentId, Terms,
                Hold is null ? SalesShipmentPaymentResultV1.Covered : SalesShipmentPaymentResultV1.Hold, Hold, false, false,
                SalesShipmentPaymentGateContractV1.Version));
        }

        public Task<SalesShipmentPaymentReverseV1> ReverseAsync(SalesShipmentPaymentReverseRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
            CancellationToken cancellationToken = default)
        {
            Reversed.Add(request);
            return Task.FromResult(new SalesShipmentPaymentReverseV1(request.ShipmentId, true, false, SalesShipmentPaymentGateContractV1.Version));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
