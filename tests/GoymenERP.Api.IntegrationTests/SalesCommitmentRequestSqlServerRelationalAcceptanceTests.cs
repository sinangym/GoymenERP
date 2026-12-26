using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S24 against a REAL SQL
/// Server and the REAL host composition — every Sales store is resolved from a host DI scope, so the sales order line lock binder
/// is the registered one. SENTETIK / NOT_ENV: a fresh database per fact, synthetic identities only.
/// <list type="bullet">
/// <item>R18: CK_ContractAllocationRevisions_Facts accepts the 6 valid and refuses the 11 invalid approval-evidence rows (547),
/// every other column valid.</item>
/// <item>S5: a refused shipment request leaves the order row (and its RowVersion) untouched and records the key's answer.</item>
/// <item>S16: a request of 18 t and a share decrease 20 → 10 t of the same line, both decided on the same stale reads, never both
/// commit: the second writer waits for the line lock, re-reads the counter ledger and refuses (409 concurrent change).</item>
/// </list>
/// </summary>
public sealed partial class SalesCommitmentRequestSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Company = TestCompanyIds.CompanyA;
    private static readonly DateOnly Day = new(2026, 12, 20);
    private static readonly DateOnly From = new(2026, 9, 1);
    private static readonly DateTimeOffset T0 = new(2026, 12, 20, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly Guid Currency = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f11");
    private static readonly Guid MoneyProfile = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f12");
    private static readonly Guid KgUnit = SettingsUnitIdentitiesV1.Kilogram;
    private static readonly Guid KgProfile = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f13");
    private static readonly Guid Product = Guid.Parse("5a1e0f24-7c3b-4d8e-9fa0-1b2c3d4e5f14");
    private const string Preparer = "SENTETIK-s24-preparer";
    private const string Approver = "SENTETIK-s24-approver";
    private const string Seller = "SENTETIK-s24-seller";

    /// <summary>The shipment request service's write name (the store records it in the envelope only).</summary>
    private const string RequestPermission = SalesPermissionManifestV1.OrdersDeliveryScheduleWrite;

    private static readonly SalesDraftStateAudit Audit = new("sales.s24.synthetic.v1", "S24", "SENTETIK S24");

    [SqlServerFact]
    public async Task R18_the_allocation_revision_facts_constraint_accepts_six_valid_and_refuses_eleven_invalid_evidence_rows_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var contractId = await run.ActiveCommitmentAsync(Guid.NewGuid(), Guid.NewGuid(), "r18");

        // (name, accepted, revision, quantity, delta, change, recordedBy, coveredRevision, coveredApprover)
        (string Name, bool Accepted, int Revision, decimal Quantity, decimal Delta, int Change, string RecordedBy, int? Covered, string? Approver)[] cases =
        [
            ("bind, revision 0, independent approver", true, 1, 20m, 20m, 1, Seller, 0, Approver),
            ("increase 20 -> 22 under the new approval", true, 2, 22m, 2m, 2, Seller, 1, Approver),
            ("re-bind by revision after a withdrawal", true, 4, 5m, 5m, 2, Seller, 1, Approver),
            ("decrease 22 -> 21, no evidence", true, 3, 21m, -1m, 2, Seller, null, null),
            ("withdrawal to 0, no evidence", true, 3, 0m, -22m, 3, Seller, null, null),
            ("release, no evidence", true, 3, 15m, -7m, 4, "SENTETIK-s24-planner", null, null),
            ("bind without either evidence", false, 1, 20m, 20m, 1, Seller, null, null),
            ("increase without either evidence", false, 2, 22m, 2m, 2, Seller, null, null),
            ("increase with the revision only", false, 2, 22m, 2m, 2, Seller, 1, null),
            ("increase with the approver only", false, 2, 22m, 2m, 2, Seller, null, Approver),
            ("increase with a blank approver", false, 2, 22m, 2m, 2, Seller, 1, ""),
            ("increase with a whitespace approver", false, 2, 22m, 2m, 2, Seller, 1, "   "),
            ("increase with a negative order revision", false, 2, 22m, 2m, 2, Seller, -1, Approver),
            ("increase approved by the actor", false, 2, 22m, 2m, 2, Seller, 1, Seller),
            ("decrease carrying the old evidence", false, 3, 21m, -1m, 2, Seller, 1, Approver),
            ("decrease carrying the revision only", false, 3, 21m, -1m, 2, Seller, 1, null),
            ("release carrying the approver only", false, 3, 15m, -7m, 4, "SENTETIK-s24-planner", null, Approver),
        ];
        Assert.Equal((6, 11), (cases.Count(item => item.Accepted), cases.Count(item => !item.Accepted)));

        // Review P1-1: UX_ContractAllocationRevisions_Sequence (CompanyId, ContractId, Sequence) is unique — every row of this one
        // contract takes its own sequence, so 547 can only come from the evidence rule.
        foreach (var (item, index) in cases.Select((item, index) => (item, index)))
        {
            var insert = () => run.ScalarAsync<int>(
                "INSERT INTO [sales].[ContractAllocationRevisions] ([CompanyId],[AllocationId],[Revision],[Sequence],[ContractId],[OrderId],"
                + "[OrderLineId],[ProductId],[Quantity],[Delta],[Change],[RecordedBy],[RecordedAtUtc],[Reason],[CoveredByOrderRevision],"
                + "[CoveredByApprover],[CorrelationId]) VALUES (@company,NEWID(),@revision,@sequence,@contract,NEWID(),NEWID(),@product,"
                + "@quantity,@delta,@change,@recordedBy,SYSDATETIMEOFFSET(),N'SENTETIK',@covered,@approver,N'SENTETIK-s24'); SELECT 1",
                ("@company", Company), ("@revision", item.Revision), ("@sequence", index + 1), ("@contract", contractId), ("@product", Product),
                ("@quantity", item.Quantity), ("@delta", item.Delta), ("@change", item.Change), ("@recordedBy", item.RecordedBy),
                ("@covered", (object?)item.Covered ?? DBNull.Value), ("@approver", (object?)item.Approver ?? DBNull.Value));
            if (item.Accepted)
            {
                Assert.Equal(1, await insert());
            }
            else
            {
                var refused = await Assert.ThrowsAsync<SqlException>(insert);
                Assert.True(refused.Number == 547, $"{item.Name}: expected 547, got {refused.Number}");
            }
        }
    }

    [SqlServerFact]
    public async Task S5_a_refused_shipment_request_leaves_the_order_row_version_unchanged_and_records_the_keys_answer_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var draft = await run.ApprovedDraftAsync("s5", Guid.NewGuid(), Guid.NewGuid(), "10");
        var line = Assert.Single(draft.Lines);
        var rowVersion = await run.RowVersionAsync(draft.Id);
        var envelope = run.Envelope("s5-request", Seller, RequestPermission);

        await using (var scope = run.Scope())
        {
            var store = scope.Store;
            Assert.True(store.HasSalesLineLocks);
            var refused = await Assert.ThrowsAsync<SalesRuleException>(() => store.ChangeShipmentRequestsAsync(envelope, Hash("s5"),
                SalesShipmentRequestCommands.RequestV1, draft.Id, line.Id, KgUnit,
                (_, _) => throw new SalesRuleException(SalesRuleCodes.ShipmentRequestExceedsLine, "SENTETIK above the line"), Audit,
                new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line.Id, null)));
            Assert.Equal(SalesRuleCodes.ShipmentRequestExceedsLine, refused.Code);
            await store.RecordShipmentRequestRefusalAsync(envelope, Hash("s5"), SalesShipmentRequestCommands.RequestV1, line.Id,
                new SalesDraftTerminalRefusal(422, "sales_shipment_request_exceeds_line", [new("quantity", refused.Code)]));
        }

        Assert.Equal(rowVersion, await run.RowVersionAsync(draft.Id));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [sales].[ShipmentRequestAttempts] WHERE [OrderLineId] = @line AND [Outcome] = 2", ("@line", line.Id)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [sales].[ShipmentRequestLedgers] WHERE [OrderLineId] = @line", ("@line", line.Id)));
    }

    [SqlServerFact]
    public async Task S16_a_request_and_a_share_decrease_of_the_same_line_on_stale_reads_never_both_commit_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var party = Guid.NewGuid();
        var account = Guid.NewGuid();
        var draft = await run.ApprovedDraftAsync("s16", party, account, "30");
        var line = Assert.Single(draft.Lines);
        var contractId = await run.ActiveCommitmentAsync(party, account, "s16");
        var allocation = Guid.NewGuid();
        await using (var scope = run.Scope())
        {
            var bound = await scope.Store.ChangeCommitmentAsync(run.Envelope("s16-bind", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash("s16-bind"), SalesContractCommitmentCommands.BindV1, contractId,
                (commitment, now) => commitment.Bind(1, allocation, SalesContractBindableLine.Of(draft, line.Id)!, 20m, Seller, now), Audit,
                requestFences: [new SalesShipmentRequestLedgerFence(line.Id, null)]);
            Assert.Equal(20m, bound!.Commitment.AllocatedQuantity);
        }

        // Both decided on the same reads: no request yet, the share is 20 t.
        var requestLine = SalesShipmentRequestLine.Of(draft, line.Id)! with { DeterminedQuantity = 20m };
        var decreaseLine = SalesContractBindableLine.Of(draft, line.Id)!;
        await using var requestScope = run.Scope();
        await using var decreaseScope = run.Scope();
        var request = Outcome(() => requestScope.Store.ChangeShipmentRequestsAsync(
            run.Envelope("s16-request", Seller, RequestPermission), Hash("s16-request"),
            SalesShipmentRequestCommands.RequestV1, draft.Id, line.Id, KgUnit,
            (ledger, now) => ledger.Request(0, Guid.NewGuid(), requestLine, 18m, Day, null, 0m, Seller, now), Audit,
            new SalesOrderVersionFence(draft.Id, draft.Version), default, new SalesDeterminationFence(line.Id, 20m)));
        var decrease = Outcome(() => decreaseScope.Store.ChangeCommitmentAsync(
            run.Envelope("s16-decrease", Seller, SalesPermissionManifestV1.ContractsWrite), Hash("s16-decrease"),
            SalesContractCommitmentCommands.ReviseV1, contractId,
            (commitment, now) => commitment.Revise(2, allocation, decreaseLine, 10m, Seller, null, now), Audit,
            requestFences: [new SalesShipmentRequestLedgerFence(line.Id, null)]));
        var outcomes = await Task.WhenAll(request, decrease);

        Assert.Equal(1, outcomes.Count(ok => ok));
        var requested = await run.ScalarAsync<decimal?>(
            "SELECT [RequestedQuantity] FROM [sales].[ShipmentRequestLedgers] WHERE [OrderLineId] = @line", ("@line", line.Id)) ?? 0m;
        var determined = await run.ScalarAsync<decimal>(
            "SELECT TOP (1) [Quantity] FROM [sales].[ContractAllocationRevisions] WHERE [OrderLineId] = @line ORDER BY [Revision] DESC",
            ("@line", line.Id));
        Assert.True(requested <= determined, $"open requests {requested} above the share {determined}");
        Assert.True((requested, determined) is (18m, 20m) or (0m, 10m));
    }

    [SqlServerFact]
    public async Task S3_S2_a_request_decided_before_a_quantity_revision_opened_is_refused_and_the_changed_line_takes_no_new_request_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync("s3", Guid.NewGuid(), Guid.NewGuid(), "30");
        var line = Assert.Single(approved.Lines);
        var stale = SalesShipmentRequestLine.Of(approved, line.Id)!;
        Assert.True(stale.IsOpen);

        // S3: the revision opens (30 -> 25 t) before the request decided on the approved version saves.
        SalesOrderDraft revised;
        await using (var scope = run.Scope())
        {
            revised = (await scope.Store.ReviseDraftQuantityAsync(run.Envelope("s3-revise", Preparer, SalesPermissionManifestV1.OrdersQuantityWrite),
                Hash("s3-revise"), SalesDraftCommands.ReviseQuantityV1, approved.Id,
                (draft, now) => draft.ReviseQuantities(approved.Version, [new LineQuantityInput(line.Id, "25", 25m)], Preparer,
                    "SENTETIK azaltma", now), Audit, (_, _) => Task.CompletedTask))!.Draft;
        }

        await using (var scope = run.Scope())
        {
            var refused = await Assert.ThrowsAsync<SalesDraftStoreException>(() => scope.Store.ChangeShipmentRequestsAsync(
                run.Envelope("s3-request", Seller, RequestPermission), Hash("s3-request"), SalesShipmentRequestCommands.RequestV1,
                approved.Id, line.Id, KgUnit, (ledger, now) => ledger.Request(0, Guid.NewGuid(), stale, 28m, Day, null, 0m, Seller, now), Audit,
                new SalesOrderVersionFence(approved.Id, approved.Version), default, new SalesDeterminationFence(line.Id, null)));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, refused.Code);
        }

        // S2: decided on the revised version, the changed line is held (AG-110 Option 3) — the domain refuses, nothing is written.
        var held = SalesShipmentRequestLine.Of(revised, line.Id)!;
        Assert.Equal(SalesShipmentRequestHold.LineRevisionPending, held.Hold);
        await using (var scope = run.Scope())
        {
            var rule = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Store.ChangeShipmentRequestsAsync(
                run.Envelope("s2-request", Seller, RequestPermission), Hash("s2-request"), SalesShipmentRequestCommands.RequestV1,
                approved.Id, line.Id, KgUnit, (ledger, now) => ledger.Request(0, Guid.NewGuid(), held, 5m, Day, null, 0m, Seller, now), Audit,
                new SalesOrderVersionFence(approved.Id, revised.Version), default, new SalesDeterminationFence(line.Id, null)));
            Assert.Equal(SalesRuleCodes.StateConflict, rule.Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM [sales].[ShipmentRequestLedgers] WHERE [OrderLineId] = @line", ("@line", line.Id)));
    }

    [SqlServerFact]
    public async Task S7_an_order_awaiting_customer_acceptance_takes_no_request_and_a_request_decided_before_the_acceptance_is_refused_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var approved = await run.ApprovedDraftAsync("s7", Guid.NewGuid(), Guid.NewGuid(), "30", customerAcceptanceRequired: true);
        var line = Assert.Single(approved.Lines);
        // R11: approved but never accepted by the customer — no revision is in force, the line is not open.
        Assert.Equal(SalesShipmentRequestHold.NotOpen, SalesShipmentRequestLine.Of(approved, line.Id)!.Hold);

        SalesOrderDraft accepted;
        await using (var scope = run.Scope())
        {
            accepted = (await scope.Store.UpdateDraftStateAsync(run.Envelope("s7-accept", Approver, SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord),
                Hash("s7-accept"), SalesDraftCommands.RecordCustomerAcceptanceV1, approved.Id,
                (draft, now) => draft.RecordCustomerAcceptance(approved.Version, Approver, now), Audit))!.Draft;
        }

        var open = SalesShipmentRequestLine.Of(accepted, line.Id)!;
        Assert.True(open.IsOpen);
        await using (var scope = run.Scope())
        {
            // Decided on the open line but fenced on the pre-acceptance version: the order moved, nothing is written.
            var refused = await Assert.ThrowsAsync<SalesDraftStoreException>(() => scope.Store.ChangeShipmentRequestsAsync(
                run.Envelope("s7-stale", Seller, RequestPermission), Hash("s7-stale"), SalesShipmentRequestCommands.RequestV1,
                approved.Id, line.Id, KgUnit, (ledger, now) => ledger.Request(0, Guid.NewGuid(), open, 10m, Day, null, 0m, Seller, now), Audit,
                new SalesOrderVersionFence(approved.Id, approved.Version), default, new SalesDeterminationFence(line.Id, null)));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, refused.Code);
        }

        await using (var scope = run.Scope())
        {
            var recorded = await scope.Store.ChangeShipmentRequestsAsync(run.Envelope("s7-fresh", Seller, RequestPermission), Hash("s7-fresh"),
                SalesShipmentRequestCommands.RequestV1, approved.Id, line.Id, KgUnit,
                (ledger, now) => ledger.Request(0, Guid.NewGuid(), open, 10m, Day, null, 0m, Seller, now), Audit,
                new SalesOrderVersionFence(approved.Id, accepted.Version), default, new SalesDeterminationFence(line.Id, null));
            Assert.Equal(10m, recorded.Ledger.RequestedQuantity);
        }
    }

    /// <summary>True when the write committed; false when it refused as a concurrent change (anything else fails the fact).</summary>
    private static async Task<bool> Outcome(Func<Task> write)
    {
        try
        {
            await write();
            return true;
        }
        catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.ConcurrentChange)
        {
            return false;
        }
    }

    private static string Hash(string seed) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(seed)));

    private static MoneyProfileSnapshot Money() =>
        new(Company, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);

    private static SalesOrderDraft Draft(string documentNo, Guid party, Guid account, string quantity, bool customerAcceptanceRequired = false)
    {
        var header = new SalesDraftHeader(party, account, Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30);
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, documentNo, header, Money(), T0, customerAcceptanceRequired);
        var unit = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
        var binding = new UnitBindingSnapshot(Company, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Product, "7", "GDC-S24", "Sentetik bant", Day, binding, binding, binding);
        draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(), product, unit, quantity,
            decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), Day.AddDays(3)), T0);
        return draft;
    }

    private sealed class StoreScope(IServiceScope scope) : IAsyncDisposable
    {
        public SalesStore Store { get; } = scope.ServiceProvider.GetRequiredService<SalesStore>();

        public ValueTask DisposeAsync()
        {
            scope.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }

        public string Correlation { get; } = $"sales-s24-{Guid.NewGuid():N}";

        /// <param name="configureServices">A test-only composition added to the real host (e.g. the bağlantı registration that the
        /// UX sales-wiring branch adds to the host on the train); null = the host exactly as composed.</param>
        public static async Task<Run> StartAsync(Action<IServiceCollection>? configureServices = null)
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString, configureServices);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            return run;
        }

        /// <summary>A Sales store of company A resolved from a host DI scope (the registered line lock binder included).</summary>
        public StoreScope Scope()
        {
            var scope = Factory.Services.CreateScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(Company);
            return new StoreScope(scope);
        }

        public SalesDraftWriteEnvelope Envelope(string key, string actor, string permission) =>
            new(actor, permission, ["SENTETIK-SALES"], Correlation, null, key, "Web", "127.0.0.1", "SENTETIK-agent");

        /// <summary>Soru 11: a one-line kg order of company A in Preparing, stored without a price (not submitted).</summary>
        public async Task<SalesOrderDraft> PreparingDraftAsync(string key, Guid party, Guid account, string quantity)
        {
            await using var scope = Scope();
            return (await scope.Store.StoreDraftAsync(Envelope($"{key}-create", Preparer, SalesPermissionManifestV1.DraftsCreate),
                Hash($"{key}-create"), documentNo => Draft(documentNo, party, account, quantity, false))).Draft;
        }

        /// <summary>A one-line kg order of company A for the given customer, submitted and approved by another person.</summary>
        public async Task<SalesOrderDraft> ApprovedDraftAsync(string key, Guid party, Guid account, string quantity,
            bool customerAcceptanceRequired = false)
        {
            await using var scope = Scope();
            var draft = (await scope.Store.StoreDraftAsync(Envelope($"{key}-create", Preparer, SalesPermissionManifestV1.DraftsCreate),
                Hash($"{key}-create"), documentNo => Draft(documentNo, party, account, quantity, customerAcceptanceRequired))).Draft;
            var submitted = await scope.Store.UpdateDraftStateAsync(Envelope($"{key}-submit", Preparer, SalesPermissionManifestV1.DraftsCreate),
                Hash($"{key}-submit"), SalesDraftCommands.SubmitV1, draft.Id, (d, now) => d.Submit(draft.Version, Preparer, now), Audit);
            var approved = await scope.Store.UpdateDraftStateAsync(Envelope($"{key}-approve", Approver, SalesPermissionManifestV1.OrdersApprove),
                Hash($"{key}-approve"), SalesDraftCommands.ApproveV1, draft.Id,
                (d, now) => d.Approve(submitted!.Draft.Version, Approver, now), Audit);
            return approved!.Draft;
        }

        /// <summary>An active contract of company A for the customer with a 100 t (kg unit) bağlantı, through the real store.</summary>
        public async Task<Guid> ActiveCommitmentAsync(Guid party, Guid account, string key)
        {
            await using var scope = Scope();
            var contract = (await scope.Store.StoreContractAsync(Envelope($"{key}-contract", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash($"{key}-contract"), (number, now) => SalesContract.Create(Guid.NewGuid(), Company, number, party, account, Money(),
                    new DateOnly(2026, 12, 1), null, [new SalesContractInstallmentInput(new DateOnly(2027, 1, 1), 1000m)], null, null, null,
                    Seller, now), Audit)).Contract;
            Assert.Equal(SalesContractState.Active, contract.State);
            var stored = await scope.Store.StoreCommitmentAsync(Envelope($"{key}-commitment", Seller, SalesPermissionManifestV1.ContractsWrite),
                Hash($"{key}-commitment"), SalesContractCommitment.Create(contract, KgUnit, 100m, Seller, T0), Audit);
            return stored.Commitment.ContractId;
        }

        public async Task<long> RowVersionAsync(Guid draftId) =>
            await ScalarAsync<long>("SELECT CAST([RowVersion] AS bigint) FROM [sales].[Drafts] WHERE [Id] = @id", ("@id", draftId));

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value);
            }

            var result = await command.ExecuteScalarAsync();
            return result is null or DBNull ? default! : (T)result;
        }

        public async ValueTask DisposeAsync()
        {
            await Factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{Factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{Factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{Factory.DatabaseName}];
                END;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }
}
