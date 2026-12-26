using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080 bridge over real SQL with Purchasing's REAL pending read (SENTETIK): the purchase invoice is Purchasing's own
/// (4 units, 160,000.00 net, 4,000.00 VAT, 2,000.00 withheld: 162,000.00 payable), Finance admits it under the same id,
/// one unit goes back (40,500.00 pending). The cap is Finance's (<c>FinanceSupplierReturnPaymentCap</c>) over the host's
/// bridge; the acceptance is Finance's real acceptance service behind the host authority measuring
/// <c>purchasing.supplier-return-invoices.finalize</c>.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string BridgePayable = "162000.00";
    private const string BridgePending = "40500.00";

    [SqlServerFact]
    public async Task AG080_bridge_reads_201_open_invoices_in_parts_of_200_and_one_failed_part_refuses()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var main = await BridgeInvoiceAsync(run);
        var others = new List<Guid>();
        for (var index = 0; index < 200; index++)
        {
            var light = await StoreLightInvoiceAsync(run);
            await AdmitBridgeAsync(run, light, "1.00");
            others.Add(light);
        }

        await using var scope = BridgeScope(run);
        var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var source = scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnSourcePortV1>();
        Assert.IsType<PurchasingFinanceSupplierReturnSourceV1>(source);
        Assert.Equal("FinanceSupplierReturnPendingBridgeV1",
            scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnPendingPortV1>().GetType().Name);

        // 200 × 1.00 with nothing pending + 162,000.00 less 40,500.00 pending = 121,700.00 usable on the account.
        var counted = new CountingSource(source);
        var bridge = new FinanceSupplierReturnPendingBridgeV1(counted, database);
        Assert.Null(await AccountAsync(database, bridge, "121700.00"));
        Assert.Equal([200, 1], counted.Parts);
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, (await AccountAsync(database, bridge, "121700.01"))?.Issue.Code);

        // The second part fails: the whole account answer is unavailable, never the first part alone.
        var failing = new FinanceSupplierReturnPendingBridgeV1(new CountingSource(source, failAt: 2), database);
        var refused = await AccountAsync(database, failing, "0.01");
        Assert.Equal((CommandOutcome.Unavailable, FinanceSupplierReturnPaymentCap.UnavailableCode),
            (refused?.Outcome, refused?.Issue.Code));
        Assert.Equal(201, others.Count + 1);
        Assert.Equal(main.Invoice.Id, (await PendingAsync(run, main.Invoice.Id)).InvoiceId);
    }

    [SqlServerFact]
    public async Task AG080_bridge_account_limit_is_the_same_for_199_200_201_500_and_1000_invoices_with_opening_debts_and_in_any_order()
    {
        // The pending return sits on the LAST invoice; three carried-over opening payables of 500.00 are never asked of Purchasing
        // (one unknown id would fail its whole part) but count as payable. Usable = (n − 1) × 1.00 + 121,500.00 + 1,500.00.
        foreach (var count in new[] { 199, 200, 201, 500, 1000 })
        {
            await using var run = await Run.StartAsync();
            await MigrateBridgeFinanceAsync(run);
            var ids = new List<Guid>();
            for (var index = 0; index < count - 1; index++)
            {
                var light = await StoreLightInvoiceAsync(run);
                await AdmitBridgeAsync(run, light, "1.00");
                ids.Add(light);
            }
            var main = await BridgeInvoiceAsync(run);
            ids.Add(main.Invoice.Id);
            await SeedOpeningPayablesAsync(run, "500.00", "500.00", "500.00");

            await using var scope = BridgeScope(run);
            var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var source = scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnSourcePortV1>();
            var counted = new CountingSource(source);
            var bridge = new FinanceSupplierReturnPendingBridgeV1(counted, database);
            var usable = (count - 1 + 121500 + 1500).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".00";
            var over = (count - 1 + 121500 + 1500).ToString(System.Globalization.CultureInfo.InvariantCulture) + ".01";
            Assert.True(await AccountAsync(database, bridge, usable) is null, $"{count}: {usable} must pass");
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, (await AccountAsync(database, bridge, over))?.Issue.Code);
            var expectedParts = Enumerable.Range(0, (count + 199) / 200).Select(part => Math.Min(200, count - part * 200)).ToArray();
            Assert.Equal(expectedParts.Concat(expectedParts), counted.Parts);

            // The order of the asked list and the parts it falls into do not change any answer.
            var forward = await bridge.ReadAsync(CompanyA, ids, CancellationToken.None);
            var reversed = await bridge.ReadAsync(CompanyA, Enumerable.Reverse(ids).ToArray(), CancellationToken.None);
            Assert.True(forward.Available && reversed.Available);
            Assert.Equal(forward.Invoices.OrderBy(x => x.InvoiceId), reversed.Invoices.OrderBy(x => x.InvoiceId));
            Assert.True(FinanceExactDecimalText.Equal("40500", forward.Invoices.Single(x => x.InvoiceId == main.Invoice.Id).PendingPayable));
        }
    }

    /// <summary>SENTETIK carried-over payables of the bridge supplier account (opening kind, no Purchasing record).</summary>
    private static async Task SeedOpeningPayablesAsync(Run run, params string[] amounts)
    {
        var (company, collector) = BridgeCompany();
        await using var database = BridgeFinance(run, company, collector);
        var now = DateTimeOffset.UtcNow;
        // The rows hang on an existing source batch (the foreign key); their kind, not the batch, makes them opening debts.
        var batch = await database.OpenItems.Select(x => x.SourceBatchId).FirstAsync();
        foreach (var amount in amounts)
            database.OpenItems.Add(new FinanceOpenItemRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, SourceKind = FinanceOpenItemSourceKinds.OpeningPayableInvoice,
                Direction = FinanceOpenItemDirectionCodes.Payable, SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(),
                SourceVersion = "1", SourceBatchId = batch, SourceBatchVersion = "1", SourceBatchChecksum = new string('a', 64),
                PartyId = AcceptanceSupplier, CompanyAccountId = AcceptanceAccount, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira,
                OriginalAmountText = amount, OutstandingAmountText = amount, EconomicDate = new DateOnly(2025, 12, 31),
                LedgerOn = new DateOnly(2025, 12, 31), OpeningCutoffOn = new DateOnly(2025, 12, 31),
                DueOn = new DateOnly(2026, 1, 31), Status = FinanceOpenItemStatuses.Open, Version = 1, CreatedBy = "SENTETIK-opening",
                CreatedAtUtc = now, UpdatedBy = "SENTETIK-opening", UpdatedAtUtc = now,
            });
        await database.SaveChangesAsync();
    }

    [SqlServerFact]
    public async Task AG080_bridge_takes_a_half_done_acceptance_off_once_and_only_the_acceptance_ends_the_hold()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var main = await BridgeInvoiceAsync(run);
        Assert.Null(await InvoiceCapAsync(run, main, "121500.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "121500.01"));

        var document = await FinalizedReturnDocumentAsync(run, main);
        var waiting = await PendingAsync(run, main.Invoice.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 40500m, (Guid?)document),
            (waiting.State, waiting.PendingPayable, Assert.Single(waiting.Returns).ReturnInvoiceId));

        // A refused acceptance writes nothing and lifts nothing.
        var denied = await AcceptBridgeAsync(run, main, document, "denied", PermissionScope.Denied);
        Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        Assert.Null(await InvoiceCapAsync(run, main, "121500.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "121500.01"));

        // Finance accepted, Purchasing has not learned it yet (half done): the payable is 121,500.00 and the document still waits
        // in Purchasing's answer. Taken off once: 121,500.00 passes, 121,500.01 is refused, never the doubled 81,000.00.
        var asked = new List<string>();
        var accepted = await AcceptBridgeAsync(run, main, document, "accepted", Granted(asked));
        Assert.Equal(CommandOutcome.Succeeded, accepted.Outcome);
        Assert.Equal([ErpPermissions.PurchasingSupplierReturnInvoicesFinalize], asked.Distinct());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = 'finance.supplier-return-credits.accepted.v2'"
            + " AND PermissionCode = @permission", ("@permission", ErpPermissions.PurchasingSupplierReturnInvoicesFinalize)));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.Amount, (await PendingAsync(run, main.Invoice.Id)).State);
        Assert.Null(await InvoiceCapAsync(run, main, "121500.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "121500.01"));
        Assert.True((await AcceptBridgeAsync(run, main, document, "accepted", Granted([]))).IsReplay);
        Assert.Null(await InvoiceCapAsync(run, main, "121500.00"));

        // Purchasing learns of the acceptance: nothing waits any more and nothing is added back.
        await ReturnDocumentStepAsync(run, document, PurchaseSupplierReturnInvoiceCommandsV1.AcknowledgeFinance, "bridge-finance", run.Actor,
            (invoice, now) => invoice.AcknowledgeFinance(invoice.Version, document, now));
        Assert.Equal(PurchaseSupplierReturnPendingStatesV1.None, (await PendingAsync(run, main.Invoice.Id)).State);
        Assert.Null(await InvoiceCapAsync(run, main, "121500.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "121500.01"));
    }

    [SqlServerFact]
    public async Task AG080_bridge_holds_the_whole_billed_line_while_the_returned_quantity_is_unknown()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var main = await BridgeInvoiceAsync(run, quantityReturn: true);
        // SAT-D536: the line is bought by the kilogram, so 1.25 of the 4 billed went back and only their part is held.
        var known = await PendingAsync(run, main.Invoice.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 50625m), (known.State, known.PendingPayable));
        Assert.Null(await InvoiceCapAsync(run, main, "111375.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "111375.01"));

        // Bought by the piece, the same return tells no quantity: all the invoice billed is held, the amount itself is known.
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitIsKilogram = 0, UnitPrice = 40000, PriceUnitId = UnitId WHERE LineId = @line",
            ("@line", main.Returned.PurchaseOrderLineId));
        var pending = await PendingAsync(run, main.Invoice.Id);
        Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 162000m), (pending.State, pending.PendingPayable));
        Assert.Contains(PurchaseSupplierReturnHoldReasonsV1.QuantityUnknown, pending.HoldReasons!);

        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, main, "0.01"));
        await using var scope = BridgeScope(run);
        var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var refused = await AccountAsync(database, scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnPendingPortV1>(), "0.01");
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, refused?.Issue.Code);
    }

    [SqlServerFact]
    public async Task AG080_bridge_payment_racing_the_return_acceptance_never_pays_returned_goods()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);

        // Window 1: the acceptance lands between Purchasing's read and Finance's acceptance read. It is seen and taken off once,
        // and the payable read after it is already lowered: the cap is 121,500.00, exactly.
        Assert.Null(await WindowAsync(run, afterSource: true, "121500.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await WindowAsync(run, afterSource: true, "121500.01"));

        // Window 2: the acceptance lands between Finance's acceptance read and the payable read. The payable read last is already
        // lowered while the document still counts as pending: more is held back (81,000.00), never less.
        Assert.Null(await WindowAsync(run, afterSource: false, "81000.00"));
        Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await WindowAsync(run, afterSource: false, "81000.01"));

        // Serializable, under the supplier account lock: the acceptance starts right after the payment's pending read and waits
        // for the payment, which measures 121,500.00, settles it and commits. The acceptance then applies its 40,500.00 in full:
        // the invoice ends at exactly zero and nothing is due back. No kuruş of returned goods was paid.
        var fixture = await BridgeInvoiceAsync(run);
        var document = await FinalizedReturnDocumentAsync(run, fixture);
        Task<FinanceInvoiceAcceptanceResultV2>? acceptance = null;
        await using (var scope = BridgeScope(run))
        {
            var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var port = new HookedPort(new FinanceSupplierReturnPendingBridgeV1(
                scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnSourcePortV1>(), database), () =>
            {
                acceptance ??= Task.Run(() => AcceptBridgeAsync(run, fixture, document, "race", Granted([])));
                return Task.CompletedTask;
            });
            await using var transaction = await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var item = await database.OpenItems.AsNoTracking().SingleAsync(x => x.Id == fixture.OpenItemId);
            var over = await Assert.ThrowsAsync<FinanceAllocationPolicyException>(() => FinanceSupplierReturnPaymentCap.RequireAsync(database,
                port, CompanyA, item, "121500.01", CancellationToken.None, accountWide: true));
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, over.Code);
            await FinanceSupplierReturnPaymentCap.RequireAsync(database, port, CompanyA, item, "121500.00", CancellationToken.None,
                accountWide: true);
            // The payment's settlement of the installment (what its allocation writes), inside the same transaction.
            var stored = await database.OpenItems.SingleAsync(x => x.Id == fixture.OpenItemId);
            Assert.True(FinanceExactDecimalText.TryParseNonNegative(stored.OutstandingAmountText, out var outstanding));
            Assert.True(FinanceExactDecimalText.TryParseNonNegative("121500.00", out var paid));
            stored.OutstandingAmountText = outstanding.Subtract(paid).Text;
            await database.SaveChangesAsync();
            await Task.Delay(TimeSpan.FromSeconds(1));
            Assert.NotNull(acceptance);
            Assert.False(acceptance!.IsCompleted); // It waits for the payment's transaction.
            await transaction.CommitAsync();
        }

        var raced = await acceptance!;
        Assert.Equal(CommandOutcome.Succeeded, raced.Outcome);
        Assert.Equal(("40500.00", "0.00"), (Assert.Single(raced.Reductions).Amount, raced.DueFromSupplierAmount));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE Id = @id AND CAST(OutstandingAmountText AS decimal(19, 2)) = 0",
            ("@id", fixture.OpenItemId)));
    }

    private sealed record BridgeFixture(PurchaseIncomingInvoice Invoice, PurchaseSupplierReturnDraft Returned, Guid OpenItemId);

    /// <summary>Purchasing's invoice and one returned unit, then Finance's admission of the same invoice id.</summary>
    private static async Task<BridgeFixture> BridgeInvoiceAsync(Run run, bool quantityReturn = false)
    {
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 5m);
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 160000m, vat: 4000m, withholding: 2000m);
        var returned = await StoreRecordedReturnAsync(run, receipt, 1m, 1.25m, quantityReturn);
        await AcknowledgeOriginalAsync(run, invoice.Id);
        if (!quantityReturn)
            Assert.Equal((PurchaseSupplierReturnPendingStatesV1.Amount, 40500m),
                ((await PendingAsync(run, invoice.Id)).State, (await PendingAsync(run, invoice.Id)).PendingPayable));
        return new(invoice, returned, await AdmitBridgeAsync(run, invoice.Id, BridgePayable));
    }

    /// <summary>A recorded purchase invoice of the same supplier without any receipt: Purchasing answers None for it.</summary>
    private static async Task<Guid> StoreLightInvoiceAsync(Run run)
    {
        var id = Guid.NewGuid();
        var amounts = new PurchaseInvoiceAmounts(1m, 0m, 0m);
        var invoice = PurchaseIncomingInvoice.Record(id, CompanyA, AcceptanceSupplier, AcceptanceAccount, SettingsCurrencyIdentitiesV1.TurkishLira,
            SettingsCurrencyIdentitiesV1.TurkishLira, 2, 2, null,
            new(Guid.NewGuid(), 1, new string('b', 64), "SENTETIK-BRIDGE-" + id.ToString("N"), Guid.NewGuid(), Day), amounts, null,
            [new(Guid.NewGuid(), 1, AcceptanceProduct, AcceptanceUnit, 1m, "material", "resale", 20m, amounts, null)],
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, Day.AddDays(30), amounts.Payable, null)], run.Actor, AcceptanceTime);
        await using var scope = run.Store(CompanyA);
        var key = "bridge-light-" + id.ToString("N");
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope(key), Hash(key), _ => Task.CompletedTask);
        return id;
    }

    /// <summary>One returned unit billed back: created, approved by another person and finalised at the calculator's amounts.</summary>
    private static async Task<Guid> FinalizedReturnDocumentAsync(Run run, BridgeFixture fixture)
    {
        var id = Guid.NewGuid();
        var line = new PurchaseSupplierReturnInvoiceLineRequestV1(Guid.NewGuid(), 1, fixture.Invoice.Lines[0].Id,
            [new(fixture.Returned.ReturnId, fixture.Returned.ReturnLineId, 1m, 1.25m)]);
        await CreateReturnInvoiceAsync(run, id, fixture.Invoice.Id, line, "bridge-" + id.ToString("N"));
        var checker = Guid.NewGuid().ToString("D");
        await ReturnDocumentStepAsync(run, id, PurchaseSupplierReturnInvoiceCommandsV1.Approve, "bridge-approve-" + id.ToString("N"), checker,
            (invoice, now) => invoice.Approve(invoice.Version, checker, now));
        await ReturnDocumentStepAsync(run, id, PurchaseSupplierReturnInvoiceCommandsV1.Finalize, "bridge-finalize-" + id.ToString("N"), run.Actor,
            (invoice, now) => invoice.Finalize(invoice.Version, new("SENTETIK-KOPRU-" + id.ToString("N")[..8], new(2026, 12, 22), Guid.NewGuid()),
                [new(invoice.Lines[0].Id, 1m, new(40000m, 1000m, 500m))], run.Actor, now));
        return id;
    }

    private static async Task ReturnDocumentStepAsync(Run run, Guid document, string command, string key, string actor,
        Action<PurchaseSupplierReturnInvoice, DateTimeOffset> step)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IPurchaseSupplierReturnInvoiceStoreV1>().MutateAsync(document, command,
            run.Envelope(key, actor: actor), Hash(key), step, _ => Task.CompletedTask));
    }

    private static AsyncServiceScope BridgeScope(Run run)
    {
        var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        return scope;
    }

    /// <summary>The invoice cap of one installment through the host's bridge; null when the amount passes, else the refusal code.</summary>
    private static async Task<string?> InvoiceCapAsync(Run run, BridgeFixture fixture, string amount)
    {
        await using var scope = BridgeScope(run);
        var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var item = await database.OpenItems.AsNoTracking().SingleAsync(x => x.Id == fixture.OpenItemId);
        try
        {
            await FinanceSupplierReturnPaymentCap.RequireAsync(database, scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnPendingPortV1>(),
                CompanyA, item, amount, CancellationToken.None);
            return null;
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return exception.Code;
        }
    }

    /// <summary>
    /// One measurement with the acceptance landing inside the read, on a fresh invoice: after Purchasing's answer
    /// (<paramref name="afterSource"/>) or after Finance's acceptance read. Null when the amount passes, else the refusal code.
    /// </summary>
    private static async Task<string?> WindowAsync(Run run, bool afterSource, string amount)
    {
        var fixture = await BridgeInvoiceAsync(run);
        var document = await FinalizedReturnDocumentAsync(run, fixture);
        await using var scope = BridgeScope(run);
        var database = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var landed = false;
        async Task LandAsync()
        {
            if (landed) return;
            landed = true;
            Assert.Equal(CommandOutcome.Succeeded, (await AcceptBridgeAsync(run, fixture, document, "window", Granted([]))).Outcome);
        }
        var source = scope.ServiceProvider.GetRequiredService<IFinanceSupplierReturnSourcePortV1>();
        IFinanceSupplierReturnPendingPortV1 port = afterSource
            ? new FinanceSupplierReturnPendingBridgeV1(new HookedSource(source, LandAsync), database)
            : new HookedPort(new FinanceSupplierReturnPendingBridgeV1(source, database), LandAsync);
        var item = await database.OpenItems.AsNoTracking().SingleAsync(x => x.Id == fixture.OpenItemId);
        Assert.Equal(BridgePayable, item.OutstandingAmountText); // The caller read the installment before the acceptance landed.
        try
        {
            await FinanceSupplierReturnPaymentCap.RequireAsync(database, port, CompanyA, item, amount, CancellationToken.None);
            return null;
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return exception.Code;
        }
        finally
        {
            Assert.True(landed);
            // Read again afterwards, the acceptance is taken off once: 121,500.00 is the cap.
            Assert.Null(await InvoiceCapAsync(run, fixture, "121500.00"));
            Assert.Equal(FinanceSupplierReturnPaymentCap.ExceedsCode, await InvoiceCapAsync(run, fixture, "121500.01"));
        }
    }

    private static async Task<(CommandOutcome Outcome, ValidationIssue Issue)?> AccountAsync(FinanceDbContext database,
        IFinanceSupplierReturnPendingPortV1 port, string amount) =>
        await FinanceSupplierReturnPaymentCap.AccountRefusalAsync(database, port, CompanyA, AcceptanceSupplier, AcceptanceAccount,
            SettingsCurrencyIdentitiesV1.TurkishLira, amount, CancellationToken.None);

    private static async Task MigrateBridgeFinanceAsync(Run run)
    {
        var (company, collector) = BridgeCompany();
        await using var database = BridgeFinance(run, company, collector);
        await database.Database.MigrateAsync();
    }

    private static async Task<Guid> AdmitBridgeAsync(Run run, Guid invoiceId, string amount) =>
        (await AdmitBridgeAsync(run, invoiceId, "invoice-v1", amount))[0];

    /// <summary>Finance's admission of a purchase invoice at <paramref name="version"/>, one installment per amount (30 days apart).</summary>
    private static async Task<Guid[]> AdmitBridgeAsync(Run run, Guid invoiceId, string version, params string[] amounts)
    {
        var (company, collector) = BridgeCompany();
        await using var database = BridgeFinance(run, company, collector);
        var items = amounts.Select(_ => Guid.NewGuid()).ToArray();
        var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(database, company, new ReturnCostUser(run.Actor, CompanyA),
            new BridgeParty(), new BridgeAdmissionAuthority(), collector,
            new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default));
        var admitted = await service.AdmitAsync(new FinanceContext(CompanyA, run.Actor, $"bridge-{Guid.NewGuid():N}", null),
            new CommandMetadata($"bridge-admit-{invoiceId:N}"),
            new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Purchasing, invoiceId, version, AcceptanceSupplier,
                AcceptanceAccount, SettingsCurrencyIdentitiesV1.TurkishLira, null,
                [.. amounts.Select((amount, index) => new FinanceInvoiceInstallmentV1(items[index], Guid.NewGuid(), index + 1,
                    new DateOnly(2026, 12, 31).AddDays(30 * index), amount, null))]), CancellationToken.None);
        Assert.Equal(CommandOutcome.Succeeded, admitted.Outcome);
        return items;
    }

    /// <summary>Finance's real acceptance behind the host's real authority; only the owner's grant answer is SENTETIK.</summary>
    private static async Task<FinanceInvoiceAcceptanceResultV2> AcceptBridgeAsync(Run run, BridgeFixture fixture, Guid document, string key,
        PermissionScope scope) => await AcceptBridgeAsync(run, fixture, document, key, new BridgeGrant(scope, null));

    private static async Task<FinanceInvoiceAcceptanceResultV2> AcceptBridgeAsync(Run run, BridgeFixture fixture, Guid document, string key,
        BridgeGrant grant)
    {
        var (company, collector) = BridgeCompany();
        await using var database = BridgeFinance(run, company, collector);
        var user = new ReturnCostUser(run.Actor, CompanyA);
        var authority = new FinanceInvoiceAcceptanceAuthority(grant, company, user);
        var service = new FinanceInvoiceAcceptanceService(database, company, user, authority, collector,
            new FinanceAuditEnvelope(ErpPermissions.SalesReturnsFinalize, authority.RoleCodes, "Web"), TimeProvider.System);
        return await service.AcceptAsync(new FinanceContext(CompanyA, run.Actor, $"bridge-{Guid.NewGuid():N}", null),
            new CommandMetadata($"bridge-accept-{key}-{document:N}"),
            new FinanceInvoiceAcceptanceV2(document, FinanceInvoiceProducerV1.Purchasing, FinanceInvoiceAcceptanceKindV2.SupplierReturn, document,
                "return-v1", fixture.Invoice.Id, "invoice-v1", AcceptanceSupplier, AcceptanceAccount, SettingsCurrencyIdentitiesV1.TurkishLira,
                BridgePending, null, new DateOnly(2026, 12, 22)), CancellationToken.None);
    }

    private static BridgeGrant Granted(List<string> asked) => new(new PermissionScope(true, true,
        new HashSet<string> { "SENTETIK-SATINALMA" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()), asked);

    private static (CompanyContext, AuditEventCollector) BridgeCompany()
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        return (company, new AuditEventCollector());
    }

    private static FinanceDbContext BridgeFinance(Run run, CompanyContext company, AuditEventCollector collector) => new(
        new DbContextOptionsBuilder<FinanceDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);

    /// <summary>SENTETIK owner answer for one permission; records what was asked. Not a grant to anyone.</summary>
    private sealed class BridgeGrant(PermissionScope scope, List<string>? asked) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            asked?.Add(permission);
            return Task.FromResult(scope);
        }
    }

    private sealed class BridgeParty : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId, Guid companyAccountId,
            CancellationToken cancellationToken) => Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                new PartyAccountEligibility(partyId, companyAccountId, CompanyA, true, IsPartyActive: true)));
    }

    private sealed class BridgeAdmissionAuthority : IFinanceInvoiceOpenItemAdmissionAuthorityV1
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer, Guid invoiceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>The real source, counted per part; <paramref name="failAt"/> makes that call throw as an unreadable producer.</summary>
    private sealed class CountingSource(IFinanceSupplierReturnSourcePortV1 inner, int? failAt = null) : IFinanceSupplierReturnSourcePortV1
    {
        public List<int> Parts { get; } = [];

        public Task<IReadOnlyList<FinanceSupplierReturnSourceAnswerV1>> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken)
        {
            Parts.Add(invoiceIds.Count);
            if (Parts.Count == failAt) throw new InvalidOperationException("SENTETIK: the producer cannot read this part.");
            return inner.ReadAsync(companyId, invoiceIds, cancellationToken);
        }
    }

    /// <summary>The real source; <paramref name="after"/> runs once Purchasing has answered and before Finance reads acceptances.</summary>
    private sealed class HookedSource(IFinanceSupplierReturnSourcePortV1 inner, Func<Task> after) : IFinanceSupplierReturnSourcePortV1
    {
        public async Task<IReadOnlyList<FinanceSupplierReturnSourceAnswerV1>> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken)
        {
            var answer = await inner.ReadAsync(companyId, invoiceIds, cancellationToken);
            await after();
            return answer;
        }
    }

    /// <summary>The real bridge; <paramref name="after"/> runs after Finance's acceptance read and before the payable read.</summary>
    private sealed class HookedPort(IFinanceSupplierReturnPendingPortV1 inner, Func<Task> after) : IFinanceSupplierReturnPendingPortV1
    {
        public async Task<FinanceSupplierReturnPendingResultV1> ReadAsync(Guid companyId, IReadOnlyCollection<Guid> invoiceIds,
            CancellationToken cancellationToken)
        {
            var answer = await inner.ReadAsync(companyId, invoiceIds, cancellationToken);
            await after();
            return answer;
        }
    }
}
