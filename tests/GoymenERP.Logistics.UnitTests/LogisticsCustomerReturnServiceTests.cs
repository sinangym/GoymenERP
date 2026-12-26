using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Quantities;
using GoymenERP.Modules.Logistics.Domain.Returns;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>
/// Contract-level tests for the owner seams. SQL/host acceptance is deliberately deferred until the
/// Inventory participant and central adapter are owned and ready; these tests prevent either owner
/// from accepting raw label/location/owner/custodian data from a client.
/// </summary>
public sealed partial class LogisticsCustomerReturnServiceTests
{
    [Fact]
    public void Inventory_request_contains_only_source_identity_and_never_client_selected_stock_position()
    {
        var properties = typeof(LogisticsCustomerReturnStockRequestV1).GetProperties().Select(property => property.Name).ToArray();

        Assert.Contains(nameof(LogisticsCustomerReturnStockRequestV1.SourceShipmentId), properties);
        Assert.Contains(nameof(LogisticsCustomerReturnStockRequestV1.SourceDeliveryId), properties);
        Assert.DoesNotContain("LabelId", properties);
        Assert.DoesNotContain("LocationId", properties);
        Assert.DoesNotContain("OwnerPartyId", properties);
        Assert.DoesNotContain("CustodianPartyId", properties);
    }

    [Fact]
    public void Sales_read_contract_exposes_only_approved_aggregate_not_a_financial_reversal()
    {
        var properties = typeof(GoymenERP.Modules.Sales.Application.Contracts.SalesOrderLineCustomerReturnV1)
            .GetProperties().Select(property => property.Name).ToArray();

        Assert.Equal(new[] { "SalesOrderLineId", "UnitId", "ApprovedReturnedQuantity" }, properties);
        Assert.DoesNotContain("CreditNoteId", properties);
        Assert.DoesNotContain("InvoiceId", properties);
        Assert.DoesNotContain("Amount", properties);
    }

    [Fact]
    public void Pending_and_rejected_are_not_approved_physical_return_totals()
    {
        Assert.NotEqual(CustomerReturnStatus.Pending, CustomerReturnStatus.Approved);
        Assert.NotEqual(CustomerReturnStatus.Rejected, CustomerReturnStatus.Approved);
        Assert.Equal(0m, Quantity.Zero(QuantityUnit.Kilogram).Value);
    }

    [Fact]
    public async Task Same_key_fault_is_rechecked_after_rollback_and_hidden_when_scope_changed()
    {
        var state = new FaultState();
        var store = new FakeStore(state)
        {
            ReplayFault = new LogisticsStoreException(
                LogisticsStoreCodes.SameKeyPayloadMismatch,
                "must-not-leak")
        };
        var scope = new FakeScope(state);
        var runner = new FakeRunner(state, new FakeStock(state));
        var service = CreateService(scope, store, runner, new FakeSource());

        var exception = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => service.RejectAsync(
            Guid.NewGuid(), new RejectCustomerReturnV1("1", "SENTETIK", "SENTETIK raf", "SENTETIK sorumlu"), Metadata()));

        Assert.Equal((403, "access_denied"), (exception.Status, exception.Code));
        Assert.True(state.RollbackObserved);
        Assert.Equal(1, scope.FaultChecks);
    }

    [Fact]
    public async Task Inventory_stage_fault_is_rechecked_after_rollback_and_hidden_when_scope_changed()
    {
        var state = new FaultState();
        var pending = PendingReturn();
        var store = new FakeStore(state) { Pending = pending };
        var scope = new FakeScope(state);
        var stock = new FakeStock(state)
        {
            StageFault = new LogisticsCustomerReturnServiceException(
                409,
                "inventory_owner_conflict",
                [new("inventory", "must_not_leak")])
        };
        var runner = new FakeRunner(state, stock);
        var service = CreateService(scope, store, runner, new FakeSource(pending));

        var exception = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => service.ApproveAsync(
            pending.Id, new ApproveCustomerReturnV1("1", Guid.NewGuid(), null), Metadata()));

        Assert.Equal((403, "access_denied"), (exception.Status, exception.Code));
        Assert.True(state.RollbackObserved);
        Assert.Equal(1, scope.FaultChecks);
        Assert.Equal(0, store.StoreDecisionCalls);
    }

    [Fact]
    public async Task Inventory_stage_fault_is_hidden_when_only_the_fresh_inventory_permission_is_denied_after_rollback()
    {
        const string decisionPermission = LogisticsPermissionManifestV1.CustomerReturnsDecision;
        const string inventoryPermission = ErpPermissions.InventoryPhysicalAllocationWrite;
        var state = new FaultState();
        var pending = PendingReturn();
        var store = new FakeStore(state) { Pending = pending };
        var scope = new FakeScope(state, inventoryPermission);
        var stock = new FakeStock(state)
        {
            StageFault = new LogisticsCustomerReturnServiceException(
                409,
                "inventory_owner_conflict",
                [new("inventory", "must_not_leak")])
        };
        var service = CreateService(scope, store, new FakeRunner(state, stock), new FakeSource(pending));

        var exception = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => service.ApproveAsync(
            pending.Id, new ApproveCustomerReturnV1("1", Guid.NewGuid(), null), Metadata()));

        Assert.Equal((403, "access_denied"), (exception.Status, exception.Code));
        Assert.Empty(exception.Errors);
        Assert.True(state.RollbackObserved);
        Assert.Equal(1, stock.StageCalls);
        Assert.Equal(0, store.StoreDecisionCalls);
        Assert.Equal(0, store.RecordRefusalCalls);
        Assert.Equal(
            [(Company, "approver", decisionPermission), (Company, "approver", inventoryPermission)],
            scope.AfterRollbackChecks);
    }

    [Fact]
    public async Task Cancellation_remains_cancellation_without_fault_disclosure_fencing()
    {
        var state = new FaultState();
        var store = new FakeStore(state) { ReplayFault = new OperationCanceledException("cancelled") };
        var scope = new FakeScope(state);
        var runner = new FakeRunner(state, new FakeStock(state));
        var service = CreateService(scope, store, runner, new FakeSource());

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.RejectAsync(
            Guid.NewGuid(), new RejectCustomerReturnV1("1", "SENTETIK", "SENTETIK raf", "SENTETIK sorumlu"), Metadata()));

        Assert.True(state.RollbackObserved);
        Assert.Equal(0, scope.FaultChecks);
    }

    [Theory]
    [InlineData(QuantityUnit.Kilogram)]
    [InlineData(QuantityUnit.Piece)]
    public async Task Raw_quantity_overprecision_is_refused_before_decimal_conversion_and_writes_nothing(
        QuantityUnit unit)
    {
        var state = new FaultState();
        var source = Source(unit);
        var store = new FakeStore(state);
        var service = CreateService(new FakeScope(state), store,
            new FakeRunner(state, new FakeStock(state)), new FakeSource(response: source));

        var exception = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() => service.RequestAsync(
            source.LoadingInstructionId,
            source.LoadingInstructionLineId,
            new RequestCustomerReturnV1(Guid.NewGuid(), source.SourceDeliveryId, "1",
                "1.00000000000000000000000000001", "return", DateTimeOffset.UtcNow),
            Metadata()));

        Assert.Equal((422, "validation_failed"), (exception.Status, exception.Code));
        Assert.Equal(0, store.StoreRequestCalls);
    }

    [Theory]
    [InlineData(QuantityUnit.Kilogram)]
    [InlineData(QuantityUnit.Piece)]
    public async Task Raw_quantity_trailing_zeros_are_normalized_without_becoming_precision(QuantityUnit unit)
    {
        var state = new FaultState();
        var source = Source(unit);
        var store = new FakeStore(state);
        var service = CreateService(new FakeScope(state), store,
            new FakeRunner(state, new FakeStock(state)), new FakeSource(response: source));

        var response = await service.RequestAsync(
            source.LoadingInstructionId,
            source.LoadingInstructionLineId,
            new RequestCustomerReturnV1(Guid.NewGuid(), source.SourceDeliveryId, "1",
                "1.00000000000000000000000000000", "return", DateTimeOffset.UtcNow),
            Metadata());

        Assert.Equal("1", response.Return.Quantity);
        Assert.Equal(1, store.StoreRequestCalls);
    }

    private sealed class FakeCredits(IReadOnlyDictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1>? answer)
        : ILogisticsSalesReturnCreditReadPortV1
    {
        public List<LogisticsSalesReturnCreditQueryV1> Asked { get; } = [];

        public Task<IReadOnlyDictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1>?> ReadAsync(Guid companyId,
            IReadOnlyCollection<LogisticsSalesReturnCreditQueryV1> queries, CancellationToken cancellationToken = default)
        {
            Asked.AddRange(queries);
            return Task.FromResult(answer);
        }
    }

    [Fact]
    public async Task Entered_returns_are_listed_until_sales_says_they_are_credited_and_unknown_is_never_read_as_credited()
    {
        CustomerReturnEntryV1 Entry()
        {
            var item = PendingReturn();
            item.Approve(1, "approver", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
            return new(item, Guid.NewGuid(), Guid.NewGuid());
        }

        CustomerReturnEntryV1[] entries = [Entry(), Entry(), Entry()];
        var state = new FaultState();
        LogisticsCustomerReturnService Service(ILogisticsSalesReturnCreditReadPortV1? credits) => UncreditedService(state, entries, credits,
            new FakeReturnedStock(entries.ToDictionary(entry => entry.Return.Id, entry => new LogisticsReturnedStockV1(entry.Return.Quantity.Value, 0m, 0m))));

        static LogisticsSalesReturnCreditKeyV1 Key(CustomerReturnEntryV1 entry) =>
            new(entry.Return.SourceShipmentId, entry.ProductId, entry.Return.UnitId);
        var port = new FakeCredits(new Dictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1>
        {
            [Key(entries[0])] = new("Finalized", Credited: true),
            [Key(entries[1])] = new("Rejected", Credited: false),
            // Another product credited on the third entry's shipment does not credit it.
            [Key(entries[2]) with { ProductId = Guid.NewGuid() }] = new("Finalized", Credited: true),
        });
        var answered = await Service(port).ListUncreditedEntriesAsync();
        Assert.Contains(new LogisticsSalesReturnCreditQueryV1(entries[0].Return.SourceShipmentId, entries[0].ProductId,
            entries[0].Return.UnitId, entries[0].Return.Quantity.Value), port.Asked);
        Assert.Equal(["Rejected", LogisticsSalesReturnCreditStatusesV1.NoDocument], answered.Items.Select(item => item.SalesReturnStatus));
        Assert.False(answered.HasMore);

        var unread = await Service(null).ListUncreditedEntriesAsync();
        Assert.Equal(3, unread.Items.Count);
        Assert.All(unread.Items, item => Assert.Equal(LogisticsSalesReturnCreditStatusesV1.Unknown, item.SalesReturnStatus));
    }

    // KT-16 / SAT-D554: 1000 came in, 700 were accepted and 300 went back. The credit due is 700, so the entry closes when it is given.
    [Fact]
    public async Task Only_accepted_goods_wait_for_a_credit_and_every_entry_of_the_shipment_counts_also_beyond_the_page()
    {
        static CustomerReturn Entered(Guid? shipment = null, Guid? unit = null)
        {
            var item = CustomerReturn.Request(Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), shipment ?? Guid.NewGuid(),
                Guid.NewGuid(), Guid.NewGuid(), unit ?? Guid.NewGuid(), Quantity.Positive(1000m, QuantityUnit.Kilogram),
                Quantity.Positive(2000m, QuantityUnit.Kilogram), "return", "requester", DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
            item.Approve(1, "approver", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
            return item;
        }

        var partly = Entered();
        var second = Entered(partly.SourceShipmentId, partly.UnitId);
        var (waiting, refused, sentBack, noRecord) = (Entered(), Entered(), Entered(), Entered());
        var entries = new[] { partly, waiting, refused, sentBack, noRecord }
            .Select(item => new CustomerReturnEntryV1(item, Guid.NewGuid(), Guid.NewGuid())).ToArray();
        var stock = new Dictionary<Guid, LogisticsReturnedStockV1>
        {
            [partly.Id] = new(700m, 0m, 0m), [second.Id] = new(50m, 0m, 0m), [waiting.Id] = new(400m, 600m, 0m),
            [refused.Id] = new(0m, 0m, 1000m), [sentBack.Id] = new(0m, 0m, 0m),
        };
        var key = new LogisticsSalesReturnCreditKeyV1(partly.SourceShipmentId, entries[0].ProductId, partly.UnitId);
        var state = new FaultState();

        var port = new FakeCredits(new Dictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1> { [key] = new("Finalized", true) });
        var listed = await UncreditedService(state, entries, port, new FakeReturnedStock(stock), [second]).ListUncreditedEntriesAsync();
        Assert.Contains(new LogisticsSalesReturnCreditQueryV1(key.ShipmentId, key.ProductId, key.UnitId, 750m), port.Asked);
        Assert.Equal([(waiting.Id, LogisticsSalesReturnCreditStatusesV1.AwaitingInspection), (refused.Id, LogisticsSalesReturnCreditStatusesV1.RejectedGoods),
            (noRecord.Id, LogisticsSalesReturnCreditStatusesV1.Unknown)], listed.Items.Select(item => (item.CustomerReturnId, item.SalesReturnStatus)));

        // Goods of a subcontract delivery: Sales is not asked and no missing sales document is claimed.
        var noAnswer = new FakeCredits(new Dictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1>());
        var processed = await UncreditedService(state, [entries[0] with { IsSubcontractDelivery = true }], noAnswer, new FakeReturnedStock(stock)).ListUncreditedEntriesAsync();
        Assert.Equal(LogisticsSalesReturnCreditStatusesV1.SubcontractDelivery, Assert.Single(processed.Items).SalesReturnStatus);
        Assert.Empty(noAnswer.Asked);

        // An entry beyond the page without a stock record leaves the total unknown: Sales is not asked with a smaller one.
        stock.Remove(second.Id);
        var unasked = new FakeCredits(new Dictionary<LogisticsSalesReturnCreditKeyV1, LogisticsSalesReturnCreditV1> { [key] = new("Finalized", true) });
        var incomplete = await UncreditedService(state, entries, unasked, new FakeReturnedStock(stock), [second]).ListUncreditedEntriesAsync();
        Assert.DoesNotContain(unasked.Asked, query => query.ShipmentId == key.ShipmentId);
        Assert.Equal(LogisticsSalesReturnCreditStatusesV1.Unknown, incomplete.Items[0].SalesReturnStatus);

        // Unreadable stock lists everything as unknown.
        var unread = await UncreditedService(state, entries, port, new FakeReturnedStock(null)).ListUncreditedEntriesAsync();
        Assert.Equal(5, unread.Items.Count);
        Assert.All(unread.Items, item => Assert.Equal(LogisticsSalesReturnCreditStatusesV1.Unknown, item.SalesReturnStatus));
    }

    private sealed class FakeReturnedStock(IReadOnlyDictionary<Guid, LogisticsReturnedStockV1>? answer) : ILogisticsReturnedStockReadPortV1
    {
        public Task<IReadOnlyDictionary<Guid, LogisticsReturnedStockV1>?> ReadAsync(Guid companyId, IReadOnlyCollection<CustomerReturn> returns,
            CancellationToken cancellationToken = default) => Task.FromResult(answer);
    }

    private static LogisticsCustomerReturnService UncreditedService(FaultState state, IReadOnlyList<CustomerReturnEntryV1> entries,
        ILogisticsSalesReturnCreditReadPortV1? credits, ILogisticsReturnedStockReadPortV1? stock, IReadOnlyList<CustomerReturn>? beyondPage = null) =>
        new(new FakeScope(state), new FakeSource(), new FakeStore(state) { Entered = entries, BeyondPage = beyondPage ?? [] },
            new FakeRunner(state, new FakeStock(state)),
            new(LogisticsPermissionManifestV1.CustomerReturnsRequest, LogisticsPermissionManifestV1.CustomerReturnsDecision,
                LogisticsPermissionManifestV1.CustomerReturnsRead, ErpPermissions.InventoryPhysicalAllocationWrite),
            new FixedCorrelation(), TimeProvider.System, salesCredits: credits, returnedStock: stock);

    [Fact]
    public async Task A_refused_return_stays_listed_with_its_reason_place_and_person()
    {
        var rejected = PendingReturn();
        rejected.Reject(1, "approver", DateTimeOffset.UtcNow, "SENTETIK neden", "SENTETIK raf", "SENTETIK sorumlu");
        var state = new FaultState();
        var store = new FakeStore(state) { Held = [new(rejected, Guid.NewGuid(), Guid.NewGuid())] };
        var service = CreateService(new FakeScope(state), store, new FakeRunner(state, new FakeStock(state)), new FakeSource());

        var missing = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            service.RejectAsync(Guid.NewGuid(), new RejectCustomerReturnV1("1", "SENTETIK", new string('r', 201), "SENTETIK"), Metadata()));
        var noPlace = await Assert.ThrowsAsync<LogisticsCustomerReturnServiceException>(() =>
            service.RejectAsync(Guid.NewGuid(), new RejectCustomerReturnV1("1", "SENTETIK"), Metadata()));
        var held = Assert.Single((await service.ListUncreditedEntriesAsync()).Held);

        Assert.Equal((422, "heldLocation"), (missing.Status, string.Join(",", missing.Errors.Select(error => error.Field))));
        Assert.Equal((422, LogisticsCustomerReturnCodesV1.HeldPlaceRequired, "heldLocation,heldResponsible"),
            (noPlace.Status, noPlace.Code, string.Join(",", noPlace.Errors.Select(error => error.Field))));
        Assert.Equal(("Rejected", "SENTETIK raf", "SENTETIK neden", "SENTETIK sorumlu"),
            (held.Status, held.HeldLocation, held.RejectionReason, held.HeldResponsible));
    }

    private static LogisticsCustomerReturnService CreateService(
        ILogisticsCustomerReturnScopeV1 scope,
        ILogisticsCustomerReturnStoreV1 store,
        ILogisticsCustomerReturnTransactionRunnerV1 runner,
        ILogisticsCustomerReturnSourceReadV1 source,
        LogisticsRecordVisibilityV1? visibility = null) =>
        new(scope, source, store, runner,
            new(LogisticsPermissionManifestV1.CustomerReturnsRequest,
                LogisticsPermissionManifestV1.CustomerReturnsDecision,
                LogisticsPermissionManifestV1.CustomerReturnsRead,
                ErpPermissions.InventoryPhysicalAllocationWrite),
            new FixedCorrelation(), TimeProvider.System, visibility);

    private static LogisticsCommandMetadata Metadata() =>
        new("fault-key", "fault-correlation", null, DateTimeOffset.UtcNow);

    private static CustomerReturn PendingReturn() => CustomerReturn.Request(
        Guid.NewGuid(), Company, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Quantity.Positive(10m, QuantityUnit.Kilogram),
        Quantity.Positive(20m, QuantityUnit.Kilogram), "return", "requester",
        DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);

    private static LogisticsCustomerReturnSourceV1 Source(QuantityUnit unit) => new(
        Company, Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Quantity.Positive(20m, unit));

    private static readonly Guid Company = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private sealed class FaultState
    {
        public bool Faulted { get; set; }
        public bool RollbackObserved { get; set; }
    }

    private sealed class FakeScope(FaultState state, string? deniedPermissionAfterRollback = null)
        : ILogisticsCustomerReturnScopeV1
    {
        public int FaultChecks { get; private set; }
        public List<(Guid CompanyId, string ActorId, string Permission)> AfterRollbackChecks { get; } = [];

        public Task<LogisticsCustomerReturnScopeV1> RequireAsync(
            string permission,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new LogisticsCustomerReturnScopeV1(Company, "approver", ["ROLE-A"]));

        public Task RequireStillAsync(
            LogisticsCustomerReturnScopeV1 scope,
            string permission,
            CancellationToken cancellationToken = default)
        {
            if (!state.Faulted)
            {
                return Task.CompletedTask;
            }

            FaultChecks++;
            Assert.True(state.RollbackObserved);
            AfterRollbackChecks.Add((scope.CompanyId, scope.ActorId, permission));
            if (deniedPermissionAfterRollback is null
                || string.Equals(permission, deniedPermissionAfterRollback, StringComparison.Ordinal))
            {
                throw new LogisticsCustomerReturnServiceException(403, "access_denied");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class FakeRunner(FaultState state, ILogisticsCustomerReturnStockV1 stock)
        : ILogisticsCustomerReturnTransactionRunnerV1
    {
        public async Task<T> ExecuteLogisticsAsync<T>(Guid companyId, Func<CancellationToken, Task<T>> work,
            Func<CancellationToken, Task> beforeCommit, CancellationToken cancellationToken = default)
        {
            try
            {
                var result = await work(cancellationToken);
                await beforeCommit(cancellationToken);
                return result;
            }
            catch
            {
                state.RollbackObserved = true;
                throw;
            }
        }

        public async Task<T> ExecuteApprovalAsync<T>(Guid companyId,
            Func<ILogisticsCustomerReturnStockV1, CancellationToken, Task<T>> work,
            Func<ILogisticsCustomerReturnStockV1, CancellationToken, Task> beforeCommit,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var result = await work(stock, cancellationToken);
                await beforeCommit(stock, cancellationToken);
                return result;
            }
            catch
            {
                state.RollbackObserved = true;
                throw;
            }
        }
    }

    private sealed class FakeStock(FaultState state) : ILogisticsCustomerReturnStockV1
    {
        public LogisticsCustomerReturnStockRequestV1? CapturedRequest { get; private set; }
        public Exception? StageFault { get; init; }
        public int StageCalls { get; private set; }

        public Task<LogisticsCustomerReturnStockResultV1> StageAsync(
            LogisticsCustomerReturnStockRequestV1 request,
            LogisticsWriteEnvelope envelope,
            CancellationToken cancellationToken = default)
        {
            StageCalls++;
            CapturedRequest = request;
            if (StageFault is not null)
            {
                state.Faulted = true;
                return Task.FromException<LogisticsCustomerReturnStockResultV1>(StageFault);
            }

            throw new NotSupportedException();
        }

        public Task RequireStillAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeSource(
        CustomerReturn? pending = null,
        LogisticsCustomerReturnSourceV1? response = null) : ILogisticsCustomerReturnSourceReadV1
    {
        public Task<LogisticsCustomerReturnSourceV1?> FindDeliveryAsync(
            Guid instructionId,
            Guid lineId,
            Guid deliveryId,
            CancellationToken cancellationToken = default)
        {
            if (response is not null)
            {
                return Task.FromResult<LogisticsCustomerReturnSourceV1?>(response);
            }

            if (pending is null)
            {
                return Task.FromResult<LogisticsCustomerReturnSourceV1?>(null);
            }

            return Task.FromResult<LogisticsCustomerReturnSourceV1?>(new(
                pending.CompanyId, pending.LoadingInstructionId, 1, pending.LoadingInstructionLineId,
                pending.SourceDeliveryId, pending.SourceShipmentId, pending.SourceOrderId,
                pending.SourceOrderLineId, pending.UnitId, pending.SourceDeliveredQuantity));
        }
    }

    private sealed class FakeStore(FaultState state) : ILogisticsCustomerReturnStoreV1
    {
        public Task<CustomerReturnStoreResultV1> StoreWeighingAsync(LogisticsWriteEnvelope envelope, string requestHash,
            CustomerReturn customerReturn, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomerReturnStoreResultV1(customerReturn, LogisticsWriteOutcome.Recorded, envelope.CorrelationId));
        public Exception? ReplayFault { get; init; }
        public CustomerReturn? Pending { get; init; }
        public int StoreDecisionCalls { get; private set; }
        public int StoreRequestCalls { get; private set; }
        public int RecordRefusalCalls { get; private set; }

        public Task<CustomerReturnReplayV1?> FindReplayAsync(LogisticsWriteEnvelope envelope, string requestHash,
            string command, CancellationToken cancellationToken = default)
        {
            if (ReplayFault is not null)
            {
                state.Faulted = true;
                return Task.FromException<CustomerReturnReplayV1?>(ReplayFault);
            }

            return Task.FromResult<CustomerReturnReplayV1?>(null);
        }

        public Task<CustomerReturn?> FindAsync(Guid customerReturnId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Pending);

        public IReadOnlyList<CustomerReturnEntryV1> Entered { get; init; } = [];

        /// <summary>Entered returns of the page's shipments that lie beyond the page.</summary>
        public IReadOnlyList<CustomerReturn> BeyondPage { get; init; } = [];

        public Task<IReadOnlyList<CustomerReturn>> ListByShipmentsAsync(IReadOnlyCollection<Guid> sourceShipmentIds,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<CustomerReturn>>(
                [.. Entered.Select(entry => entry.Return).Concat(BeyondPage).Where(item => sourceShipmentIds.Contains(item.SourceShipmentId))]);

        public Task<IReadOnlyList<CustomerReturnEntryV1>> ListEnteredAsync(int take, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CustomerReturnEntryV1>>([.. Entered.Take(take)]);

        public IReadOnlyList<CustomerReturnEntryV1> Held { get; init; } = [];

        public Task<IReadOnlyList<CustomerReturnEntryV1>> ListHeldAsync(int take, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CustomerReturnEntryV1>>([.. Held.Take(take)]);

        public Task<IReadOnlyList<CustomerReturn>> ListOrderReturnsAsync(
            Guid salesOrderId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CustomerReturn>>([]);

        public Task<Quantity> SumApprovedForDeliveryAsync(Guid sourceDeliveryId, QuantityUnit unit,
            CancellationToken cancellationToken = default) => Task.FromResult(Quantity.Zero(unit));

        public Task<CustomerReturnStoreResultV1> StoreDecisionAsync(LogisticsWriteEnvelope envelope,
            string requestHash, string command, CustomerReturn customerReturn,
            CancellationToken cancellationToken = default)
        {
            StoreDecisionCalls++;
            throw new NotSupportedException();
        }

        public Task<CustomerReturnReplayStoreResultV1> RecordRefusalAsync(LogisticsWriteEnvelope envelope,
            string requestHash, string command, CustomerReturnTerminalRefusalV1 refusal,
            CancellationToken cancellationToken = default)
        {
            RecordRefusalCalls++;
            throw new NotSupportedException();
        }

        public Task<CustomerReturnStoreResultV1> StoreRequestAsync(LogisticsWriteEnvelope envelope,
            string requestHash, CustomerReturn customerReturn,
            CancellationToken cancellationToken = default)
        {
            StoreRequestCalls++;
            return Task.FromResult(new CustomerReturnStoreResultV1(
                customerReturn,
                LogisticsWriteOutcome.Recorded,
                envelope.CorrelationId));
        }
    }

    private sealed class FixedCorrelation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "fault-correlation";
        public string? CausationId => null;
        public string SourceChannel => "Test";
        public string? ClientIpAddress => "127.0.0.1";
        public string? UserAgent => "SENTETIK-test";

        public void Set(string correlationId, string? causationId, string sourceChannel,
            string? clientIpAddress, string? userAgent)
        {
        }
    }
}
