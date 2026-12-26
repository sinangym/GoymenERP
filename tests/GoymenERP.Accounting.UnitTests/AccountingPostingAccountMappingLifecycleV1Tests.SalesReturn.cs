using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// AG-067: a finalised customer return through the real consumer, admission service, admission store and mapping store on one
/// in-memory database. A return is posted only with rows that name it; the sales and purchase answers stay as they were.
/// </summary>
public sealed partial class AccountingPostingAccountMappingLifecycleV1Tests
{
    private const string Sales = AccountingPostingAccountMappingPurposesV1.SalesInvoice;
    private const string ReturnPurpose = "sales-return";
    private static readonly Guid CustomerReturn = Guid.Parse("b0670000-0000-4000-8000-000000000001");
    private static readonly DateOnly ReturnDate = new(2026, 11, 20);

    private static readonly AccountingPostingAccountMappingRowRequestV1[] GeneralSalesRows =
    [
        new(Sales, "receivable", null, null, null, Receivable120),
        new(Sales, "revenue", null, null, null, Revenue600),
        new(Sales, "vat-output", null, null, null, Inventory153),
    ];

    private static readonly AccountingPostingAccountMappingRowRequestV1[] ReturnRows =
    [
        new(Sales, "receivable", null, ReturnPurpose, null, Receivable120),
        new(Sales, "revenue", null, ReturnPurpose, null, Export601),
        new(Sales, "vat-output", null, ReturnPurpose, null, Inventory150),
    ];

    [Fact]
    public async Task A_partial_return_delivered_twice_yields_one_mirrored_draft_of_the_returned_amount_on_the_return_accounts()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom, [.. GeneralSalesRows, .. ReturnRows]), "return");

        await DeliverReturnAsync(book);
        await DeliverReturnAsync(book);

        await using var scope = book.Open(Preparer);
        var draft = Assert.Single(await scope.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
        Assert.Equal((AccountingSourceDocumentKindsV1.SalesReturnInvoice, CustomerReturn, 100m, 120m),
            (draft.DocumentKind, draft.SourceDocumentId, draft.FunctionalNet, draft.FunctionalPayable));
        var lines = await scope.Db.SourceDocumentVoucherDraftLines.AsNoTracking().OrderBy(line => line.LineNumber).ToListAsync();
        Assert.Equal(
            [
                (Receivable120, AccountingSourceDocumentSidesV1.Credit, 120m),
                (Export601, AccountingSourceDocumentSidesV1.Debit, 100m),
                (Inventory150, AccountingSourceDocumentSidesV1.Debit, 20m),
            ],
            lines.Select(line => (line.AccountId, line.Side, line.Amount)));
    }

    /// <summary>The delivery ends and the return is held with its frozen content, so it does not hold back later events.</summary>
    private static async Task<string> WaitingReasonAsync(Book book)
    {
        await using var scope = book.Open(Preparer);
        var admission = Assert.Single(await scope.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync());
        Assert.Equal((int)AccountingSourceDocumentAdmissionStatusV1.Waiting, admission.Status);
        Assert.NotNull(AccountingWaitingSourceDocumentV1.Thaw(admission.RequestJson, book.Company, admission.SourceDocumentId));
        return admission.ReasonCode;
    }

    [Theory]
    [InlineData("receivable")]
    [InlineData("revenue")]
    [InlineData("vat-output")]
    public async Task A_missing_return_row_waits_visibly_and_never_uses_the_general_sales_account_until_it_is_mapped(string missing)
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom,
            [.. GeneralSalesRows, .. ReturnRows.Where(row => row.MappingKey != missing)]), "partial");

        await DeliverReturnAsync(book);

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, await WaitingReasonAsync(book));
        await using (var waiting = book.Open(Preparer))
        {
            var admission = Assert.Single(await waiting.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync());
            Assert.Equal((int)AccountingSourceDocumentAdmissionStatusV1.Waiting, admission.Status);
            Assert.Empty(await waiting.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
        }

        await using (var maker = book.Open(Preparer))
        {
            Assert.Equal(AccountingApiStatus.Created, (await maker.Service.PrepareAsync(
                new(1, EffectiveFrom, [.. GeneralSalesRows, .. ReturnRows]), "complete-prepare")).Status);
        }

        await using (var checker = book.Open(Checker))
        {
            Assert.Equal(AccountingApiStatus.Ok, (await checker.Service.ActivateAsync(2, new(1, 1), "complete-activate")).Status);
        }

        await DeliverReturnAsync(book);

        await using var admitted = book.Open(Preparer);
        Assert.Single(await admitted.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_return_whose_total_differs_from_its_parts_waits_visibly_and_the_same_event_stays_retryable()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom, ReturnRows), "drift");

        foreach (var attempt in new[] { 1, 2 })
        {
            await DeliverReturnAsync(book, lineTotal: 119.99m);

            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnTotalDifferencePending, await WaitingReasonAsync(book));
            await using var scope = book.Open(Preparer);
            var admission = Assert.Single(await scope.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync());
            Assert.Equal((int)AccountingSourceDocumentAdmissionStatusV1.Waiting, admission.Status);
            Assert.Equal(attempt, admission.AttemptCount);
            Assert.Empty(await scope.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
        }
    }

    /// <summary>M-01: the owner of the invoice kind answers nothing here, and a return waiting for its owner does not lose its later lines.</summary>
    [Fact]
    public async Task A_return_asks_for_its_own_owner_after_its_lines_arrived()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom, ReturnRows), "owner");
        var owners = new SyntheticVoucherOwner { Kinds = { [AccountingSourceDocumentKindsV1.SalesReturnInvoice] = AccountingVoucherOwnerV1.Unknown } };

        await DeliverReturnAsync(book, withLines: false, owners: owners);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending, await WaitingReasonAsync(book));
        await DeliverReturnAsync(book, owners: owners);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown, await WaitingReasonAsync(book));
        owners.Kinds.Clear();
        await DeliverReturnAsync(book, owners: owners);
        await using var read = book.Open(Preparer);
        Assert.Single(await read.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task A_return_without_lines_waits_and_the_same_return_version_with_its_lines_yields_one_draft()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom, ReturnRows), "lines");

        await DeliverReturnAsync(book, withLines: false);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending, await WaitingReasonAsync(book));
        await using (var waiting = book.Open(Preparer))
        {
            Assert.Equal((int)AccountingSourceDocumentAdmissionStatusV1.Waiting,
                Assert.Single(await waiting.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync()).Status);
            Assert.Empty(await waiting.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
        }

        // Anything other than the added lines is still another document under the same key.
        var changed = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverReturnAsync(book, lineTotal: 121m));
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict, changed.Code);

        await DeliverReturnAsync(book);
        await DeliverReturnAsync(book);

        await using var scope = book.Open(Preparer);
        Assert.Equal((int)AccountingSourceDocumentAdmissionStatusV1.Admitted,
            Assert.Single(await scope.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync()).Status);
        Assert.Single(await scope.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Scrap", "scrap")]
    [InlineData("Steel", "general")]
    public async Task A_return_of_an_unknown_item_type_waits_when_the_company_maps_a_type_separately(string? itemType, string? expected)
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom,
            [.. ReturnRows, new(Sales, "revenue", "Scrap", ReturnPurpose, null, Revenue600)]), "scrap");

        if (expected is null)
        {
            await DeliverReturnAsync(book, itemType: itemType);
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, await WaitingReasonAsync(book));
        }
        else
        {
            await DeliverReturnAsync(book, itemType: itemType);
        }

        await using var scope = book.Open(Preparer);
        Assert.Equal(expected switch { null => [], "scrap" => [Revenue600], _ => [Export601] },
            await scope.Db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(line => line.MappingKey == "revenue")
                .Select(line => line.AccountId).ToArrayAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_export_return_waits_until_a_return_row_names_export_and_never_uses_the_domestic_return_account(bool mapped)
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom,
            mapped ? [.. ReturnRows, new(Sales, "revenue", null, ReturnPurpose, true, Revenue600)] : ReturnRows), "export");

        if (mapped)
        {
            await DeliverReturnAsync(book, isExport: true);
        }
        else
        {
            await DeliverReturnAsync(book, isExport: true);
            Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, await WaitingReasonAsync(book));
        }

        await using var scope = book.Open(Preparer);
        Assert.Equal(mapped ? [Revenue600] : [], await scope.Db.SourceDocumentVoucherDraftLines.AsNoTracking()
            .Where(line => line.MappingKey == "revenue").Select(line => line.AccountId).ToArrayAsync());
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, ReturnPurpose)]
    public async Task A_version_with_an_export_row_is_refused_on_activation_and_the_active_one_keeps_answering_sales(bool isExport, string? purpose)
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom, GeneralSalesRows), "active");
        var prepared = await book.Open(Preparer).Service.PrepareAsync(
            new(1, EffectiveFrom, [.. GeneralSalesRows, new(Sales, "revenue", null, purpose, isExport, Export601)]), "export");

        var refused = await book.Open(Checker).Service.ActivateAsync(2, new(prepared.Resource!.Version, 1), "refused");

        Assert.Equal((AccountingApiStatus.Conflict, AccountingPostingAccountMappingCodesV1.ExportScenarioNotPublished, "rows[3].isExport"),
            (refused.Status, refused.Code, refused.Field));
        await using var scope = book.Open(Preparer);
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Revenue600, 1),
            await scope.Resolver.ResolveAsync(book.Company, Sales, ReturnDate, "revenue", "Steel"));
    }

    [Fact]
    public async Task An_unknown_export_scenario_waits_with_its_own_reason_only_while_a_row_for_the_same_line_names_export()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(new(0, EffectiveFrom,
            [.. GeneralSalesRows, .. ReturnRows, new(Sales, "revenue", "Scrap", ReturnPurpose, true, Revenue600)]), "unknown");

        await DeliverReturnAsync(book, itemType: "Scrap");
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ExportUnknownPending, await WaitingReasonAsync(book));

        await using var scope = book.Open(Preparer);
        async Task<AccountingPostingAccountMappingResolutionV1> Return(string? itemType, bool? isExport) =>
            await scope.Resolver.ResolveForLinePurposeAsync(book.Company, Sales, ReturnDate, "revenue", ReturnPurpose, itemType, isExport, "20");
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Export601, 1), await Return("Steel", null));
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Export601, 1), await Return("Scrap", false));
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Revenue600, 1), await Return("Scrap", true));
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Unmapped(1), await Return("Steel", true));
        // The return's export row does not hold back a sale.
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Revenue600, 1),
            await scope.Resolver.ResolveAsync(book.Company, Sales, ReturnDate, "revenue", "Scrap"));
    }

    [Fact]
    public async Task A_return_of_another_company_has_no_effect()
    {
        var a = await Book.CreateAsync();
        var b = await a.AddCompanyAsync();
        await a.PrepareAndActivateAsync(new(0, EffectiveFrom, ReturnRows), "a");
        await b.PrepareAndActivateAsync(new(0, EffectiveFrom, ReturnRows), "b");

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => DeliverReturnAsync(b, eventCompany: a.Company));
        await DeliverReturnAsync(a);

        await using var openB = b.Open(Preparer);
        Assert.Empty(await openB.Db.SourceDocumentAdmissions.AsNoTracking().ToListAsync());
        Assert.Empty(await openB.Db.SourceDocumentVoucherDrafts.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task Return_rows_do_not_change_a_sales_answer_and_a_general_item_row_does_not_make_a_return_ambiguous()
    {
        var before = await Book.CreateAsync();
        var after = await Book.CreateAsync();
        AccountingPostingAccountMappingRowRequestV1[] sales = [.. GeneralSalesRows, new(Sales, "revenue", "Steel", null, null, Inventory150)];
        await before.PrepareAndActivateAsync(new(0, EffectiveFrom, sales), "before");
        await after.PrepareAndActivateAsync(new(0, EffectiveFrom, [.. sales, .. ReturnRows]), "after");
        await using var openBefore = before.Open(Preparer);
        await using var openAfter = after.Open(Preparer);

        foreach (var (key, itemType) in new (string, string?)[]
                 { ("receivable", null), ("revenue", null), ("revenue", "Steel"), ("vat-output", null) })
        {
            Assert.Equal(await openBefore.Resolver.ResolveAsync(before.Company, Sales, ReturnDate, key, itemType),
                await openAfter.Resolver.ResolveAsync(after.Company, Sales, ReturnDate, key, itemType));
        }

        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Mapped(Export601, 1),
            await openAfter.Resolver.ResolveForLinePurposeAsync(after.Company, Sales, ReturnDate, "revenue", ReturnPurpose,
                "Steel", null, null));
        Assert.Equal(AccountingPostingAccountMappingResolutionV1.Unmapped(1),
            await openBefore.Resolver.ResolveForLinePurposeAsync(before.Company, Sales, ReturnDate, "revenue", ReturnPurpose,
                "Steel", null, null));
    }

    /// <summary>One delivery in its own scope: 100 TL + 20 TL VAT returned of a 1,000 TL invoice.</summary>
    private static async Task DeliverReturnAsync(Book book, Guid? eventCompany = null, decimal lineTotal = 120m,
        bool withLines = true, string? itemType = null, bool? isExport = null, IAccountingVoucherOwnerReadPortV1? owners = null)
    {
        var company = eventCompany ?? book.Company;
        await using var scope = book.Open(Preparer);
        var context = new CompanyContext();
        context.Set(book.Company);
        var service = new AccountingSourceDocumentAdmissionServiceV1(
            new AccountingSourceDocumentAdmissionStoreV1(scope.Db, context, new NullAuditCollector(), new FixedTimeProvider(Now)),
            scope.Resolver, new ReturnAuthority(), context, new FixedCorrelation("synthetic-ag-067"),
            voucherOwners: owners ?? new SyntheticVoucherOwner());
        var payload = JsonSerializer.Serialize(new
        {
            customerReturnId = CustomerReturn, companyId = company, version = 4,
            originalInvoiceId = Guid.Parse("b0670000-0000-4000-8000-000000000002"),
            customerDocumentNo = "SENTETIK-IADE-1", customerDocumentDate = ReturnDate,
            partyId = Guid.Parse("b0670000-0000-4000-8000-000000000003"),
            currencyId = Guid.Parse("b0670000-0000-4000-8000-000000000004"),
            net = 100m, vat = 20m, withholding = 0m, lineTotal, finalizedBy = Checker.ToString("D"),
            lines = withLines ? new[] { new { lineNo = 1, vatPercent = 20m, net = 100m, vat = 20m, withholding = 0m, itemType, isExport } } : null,
        });
        await new AccountingSalesReturnInvoiceFinalizedInboxConsumer(service, context).HandleAsync(
            new WorkInboxEventV1(AccountingSalesReturnInvoiceFinalizedInboxV1.SourceName,
                Guid.Parse("b0670000-0000-4000-8000-000000000005"), company, AccountingSalesReturnInvoiceFinalizedInboxV1.EventType,
                AccountingSalesReturnInvoiceFinalizedInboxV1.Version, payload, Now, "synthetic-ag-067", null), CancellationToken.None);
    }

    private sealed class ReturnAuthority : IAccountingSourceDocumentAdmissionAuthorityV1
    {
        public Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(Guid companyId, string actorId, string documentKind,
            Guid sourceDocumentId, CancellationToken cancellationToken) =>
            Task.FromResult(actorId == AccountingSalesReturnInvoiceFinalizedInboxV1.ActorId
                && documentKind == AccountingSourceDocumentKindsV1.SalesReturnInvoice
                    ? new(AccountingSourceDocumentAuthorityDecisionV1.Allowed, actorId, [])
                    : AccountingSourceDocumentAuthorityAnswerV1.Unavailable);
    }
}
