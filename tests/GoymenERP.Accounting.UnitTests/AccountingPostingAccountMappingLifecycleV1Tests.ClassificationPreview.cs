using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Accounting.UnitTests;

public sealed partial class AccountingPostingAccountMappingLifecycleV1Tests
{
    private static readonly Guid FiscalSource = Guid.Parse("b0430000-0000-4000-8000-000000000001");
    private static readonly Guid FiscalLine = Guid.Parse("b0430000-0000-4000-8000-000000000002");
    private static readonly Guid FiscalUnit = Guid.Parse("b0430000-0000-4000-8000-000000000003");
    private static readonly Guid FiscalProfile = Guid.Parse("b0430000-0000-4000-8000-000000000004");
    private static AccountingFiscalClassificationPreviewRequestV1 FiscalRequest(decimal quantity = 8m) =>
        new(FiscalSource, FiscalLine, "7", quantity, AccountingPurchaseLinePurposesV1.Resale);
    private static AccountingFiscalClassificationSourceV1 FiscalSnapshot(Guid company) => new(company, FiscalSource,
        FiscalLine, "7", FiscalUnit, FiscalProfile, 3, 3, 20m, new(2026, 11, 28), "Steel",
        AccountingPurchaseLinePurposesV1.ProductionInput);
    private static PrepareAccountingPostingAccountMappingRequestV1 FiscalMappings() => new(0, EffectiveFrom,
    [
        new(AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, AccountingPostingAccountMappingKeysV1.Inventory,
            "Steel", AccountingPurchaseLinePurposesV1.ProductionInput, null, Inventory150),
        new(AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, AccountingPostingAccountMappingKeysV1.Inventory,
            "Steel", AccountingPurchaseLinePurposesV1.Resale, null, Inventory153),
    ]);

    [Fact]
    public async Task Fiscal_quantity_preview_consumes_real_active_mapping_without_changing_source_or_mapping()
    {
        var book = await Book.CreateAsync();
        await book.PrepareAndActivateAsync(FiscalMappings(), "fiscal");
        var source = new FiscalOwner(FiscalSnapshot(book.Company));
        await using var scope = book.Open(Checker, classificationSources: source);
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        var preview = Assert.IsType<AccountingFiscalClassificationPreviewV1>(answer.Resource);
        Assert.Equal(("MappedPreview", (Guid?)Inventory150, (Guid?)Inventory153, (long?)1L),
            (preview.State, preview.CurrentAccountId, preview.TargetAccountId, preview.MappingVersion));
        Assert.Equal((book.Company, FiscalSource, FiscalLine, "7", FiscalUnit, FiscalProfile, 3L, 20m, 8m),
            (preview.CompanyId, preview.SourceId, preview.SourceLineId, preview.SourceVersion, preview.UnitId,
                preview.UnitProfileId, preview.UnitProfileVersion, preview.SourceQuantity, preview.SelectedQuantity));
        Assert.True(NormalJournalDraftSourcePreparationV1.IsPreparationVersion(preview.PreparationVersion));
        Assert.Equal(2, source.Reads);
        Assert.All(source.Requests, call => Assert.Equal((book.Company, FiscalSource, FiscalLine), call));
        Assert.Equal(FiscalSnapshot(book.Company), source.Snapshot);
        Assert.Equal(1, await book.CountAsync(_ => true));
        var second = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(preview.PreparationVersion, second.Resource!.PreparationVersion);
        var smaller = await scope.Service.PreviewClassificationAsync(FiscalRequest(4m));
        Assert.NotEqual(preview.PreparationVersion, smaller.Resource!.PreparationVersion);
    }

    [Fact]
    public async Task Missing_real_Mikro_mapping_is_needs_review_without_guessed_accounts_or_a_new_mapping()
    {
        var book = await Book.CreateAsync(withPlan: false);
        await using var scope = book.Open(Checker, classificationSources: new FiscalOwner(FiscalSnapshot(book.Company)));
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Ok, answer.Status);
        Assert.Equal("NeedsReview", answer.Resource!.State);
        Assert.Null(answer.Resource.CurrentAccountId);
        Assert.Null(answer.Resource.TargetAccountId);
        Assert.Null(answer.Resource.MappingVersion);
        Assert.Equal(0, await book.CountAsync(_ => true));
    }

    [Fact]
    public async Task Classification_preview_is_closed_until_real_owner_reader_is_composed()
    {
        var book = await Book.CreateAsync();
        await using var scope = book.Open(Checker);
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Null(answer.Resource);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Accounting_mapping_read_authority_is_required_before_and_after_source_read(bool late)
    {
        var book = await Book.CreateAsync();
        var source = new FiscalOwner(FiscalSnapshot(book.Company));
        await using var scope = book.Open(Checker, authority: new LosingAuthority(late ? 2 : 1), classificationSources: source);
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Denied, answer.Status);
        Assert.Null(answer.Resource);
        Assert.Equal(late ? 1 : 0, source.Reads);
    }

    [Theory]
    [InlineData("company")] [InlineData("source")] [InlineData("line")] [InlineData("unit")]
    [InlineData("profile")] [InlineData("profile-version")] [InlineData("scale")] [InlineData("source-quantity")]
    public async Task Unproven_source_identity_profile_or_quantity_never_becomes_a_preview(string fault)
    {
        var book = await Book.CreateAsync();
        var snapshot = FiscalSnapshot(book.Company);
        snapshot = fault switch
        {
            "company" => snapshot with { CompanyId = Guid.NewGuid() },
            "source" => snapshot with { SourceId = Guid.NewGuid() },
            "line" => snapshot with { SourceLineId = Guid.NewGuid() },
            "unit" => snapshot with { UnitId = Guid.Empty },
            "profile" => snapshot with { UnitProfileId = Guid.Empty },
            "profile-version" => snapshot with { UnitProfileVersion = 0 },
            "scale" => snapshot with { QuantityScale = 29 },
            _ => snapshot with { SourceQuantity = 0m },
        };
        await using var scope = book.Open(Checker, classificationSources: new FiscalOwner(snapshot));
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Null(answer.Resource);
    }

    [Theory]
    [InlineData("version")] [InlineData("quantity")] [InlineData("precision")]
    public async Task Expected_owner_version_and_exact_selected_quantity_are_enforced(string fault)
    {
        var book = await Book.CreateAsync();
        await using var scope = book.Open(Checker, classificationSources: new FiscalOwner(FiscalSnapshot(book.Company)));
        var request = fault == "version" ? FiscalRequest() with { ExpectedSourceVersion = "6" }
            : FiscalRequest(fault == "quantity" ? 21m : 1.0001m);
        var answer = await scope.Service.PreviewClassificationAsync(request);
        Assert.Equal(fault == "version" ? AccountingApiStatus.Conflict : AccountingApiStatus.Unprocessable, answer.Status);
        Assert.Null(answer.Resource);
    }

    [Fact]
    public async Task A_source_version_change_during_mapping_does_not_release_a_mixed_preview()
    {
        var book = await Book.CreateAsync();
        var source = new FiscalOwner(FiscalSnapshot(book.Company)) { ChangeOnReread = true };
        await using var scope = book.Open(Checker, classificationSources: source);
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Null(answer.Resource);
    }

    [Theory]
    [InlineData(AccountingPurchaseLinePurposesV1.Service)] [InlineData(AccountingPurchaseLinePurposesV1.Expense)]
    public async Task Stock_use_preview_does_not_turn_service_or_direct_expense_into_stock(string purpose)
    {
        var book = await Book.CreateAsync();
        await using var scope = book.Open(Checker, classificationSources: new FiscalOwner(FiscalSnapshot(book.Company)));
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest() with { TargetPurpose = purpose });
        Assert.Equal(AccountingApiStatus.Unprocessable, answer.Status);
        Assert.Null(answer.Resource);
    }

    [Fact]
    public async Task Mapping_drift_and_reader_failure_are_unavailable_and_never_publish_accounts()
    {
        var book = await Book.CreateAsync();
        var changing = new FiscalMapping { ChangeAfterReads = 2 };
        await using var scope = book.Open(Checker, classificationSources: new FiscalOwner(FiscalSnapshot(book.Company)),
            classificationMappings: changing);
        var answer = await scope.Service.PreviewClassificationAsync(FiscalRequest());
        Assert.Equal(AccountingApiStatus.Unavailable, answer.Status);
        Assert.Null(answer.Resource);
        var failing = new FiscalOwner(FiscalSnapshot(book.Company)) { Fail = true };
        await using var failedScope = book.Open(Checker, classificationSources: failing);
        Assert.Equal(AccountingApiStatus.Unavailable, (await failedScope.Service.PreviewClassificationAsync(FiscalRequest())).Status);
    }

    [Fact]
    public async Task Classification_preview_cancellation_is_not_a_success_or_a_review_result()
    {
        var book = await Book.CreateAsync();
        var source = new FiscalOwner(FiscalSnapshot(book.Company));
        await using var scope = book.Open(Checker, classificationSources: source);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope.Service.PreviewClassificationAsync(FiscalRequest(), cancel.Token));
        Assert.Equal(0, source.Reads);
    }

    private sealed class FiscalMapping : IAccountingPostingAccountMappingResolverV1
    {
        private int reads;
        public int ChangeAfterReads { get; init; } = int.MaxValue;
        public Task<AccountingPostingAccountMappingResolutionV1> ResolveAsync(Guid companyId, string purpose, DateOnly date,
            string key, string? itemType = null, string? linePurpose = null, bool? isExport = null, string? vatRateCode = null,
            CancellationToken cancellationToken = default)
        {
            reads++;
            return Task.FromResult(AccountingPostingAccountMappingResolutionV1.Mapped(
                linePurpose == AccountingPurchaseLinePurposesV1.Resale ? Inventory153 : Inventory150,
                reads > ChangeAfterReads ? 2 : 1));
        }
        public Task<AccountingPostingAccountMappingResolutionV1> ResolveForLinePurposeAsync(Guid companyId, string purpose, DateOnly businessDate,
            string mappingKey, string linePurpose, string? itemType, bool? isExport, string? vatRateCode,
            CancellationToken cancellationToken = default) => throw new NotSupportedException("Only a customer return asks this question.");
    }

    private sealed class FiscalOwner(AccountingFiscalClassificationSourceV1 snapshot) : IAccountingFiscalClassificationSourceReaderV1
    {
        public AccountingFiscalClassificationSourceV1 Snapshot { get; } = snapshot;
        public int Reads { get; private set; }
        public List<(Guid Company, Guid Source, Guid Line)> Requests { get; } = [];
        public bool ChangeOnReread { get; init; }
        public bool Fail { get; init; }
        public Task<AccountingFiscalClassificationSourceV1?> ReadAsync(Guid company, Guid sourceId, Guid sourceLineId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Fail) throw new InvalidOperationException("Synthetic owner read failure.");
            Requests.Add((company, sourceId, sourceLineId));
            Reads++;
            return Task.FromResult<AccountingFiscalClassificationSourceV1?>(ChangeOnReread && Reads > 1
                ? Snapshot with { SourceVersion = "8" } : Snapshot);
        }
    }
}
