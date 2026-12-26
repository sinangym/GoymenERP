using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Invoices;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-3 review round (PR #1308) against a REAL SQL Server: the order side of service (HZM) line invoicing — a cancelled order
/// never gives a released quantity back (Issue #1189, "Siparişin geri açılması gerekir"), a cancellation and an invoice of the
/// same service line meet on the invoice counter, the candidate page is filtered and paged in SQL (old fully invoiced orders
/// never starve a new one), a rejected revision keeps the archived basis quantity, and the invoiced-quantity read includes
/// finalized service invoice lines and proves their official cancellation (Issue #1189 P2-2). Every identity is SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesInvoiceSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit ServiceOrderCancelAudit = new("sales.order-draft.cancelled.v1", "Cancel", "SENTETIK");

    [SqlServerFact]
    public async Task A_quantity_released_after_the_order_was_cancelled_is_never_invoiceable_again_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var order = await ApprovedServiceOrderAsync(run, CompanyA, "svc-closed-order");
        var line = order.Lines[0].Id;
        var invoiceId = Guid.NewGuid();
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-closed-invoice"), Hash('a'),
                number => ServiceInvoice(invoiceId, number, run.Actor, order.Id, line, "4"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 4m)]);
            await scope.Invoices.DecideInvoiceAsync(run.Envelope("svc-closed-submit"), Hash('b'), SalesInvoiceCommands.SubmitV1, invoiceId,
                (invoice, now) => invoice.Submit(1, run.Actor, now), new SalesDraftStateAudit("sales.invoice.submitted.v1", "Submit", "SENTETIK"));
        }

        // The order is cancelled while the invoice holds 4: the cancellation keeps the 4 as invoiced.
        var cancelled = await CancelServiceOrderAsync(run, order, "svc-closed-cancel", 4m);
        Assert.Equal(SalesDraftState.Cancelled, cancelled.State);

        var approver = "SENTETIK-approver-" + Guid.NewGuid().ToString("N");
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.DecideInvoiceAsync(run.Envelope("svc-closed-reject", actor: approver,
                    permission: SalesPermissionManifestV1.InvoicesApprove), Hash('c'), SalesInvoiceCommands.RejectV1, invoiceId,
                (invoice, now) => invoice.Reject(2, approver, "SENTETIK red", now),
                new SalesDraftStateAudit("sales.invoice.rejected.v1", "Reject", "SENTETIK"));
            Assert.Empty(await scope.Invoices.FindActiveServiceInvoicedQuantitiesAsync([line]));
        }

        await using (var scope = run.Store(CompanyA))
        {
            // The released 4 is out of reach: the reloaded order has no cap, the candidate page leaves it out, and the store
            // refuses a create of 4 under the counter even with the order's current version and a cap a caller computed.
            var reloaded = await scope.Drafts.FindDraftAsync(order.Id);
            Assert.Null(reloaded!.ServiceLineInvoiceCap(line, 10m));
            Assert.Empty((await scope.Drafts.ListServiceLineOrdersAsync(order.Header.CompanyAccountId, 100, null, RecordVisibilityV1.All)).Items);
            var refused = await Assert.ThrowsAsync<SalesRuleException>(() => scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-closed-again"),
                Hash('d'), number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "4"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, cancelled.Version, line, 0m, 10m, 4m)]));
            Assert.Equal(SalesRuleCodes.InvoiceServiceLineOverInvoiced, refused.Code);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Invoices"));
        Assert.Equal(0m, await run.ScalarAsync<decimal>(
            "SELECT COALESCE(SUM(Quantity), 0) FROM sales.InvoiceLines WHERE SalesOrderLineId = @line AND ReleasedAtUtc IS NULL",
            ("@line", line)));
    }

    [SqlServerFact]
    public async Task An_order_cancel_and_an_invoice_of_the_same_service_line_meet_on_the_invoice_counter_and_only_one_commits_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var order = await ApprovedServiceOrderAsync(run, CompanyA, "svc-cancel-race-order");
        var line = order.Lines[0].Id;
        var loser = Guid.NewGuid();

        // The invoice reads the counter and nothing held, then the cancellation (keeping nothing invoiced) commits in another
        // session before the invoice saves: the cancellation moved the counter, so the invoice is a concurrent change.
        await using (var invoicing = run.Store(CompanyA))
        {
            var race = await Assert.ThrowsAsync<SalesDraftStoreException>(() => invoicing.Invoices.StoreInvoiceAsync(
                run.Envelope("svc-cancel-race-invoice"), Hash('a'), number =>
                {
                    CancelServiceOrderAsync(run, order, "svc-cancel-race-cancel", 0m).GetAwaiter().GetResult();
                    return ServiceInvoice(loser, number, run.Actor, order.Id, line, "4");
                },
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 4m)]));
            Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, race.Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sales.Invoices WHERE Id = @id", ("@id", loser)));
        Assert.Equal((int)SalesDraftState.Cancelled, await run.ScalarAsync<int>("SELECT State FROM sales.Drafts WHERE Id = @id", ("@id", order.Id)));

        // The other order: the invoice of 4 commits first, so a cancellation that read nothing invoiced is the concurrent change.
        var second = await ApprovedServiceOrderAsync(run, CompanyA, "svc-cancel-race-second");
        var secondLine = second.Lines[0].Id;
        var stale = await Assert.ThrowsAsync<SalesDraftStoreException>(() => CancelServiceOrderAsync(run, second, "svc-cancel-race-stale", 0m,
            async () =>
            {
                await using var other = run.Store(CompanyA);
                await other.Invoices.StoreInvoiceAsync(run.Envelope("svc-cancel-race-winner"), Hash('b'),
                    number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, second.Id, secondLine, "4"),
                    [new SalesServiceLineInvoiceGuardV1(second.Id, second.Version, secondLine, 0m, 10m, 4m)]);
            }));
        Assert.Equal(SalesDraftStoreCodes.ConcurrentChange, stale.Code);
        Assert.Equal((int)SalesDraftState.Draft, await run.ScalarAsync<int>("SELECT State FROM sales.Drafts WHERE Id = @id", ("@id", second.Id)));
        Assert.Equal(4m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Quantity) FROM sales.InvoiceLines WHERE SalesOrderLineId = @line AND ReleasedAtUtc IS NULL", ("@line", secondLine)));
    }

    [SqlServerFact]
    public async Task The_service_line_order_page_is_filtered_in_sql_newest_first_and_old_fully_invoiced_orders_never_starve_a_new_one()
    {
        await using var run = await Run.StartAsync();
        var account = Guid.NewGuid();
        var open = await ApprovedServiceOrderAsync(run, CompanyA, "svc-page-open", account);
        for (var index = 0; index < 101; index++)
        {
            var old = await ApprovedServiceOrderAsync(run, CompanyA, $"svc-page-old-{index}", account);
            await using var scope = run.Store(CompanyA);
            await scope.Invoices.StoreInvoiceAsync(run.Envelope($"svc-page-old-invoice-{index}"), Hash('a'),
                number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, old.Id, old.Lines[0].Id, "10"),
                [new SalesServiceLineInvoiceGuardV1(old.Id, old.Version, old.Lines[0].Id, 0m, 10m, 10m)]);
        }

        var newest = await ApprovedServiceOrderAsync(run, CompanyA, "svc-page-new", account);
        await ApprovedServiceOrderAsync(run, CompanyA, "svc-page-other-account");

        await using (var scope = run.Store(CompanyA))
        {
            // The 101 fully invoiced orders never reach the page: the newest open order comes first, then the older open one.
            var page = await scope.Drafts.ListServiceLineOrdersAsync(account, 100, null, RecordVisibilityV1.All);
            Assert.Equal([newest.Id, open.Id], page.Items.Select(item => item.Id));
            Assert.Null(page.NextCursor);

            var first = await scope.Drafts.ListServiceLineOrdersAsync(account, 1, null, RecordVisibilityV1.All);
            Assert.Equal(newest.Id, Assert.Single(first.Items).Id);
            var next = await scope.Drafts.ListServiceLineOrdersAsync(account, 1, first.NextCursor, RecordVisibilityV1.All);
            Assert.Equal(open.Id, Assert.Single(next.Items).Id);
            Assert.Null(next.NextCursor);

            // A cursor of another account's page is refused, never answered as this account's.
            var foreign = await Assert.ThrowsAsync<SalesDraftStoreException>(() =>
                scope.Drafts.ListServiceLineOrdersAsync(Guid.NewGuid(), 1, first.NextCursor, RecordVisibilityV1.All));
            Assert.Equal(SalesDraftStoreCodes.InvalidCursor, foreign.Code);
        }

        // Another company sees none of this account's orders.
        await using (var scope = run.Store(CompanyB))
        {
            Assert.Empty((await scope.Drafts.ListServiceLineOrdersAsync(account, 100, null, RecordVisibilityV1.All)).Items);
        }
    }

    [SqlServerFact]
    public async Task A_rejected_revision_keeps_the_archived_basis_quantity_of_a_service_line_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var account = Guid.NewGuid();
        var order = await ApprovedServiceOrderAsync(run, CompanyA, "svc-basis-order", account);
        var line = order.Lines[0].Id;
        var approver = "SENTETIK-approver-" + Guid.NewGuid().ToString("N");
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Drafts.ReviseDraftQuantityAsync(run.Envelope("svc-basis-revise", permission: SalesPermissionManifestV1.DraftsCreate),
                Hash('a'), SalesDraftCommands.ReviseQuantityV1, order.Id,
                (draft, now) => draft.ReviseQuantities(order.Version, [new LineQuantityInput(line, "15", 15m)], "SENTETIK-reviser",
                    "SENTETIK neden", now),
                new SalesDraftStateAudit("sales.order-draft.quantity-revised.v1", "ReviseQuantity", "SENTETIK"), (_, _) => Task.CompletedTask);
            await scope.Drafts.UpdateDraftStateAsync(run.Envelope("svc-basis-submit", permission: SalesPermissionManifestV1.DraftsCreate),
                Hash('b'), SalesDraftCommands.SubmitV1, order.Id, (current, now) => current.Submit(order.Version + 1, run.Actor, now),
                new SalesDraftStateAudit("sales.order-draft.submitted.v1", "Submit", "SENTETIK"));
            await scope.Drafts.UpdateDraftStateAsync(run.Envelope("svc-basis-reject", actor: approver,
                    permission: SalesPermissionManifestV1.DraftsCreate), Hash('c'), SalesDraftCommands.RejectV1, order.Id,
                (current, now) => current.Reject(order.Version + 2, approver, "SENTETIK ic ret", now),
                new SalesDraftStateAudit("sales.order-draft.rejected.v1", "Reject", "SENTETIK"));
        }

        await using (var scope = run.Store(CompanyA))
        {
            // Read back from SQL: the rejected quantity (15) is on the current line, the archived approved Rev.0 keeps "10" — the
            // basis the invoice owner caps on — and the rejected order is still on the candidate page.
            var reloaded = await scope.Drafts.FindDraftAsync(order.Id);
            Assert.Equal(InternalApprovalState.Rejected, reloaded!.ApprovalState);
            Assert.Equal(15m, Assert.Single(reloaded.Lines).Quantity.Value);
            var archived = Assert.Single(reloaded.ArchivedRevisions);
            Assert.Equal((0, "10"), (archived.Revision, Assert.Single(archived.Lines, item => item.LineId == line).QuantityText));
            Assert.Equal(10m, reloaded.ServiceLineInvoiceCap(line, 10m));
            Assert.Equal(order.Id, Assert.Single((await scope.Drafts.ListServiceLineOrdersAsync(account, 100, null, RecordVisibilityV1.All)).Items).Id);
        }
    }

    [SqlServerFact]
    public async Task The_order_invoiced_quantity_read_includes_finalized_service_lines_and_proves_their_official_cancellation_on_real_sql()
    {
        // Sinan, Issue #1189 P2-2 ("Onaylı miktar faturalanınca tamam"): a finalized service invoice line is invoiced quantity.
        await using var run = await Run.StartAsync();
        var order = await ApprovedServiceOrderAsync(run, CompanyA, "svc-axis-order");
        var line = order.Lines[0].Id;
        var empty = await ReadOrderInvoiceQuantityAsync(run, CompanyA, order.Id);
        Assert.Equal(SalesOrderInvoicedQuantityReadOutcomeV1.Available, empty.Outcome);
        Assert.Empty(empty.Lines);

        // A draft (not finalized) service invoice is not invoiced quantity yet.
        await using (var scope = run.Store(CompanyA))
        {
            await scope.Invoices.StoreInvoiceAsync(run.Envelope("svc-axis-draft"), Hash('a'),
                number => ServiceInvoice(Guid.NewGuid(), number, run.Actor, order.Id, line, "2"),
                [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 0m, 10m, 2m)]);
        }

        var drafted = await ReadOrderInvoiceQuantityAsync(run, CompanyA, order.Id);
        Assert.Equal(SalesOrderInvoicedQuantityReadOutcomeV1.Available, drafted.Outcome);
        Assert.Empty(drafted.Lines);

        var approver = "SENTETIK-approver-" + Guid.NewGuid().ToString("N");
        var finalizer = Guid.NewGuid().ToString("D");
        var finalized = await FinalizedAsync(run, "svc-axis", "SENTETIK-SVC-AX", Guid.NewGuid().ToString("D"), approver, finalizer,
            (id, number) => ServiceInvoice(id, number, run.Actor, order.Id, line, "4"),
            [new SalesServiceLineInvoiceGuardV1(order.Id, order.Version, line, 2m, 10m, 4m)]);
        var read = await ReadOrderInvoiceQuantityAsync(run, CompanyA, order.Id);
        Assert.Equal(SalesOrderInvoicedQuantityReadOutcomeV1.Available, read.Outcome);
        var billed = Assert.Single(read.Lines);
        Assert.Equal((finalized.Id, line, 4m, "Normal"), (billed.InvoiceId, billed.SalesOrderLineId, billed.Quantity, billed.InvoiceKind));
        Assert.Equal(finalized.Version, billed.FinalizedVersion);
        Assert.Equal(await run.ScalarAsync<Guid>("SELECT AdmissionId FROM sales.InvoiceFinalizations WHERE InvoiceId = @id",
            ("@id", finalized.Id)), billed.AdmissionId);
        Assert.NotNull(read.SourceVersion);
        Assert.False(read.HasOfficiallyCancelledInvoices ?? false);

        // The proved official cancellation releases the line and is answered as a cancelled-invoice proof.
        await using (var scope = run.OfficialStore(CompanyA))
        {
            await scope.Store.RecordAsync(run.Envelope("svc-axis-cancel", actor: finalizer, permission: SalesPermissionManifestV1.InvoicesFinalize),
                Hash('f'), SalesOfficialInvoiceKindV1.Normal, finalized.Id, finalized.Version, "SENTETIK", OfficialProof(finalized),
                _ => Task.CompletedTask);
        }

        var cancelled = await ReadOrderInvoiceQuantityAsync(run, CompanyA, order.Id);
        Assert.Equal(SalesOrderInvoicedQuantityReadOutcomeV1.Available, cancelled.Outcome);
        Assert.Empty(cancelled.Lines);
        Assert.True(cancelled.HasOfficiallyCancelledInvoices);
        var proof = Assert.Single(cancelled.CancelledInvoices!);
        Assert.Equal((finalized.Id, billed.AdmissionId, finalized.Version), (proof.InvoiceId, (Guid?)proof.AdmissionId, proof.OriginalFinalizedVersion));
        Assert.NotEqual(read.SourceVersion, cancelled.SourceVersion);

        // Another company still reads its own (empty) evidence.
        var other = await ReadOrderInvoiceQuantityAsync(run, CompanyB, order.Id);
        Assert.Equal(SalesOrderInvoicedQuantityReadOutcomeV1.Available, other.Outcome);
        Assert.Empty(other.Lines);
    }

    /// <summary>The cancellation of a stored approved service order through the real Sales store, keeping <paramref name="invoiced"/>.</summary>
    private static async Task<SalesOrderDraft> CancelServiceOrderAsync(Run run, SalesOrderDraft order, string key, decimal invoiced,
        Func<Task>? meanwhile = null)
    {
        var envelope = run.Envelope(key) with { PermissionCode = SalesPermissionManifestV1.OrdersCancel };
        await using var scope = run.Store(CompanyA);
        var result = await scope.Drafts.CancelDraftAsync(envelope, Hash('e'), SalesDraftCommands.CancelV1, order.Id,
            (draft, impact, now) => draft.Cancel(order.Version, run.Actor, "SENTETIK müşteri vazgeçti", impact, now,
                invoiced > 0m ? [new ServiceLineInvoicedQuantity(order.Lines[0].Id, invoiced)] : null),
            ServiceOrderCancelAudit,
            async (_, _) =>
            {
                if (meanwhile is not null) await meanwhile();
                return new CancellationImpactSnapshot(new string('e', 64),
                    [new(SalesCancellationImpactSourcesV1.ActiveAllocations, SalesCancellationImpactStatusesV1.None)]);
            });
        return result!.Draft;
    }
}
