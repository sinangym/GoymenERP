using System.Data.Common;
using System.Globalization;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cash_subcontract_delivery_is_held_until_collected_and_then_asks_no_credit_limit()
    {
        await using var run = await StartManufacturingInventoryRunAsync(); var seed = await SeedSubcontractDeliveryHostAsync(run, "SYN-S3-CASH");
        var payments = new S3Payments { Hold = SalesShipmentPaymentHoldReasonV1.CashNotCovered };
        await using var scope = SubcontractHostScope.Create(run, seed.Party, seed.Account, payments: payments);
        var command = await scope.CommandAsync(seed);
        var created = await scope.Host.CreateAsync(command, new("s3-cash-create", "SENTETIK-cash-create", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3-cash-issue"), S3Hash("s3-cash-issue"), LogisticsCommands.IssueV1, created.InstructionId,
            (value, now) => value.Issue(long.Parse(created.Version, CultureInfo.InvariantCulture), now), new("logistics.loading-instruction.issued.v1", "Issue", "SENTETIK"));
        var issued = await scope.Host.ReadAsync(created.InstructionId);
        await scope.Host.LoadAsync(created.InstructionId, command.Lines[0].LineId, new(issued.Version, Guid.NewGuid(), "80", "Measured"),
            new("s3-cash-load", "SENTETIK-cash-load", null, At));
        await scope.Store.MutateInstructionAsync(scope.Envelope("s3-cash-weigh"), S3Hash("s3-cash-weigh"), LogisticsCommands.RecordWeighingV1, created.InstructionId,
            (value, now) => value.RecordWeighing(value.Version, Guid.NewGuid(), WeighingDirection.TareFirst, S3Kg(100), S3Kg(180), run.Actor.ToString("D"), now),
            new("logistics.loading-instruction.weighed.v1", "Weigh", "SENTETIK"));
        var current = await scope.Host.ReadAsync(created.InstructionId); var line = Assert.Single(current.Lines); var movement = Guid.NewGuid();
        var ship = new ShipSubcontractDeliveryV1(current.Version, At.AddHours(2), [new(line.LineId, Guid.NewGuid(), movement,
            line.AllocationVersion!, line.LabelVersion!, line.Source.SalesOrderId, line.Source.SalesOrderLineId, line.Source.ManufacturingOrderId,
            line.Source.OutputFactId, line.Source.LabelId)]);
        var metadata = new LogisticsCommandMetadata("s3-cash-ship", "SENTETIK-cash-ship", null, At);

        var held = await Assert.ThrowsAsync<LogisticsInstructionServiceException>(() => scope.Host.ShipAsync(created.InstructionId, ship, metadata));

        Assert.Equal((409, SalesShipmentPaymentProblemCodesV1.CashNotCovered), (held.Status, held.Code));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", movement)));
        Assert.Equal("80", Assert.Single(payments.Staged).ShipmentQuantity);

        // The same request after the money arrives: the hold was not recorded, and a cash order asks no credit limit.
        payments.Hold = null;
        var shipped = await scope.Host.ShipAsync(created.InstructionId, ship, metadata);

        Assert.Equal("80", Assert.Single(shipped.Lines).ShippedKg);
        Assert.Empty(scope.Risk.Reads);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE Id=@id", ("@id", movement)));
    }

    private sealed class S3Payments : ISalesShipmentPaymentParticipantFactoryV1, ISalesShipmentPaymentParticipantV1
    {
        public SalesShipmentPaymentHoldReasonV1? Hold { get; set; }
        public List<SalesShipmentPaymentStageRequestV1> Staged { get; } = [];
        public Task<ISalesShipmentPaymentParticipantV1> EnlistAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult<ISalesShipmentPaymentParticipantV1>(this);
        public Task<SalesShipmentPaymentGateReadV1> StageAsync(SalesShipmentPaymentStageRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
            CancellationToken cancellationToken = default)
        {
            Staged.Add(request);
            return Task.FromResult(new SalesShipmentPaymentGateReadV1(request.LoadingInstructionId, request.ShipmentId, SalesPaymentTermsV1.Cash,
                Hold is null ? SalesShipmentPaymentResultV1.Covered : SalesShipmentPaymentResultV1.Hold, Hold, false, false,
                SalesShipmentPaymentGateContractV1.Version));
        }

        public Task<SalesShipmentPaymentReverseV1> ReverseAsync(SalesShipmentPaymentReverseRequestV1 request, SalesShipmentPaymentMetadataV1 metadata,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesShipmentPaymentReverseV1(request.ShipmentId, true, false, SalesShipmentPaymentGateContractV1.Version));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
