using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: a person separates the VAT of a held claim; the draft, its accounts and what is refused. SENTETIK data.</summary>
public sealed class AccountingExpenseVatSplitServiceV1Tests
{
    private static readonly Guid Company = Guid.Parse("a7800000-0000-4000-8000-000000000001");
    private static readonly Guid Actor = Guid.Parse("a7800000-0000-4000-8000-0000000000ab");
    private static readonly Guid Recorder = Guid.Parse("a7800000-0000-4000-8000-0000000000aa");
    private static readonly Guid Employee = Guid.Parse("a7800000-0000-4000-8000-0000000000e9");
    private static readonly Guid Cash = Guid.Parse("a7800000-0000-4000-8000-0000000000c1");
    private static readonly Guid Fuel = Guid.Parse("a7800000-0000-4000-8000-0000000000f1");
    private static readonly Guid Meal = Guid.Parse("a7800000-0000-4000-8000-0000000000f2");
    private static readonly Guid Sales = Guid.Parse("a7800000-0000-4000-8000-0000000000d1");
    private static readonly Guid FuelAccount = Guid.Parse("a7800000-0000-4000-8000-000000000760");
    private static readonly Guid MealAccount = Guid.Parse("a7800000-0000-4000-8000-000000000770");
    private static readonly Guid AdvanceAccount = Guid.Parse("a7800000-0000-4000-8000-000000000195");
    private static readonly Guid CashAccount = Guid.Parse("a7800000-0000-4000-8000-000000000100");
    private static readonly Guid VatAccount = Guid.Parse("a7800000-0000-4000-8000-000000000191");
    private static readonly DateOnly Day = new(2026, 12, 21);

    /// <summary>4,200 = fuel 3,000 (500 VAT at 20%) + a meal 1,200 whose VAT may not be deducted: 2,500 + 500 + 1,200 against the advance.</summary>
    [Fact]
    public async Task The_separated_VAT_and_the_net_expense_balance_the_whole_offset()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));

        var answer = await rig.Split(Line(1, ("20", "500.00")), Line(2));

        Assert.Equal((AccountingApiStatus.Ok, "drafted"), (answer.Status, answer.Resource!.Outcome));
        var write = Assert.Single(rig.Writes);
        Assert.Equal([("expense", 1, FuelAccount, 2500m, (int?)1, (string?)null), ("vat-input", 1, VatAccount, 500m, 1, "20"),
                ("expense", 1, MealAccount, 1200m, 2, null), ("employee-advance", 2, AdvanceAccount, 4200m, null, null)],
            write.Draft!.Lines.Select(line => (line.MappingKey, line.Side, line.AccountId, line.Amount, line.SourceLineNumber, line.VatRateCode)));
        Assert.Equal([("expense-item", "expense", (Guid?)Fuel, (Guid?)Sales), ("expense-item", "expense", Meal, Sales), ("employee-advance", "employee-advance", null, null)],
            rig.Questions.Select(question => (question.Purpose, question.MappingKey, question.ExpenseItemId, question.CostCenterDepartmentId)));
        Assert.Equal([(AccountingPostingAccountMappingPurposesV1.PurchaseInvoice, "vat-input", "20")], rig.VatQuestions);
        // The person's records travel with the draft in one write; the document itself keeps Finance's identity and content.
        Assert.Equal((Actor.ToString("D"), NormalJournalPermissionNamesV1.DraftCreate), (write.Preparation!.Person.ActorId, write.Preparation.Person.PermissionCode));
        Assert.Equal([AccountingExpenseVatSplitRulesV1.Command, AccountingExpenseVatSplitRulesV1.PreparerCommand], write.Preparation.Commands.Select(command => command.CommandName));
        Assert.Equal(("SENTETIK-consumer", Recorder, "4200"), (write.Metadata.ActorId, write.Request.SourceActorId, write.Request.DocumentTotals.Payable));
    }

    /// <summary>FNS-D249/D285: 3,000 closes the receivable of a rejected payment and 1,200 a paid advance; each on its own account.</summary>
    [Theory]
    [InlineData("3000", new[] { "employee-advance:1200", "rejected-expense-receivable:3000" })]
    [InlineData("4200", new[] { "rejected-expense-receivable:4200" })]
    public async Task The_receivable_part_of_an_offset_closes_the_receivable_and_not_the_advance(string receivable, string[] credits)
    {
        var request = Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset);
        var rig = new Rig(request with { Finance = request.Finance! with { Expense = request.Finance.Expense! with { ReceivableAmount = receivable } } });

        await rig.Split(Line(1), Line(2));

        Assert.Equal(credits, Assert.Single(rig.Writes).Draft!.Lines.Where(line => line.Side == 2).Select(line => $"{line.MappingKey}:{line.Amount:0}"));
    }

    [Fact]
    public async Task A_payment_credits_its_own_cash_account_and_a_claim_without_deductible_VAT_is_wholly_expense()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimPayment));

        await rig.Split(Line(1), Line(2));

        Assert.Equal([("expense", 3000m), ("expense", 1200m), ("cash", 4200m)], Assert.Single(rig.Writes).Draft!.Lines.Select(line => (line.MappingKey, line.Amount)));
        Assert.Equal(("treasury", (Guid?)Cash), (rig.Questions[^1].Purpose, rig.Questions[^1].TreasuryAccountId));
        Assert.Empty(rig.VatQuestions);
    }

    public static TheoryData<SplitAccountingExpenseClaimVatLineV1[]> Malformed => new()
    {
        new[] { Line(1) },
        new[] { Line(1), Line(1) },
        new[] { Line(1), Line(3) },
        new[] { Line(1, ("20", "3000")), Line(2) },
        new[] { Line(1, ("20", "0")), Line(2) },
        new[] { Line(1, ("20", "-1")), Line(2) },
        new[] { Line(1, ("20", "100"), ("20", "100")), Line(2) },
        new[] { Line(1, ("18", "100")), Line(2) },
        new[] { Line(1, ("20", "1,5")), Line(2) },
        new[] { new SplitAccountingExpenseClaimVatLineV1(1, null), Line(2) },
    };

    /// <summary>A missing, doubled or unknown line, VAT that is the whole line, zero, negative or doubled, and a rate that is not in force.</summary>
    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task A_split_that_does_not_fit_the_claim_is_refused_before_anything_is_written(SplitAccountingExpenseClaimVatLineV1[] lines)
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));

        Assert.Equal((AccountingApiStatus.Invalid, AccountingApiCodes.RequestInvalid), Status(await rig.Split(lines)));
        Assert.Empty(rig.Writes);
    }

    [Fact]
    public async Task VAT_finer_than_the_money_profile_is_refused_because_its_voucher_could_never_be_approved()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));

        Assert.Equal((AccountingApiStatus.Unprocessable, AccountingExpenseVatSplitRulesV1.AmountUnaccepted), Status(await rig.Split(Line(1, ("20", "500.001")), Line(2))));
        Assert.Empty(rig.Writes);
    }

    /// <summary>A missing department or account writes nothing: the document keeps waiting for its VAT and the same key works later.</summary>
    [Fact]
    public async Task A_missing_department_or_account_keeps_the_document_waiting_and_the_same_key_can_be_sent_again()
    {
        var without = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset, department: null));
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.ExpenseDepartmentPending), Outcome(await without.Split(Line(1), Line(2))));
        Assert.Empty(without.Questions);

        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset)) { Missing = MealAccount };
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.MappingPending), Outcome(await rig.Split(Line(1), Line(2))));
        rig.Missing = VatAccount;
        Assert.Equal(("waiting", AccountingSourceDocumentAdmissionReasonsV1.MappingPending), Outcome(await rig.Split(Line(1, ("20", "500")), Line(2))));
        Assert.Empty(rig.Writes);
        rig.Missing = Guid.Empty;
        Assert.Equal("drafted", Outcome(await rig.Split(Line(1), Line(2))).Item1);
        Assert.Empty(without.Writes);
    }

    [Fact]
    public async Task Without_the_rate_list_of_the_receipt_day_the_claim_waits_and_is_not_booked_wholly_as_expense()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimPayment)) { Rates = [] };

        var answer = await rig.Split(new(1, []), new(2, []));

        Assert.Equal((AccountingApiStatus.Ok, "waiting", "expense_vat_rates_missing", (Guid?)null),
            (answer.Status, answer.Resource!.Outcome, answer.Resource.ReasonCode, answer.Resource.VoucherDraftId));
        Assert.Empty(rig.Questions);
    }

    [Fact]
    public async Task Claim_lines_that_do_not_add_up_to_the_total_wait_with_their_own_reason()
    {
        var request = Request(AccountingSourceDocumentKindsV1.ExpenseClaimPayment);
        var rig = new Rig(request with { FunctionalTotals = request.FunctionalTotals with { Net = "4201", Payable = "4201" } });

        Assert.Equal(("waiting", "expense_total_mismatch"), Outcome(await rig.Split(Line(1), Line(2))));

        Assert.Empty(rig.Writes);
    }

    [Theory]
    [InlineData("4200", "20", "700")]
    [InlineData("100", "20", "16.67")]
    [InlineData("1100", "10", "100")]
    [InlineData("0.03", "1", "0")]
    public void The_VAT_inside_a_gross_amount_is_rounded_to_kurus(string gross, string percent, string vat) =>
        Assert.Equal(decimal.Parse(vat, System.Globalization.CultureInfo.InvariantCulture), AccountingExpenseVatSplitRulesV1.FullVat(
            decimal.Parse(gross, System.Globalization.CultureInfo.InvariantCulture), decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), 2));

    [Fact]
    public async Task Two_mapping_versions_never_share_one_voucher()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset)) { VatVersion = 4 };

        Assert.Equal(AccountingApiStatus.Unavailable, (await rig.Split(Line(1, ("20", "500")), Line(2))).Status);
        Assert.Empty(rig.Writes);
    }

    [Fact]
    public async Task The_same_key_answers_the_same_draft_and_other_content_under_it_is_a_conflict()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));

        var first = await rig.Split(Line(1, ("20", "500")), Line(2));
        var again = await rig.Split(Line(2), Line(1, ("20", "500.00")));
        var other = await rig.Split(Line(1), Line(2));

        Assert.Equal(first.Resource, again.Resource);
        Assert.True(again.IsReplay);
        Assert.Equal((AccountingApiStatus.Conflict, AccountingApiCodes.IdempotencyConflict), Status(other));
        Assert.Single(rig.Writes);
    }

    [Fact]
    public async Task After_the_voucher_was_sent_back_the_old_key_is_a_conflict_and_never_shows_the_closed_draft()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));
        await rig.Split(Line(1, ("20", "500")), Line(2));
        rig.SentBack = true;

        var again = await rig.Split(Line(1, ("20", "500")), Line(2));

        Assert.Equal((AccountingApiStatus.Conflict, AccountingStoreCodes.ConcurrentChange), Status(again));
        Assert.Single(rig.Writes);
    }

    [Fact]
    public async Task A_draft_another_person_made_first_is_a_conflict_and_never_shown_as_ones_own()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset)) { AlreadyDrafted = true };

        Assert.Equal((AccountingApiStatus.Conflict, AccountingStoreCodes.ConcurrentChange), Status(await rig.Split(Line(1), Line(2))));
    }

    /// <summary>The permission is measured at the start, right before the write and before the answer.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_person_who_has_or_keeps_no_permission_writes_nothing(int grants)
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset)) { Grants = grants };

        Assert.Equal(AccountingApiStatus.Denied, (await rig.Split(Line(1), Line(2))).Status);
        Assert.Empty(rig.Writes);
        Assert.Equal(AccountingApiStatus.Denied, (await rig.Service.ReadAsync(rig.Document)).Status);
    }

    [Fact]
    public async Task The_screen_reads_the_held_lines_with_the_rates_of_the_receipt_day_and_nothing_of_other_documents()
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset));

        var view = (await rig.Service.ReadAsync(rig.Document)).Resource!;

        Assert.Equal(("4200", 2), (view.Amount, view.Lines.Count));
        Assert.Equal((1, Fuel, "3000", true), (view.Lines[0].LineNo, view.Lines[0].ExpenseItemId, view.Lines[0].Amount, view.Lines[0].HasDepartment));
        // The 0% entry is no deductible VAT, so it is not offered.
        Assert.Equal(["20 SENTETIK 20 500"], view.Lines[0].VatRates.Select(rate => rate.Code + " " + rate.Name + " " + rate.FullVat));
        Assert.Equal(AccountingApiStatus.NotFound, (await rig.Service.ReadAsync(Guid.NewGuid())).Status);
        var rejected = Request(AccountingSourceDocumentKindsV1.ExpenseClaimPayment);
        var reversal = new Rig(rejected with { Finance = rejected.Finance! with { ReversesSourceId = Guid.NewGuid(), ReversesSourceVersion = "1" } });
        Assert.Equal(AccountingApiStatus.NotFound, (await reversal.Service.ReadAsync(reversal.Document)).Status);
        Assert.Equal(AccountingApiStatus.NotFound, (await reversal.Split(Line(1), Line(2))).Status);
    }

    /// <summary>The server names the smallest amount of the company's money profile, so 0.01 is not written anywhere else.</summary>
    [Theory]
    [InlineData(2, "0.01")]
    [InlineData(3, "0.001")]
    public async Task The_VAT_warning_tolerance_is_one_unit_of_the_money_profiles_last_decimal(int scale, string tolerance)
    {
        var rig = new Rig(Request(AccountingSourceDocumentKindsV1.ExpenseClaimOffset)) { Scale = scale };

        Assert.Equal(tolerance, (await rig.Service.ReadAsync(rig.Document)).Resource!.VatWarningTolerance);
    }

    [Fact]
    public void Neither_the_person_who_separated_the_VAT_nor_anyone_without_that_record_approves()
    {
        AccountingExpenseVatSplitRulesV1.RequireOtherApprover(Actor.ToString("D"), Recorder);
        foreach (var preparer in new[] { null, "", Guid.Empty.ToString("D"), Actor.ToString("D"), Actor.ToString("D").ToUpperInvariant() })
        {
            Assert.Equal("source_voucher_approval_refused",
                Assert.Throws<AccountingStoreException>(() => AccountingExpenseVatSplitRulesV1.RequireOtherApprover(preparer, Actor)).Code);
        }
    }

    private static (AccountingApiStatus, string?) Status(AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> answer) => (answer.Status, answer.Code);

    private static (string, string) Outcome(AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1> answer) => (answer.Resource!.Outcome, answer.Resource.ReasonCode);

    private static SplitAccountingExpenseClaimVatLineV1 Line(int number, params (string Code, string Amount)[] vat) =>
        new(number, [.. vat.Select(part => new SplitAccountingExpenseClaimVatPartV1(part.Code, part.Amount))]);

    private static AccountingSourceDocumentAdmissionRequestV1 Request(string kind) => Request(kind, Sales);

    private static AccountingSourceDocumentAdmissionRequestV1 Request(string kind, Guid? department)
    {
        var payment = kind == AccountingSourceDocumentKindsV1.ExpenseClaimPayment;
        var source = Guid.Parse("a7800000-0000-4000-8000-0000000000ea");
        var totals = new AccountingSourceDocumentTotalsV1("4200", "0", "0", "4200");
        return new(Company, "SENTETIK-consumer", "SENTETIK-event", null, AccountingSourceDocumentKindsV1.FinanceMovementKey(kind, source, 1), kind,
            AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, source, "1"), source, 1, Recorder, Guid.Empty, SettingsCurrencyIdentitiesV1.TurkishLira,
            null, new(2026, 12, 23), null, totals, totals, [], Finance: new(payment ? "cash" : null, payment ? Cash : null, null, null, null, null, null,
                EmployeeId: Employee, Expense: new(source, [new(1, Fuel, Fuel, Day, "3000", null, department, null), new(2, Meal, Meal, Day, "1200", null, department, null)])));
    }

    private sealed class Rig : IAccountingSourceDocumentAdmissionStoreV1, IAccountingFinanceDocumentAccountReaderV1, IAccountingSourceDocumentAdmissionAuthorityV1,
        IAccountingPostingAccountMappingResolverV1, IAccountingWaitingSourceDocumentReadV1, IAccountingCommandLog, ISettingsTaxRateListReaderV1,
        ISettingsPrerequisiteProvider, IErpAuthorityRevalidationService, ICurrentUser
    {
        private readonly AccountingSourceDocumentAdmissionRequestV1 held;

        public Rig(AccountingSourceDocumentAdmissionRequestV1 held)
        {
            this.held = held;
            var company = new CompanyContext();
            company.Set(Company);
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK-split", null, "Web", null, null);
            Service = new(this, new AccountingSourceDocumentAdmissionServiceV1(this, this, this, company, correlation, financeAccounts: this), this, this,
                new AccountingAmountScaleVerifier(this), this, company, this, correlation);
        }

        public Guid Document => held.SourceDocumentId;

        public AccountingExpenseVatSplitServiceV1 Service { get; }

        public List<AccountingSourceDocumentAdmissionWriteV1> Writes { get; } = [];

        public List<AccountingFinanceAccountQuestionV1> Questions { get; } = [];

        public List<(string, string, string?)> VatQuestions { get; } = [];

        public Guid Missing { get; set; }

        public long VatVersion { get; init; } = 3;

        public bool AlreadyDrafted { get; init; }

        public int Grants { get; set; } = int.MaxValue;

        public int Scale { get; init; } = 2;

        public TaxRateListEntryViewV1[] Rates { get; init; } = [new("0", "SENTETIK 0", 0m), new("20", "SENTETIK 20", 20m)];

        public Task<AccountingApiResult<AccountingWaitingSourceDocumentRetryResultV1>> Split(params SplitAccountingExpenseClaimVatLineV1[] lines) =>
            Service.SplitAsync(Document, new(lines), "SENTETIK-1");

        public Task<bool> HasAdvanceVoucherAsync(Guid companyId, AccountingAdvanceSourceV1 source, CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<AccountingFinanceAccountAnswerV1?> ReadAccountsAsync(Guid companyId, DateOnly businessDate,
            IReadOnlyList<AccountingFinanceAccountQuestionV1> questions, CancellationToken cancellationToken)
        {
            Questions.AddRange(questions);
            return Task.FromResult<AccountingFinanceAccountAnswerV1?>(new(3, [.. questions.Select(question =>
                (question.ExpenseItemId == Fuel ? FuelAccount : question.ExpenseItemId == Meal ? MealAccount : question.MappingKey == "cash" ? CashAccount : AdvanceAccount)
                    is var account && account != Missing ? account : (Guid?)null)]));
        }

        public Task<AccountingPostingAccountMappingResolutionV1> ResolveAsync(Guid companyId, string purpose, DateOnly businessDate,
            string mappingKey, string? itemType, string? linePurpose, bool? isExport, string? vatRateCode, CancellationToken cancellationToken = default)
        {
            VatQuestions.Add((purpose, mappingKey, vatRateCode));
            return Task.FromResult(Missing == VatAccount
                ? AccountingPostingAccountMappingResolutionV1.Unmapped(VatVersion)
                : AccountingPostingAccountMappingResolutionV1.Mapped(VatAccount, VatVersion));
        }

        public Task<AccountingPostingAccountMappingResolutionV1> ResolveForLinePurposeAsync(Guid companyId, string purpose, DateOnly businessDate,
            string mappingKey, string linePurpose, string? itemType, bool? isExport, string? vatRateCode,
            CancellationToken cancellationToken = default) => throw new InvalidOperationException();

        public Task<AccountingSourceDocumentAdmissionRecordV1?> FindAdmissionAsync(string keyHash, string documentKind, Guid invoiceId,
            long finalizedVersion, CancellationToken cancellationToken = default) => Task.FromResult<AccountingSourceDocumentAdmissionRecordV1?>(!AlreadyDrafted ? null
            : new(held.SourceDocumentId, documentKind, invoiceId, finalizedVersion, keyHash, StoredHash(), AccountingSourceDocumentAdmissionStatusV1.Admitted,
                "admitted", Guid.NewGuid(), 2, 2, "SENTETIK"));

        /// <summary>The hash the service itself computes for the held content.</summary>
        private string StoredHash()
        {
            var probe = new Rig(held);
            probe.Split(Line(1), Line(2)).GetAwaiter().GetResult();
            return probe.Writes[0].RequestHash;
        }

        public Task<AccountingSourceDocumentAdmissionRecordV1> WriteAsync(AccountingSourceDocumentAdmissionWriteV1 write, CancellationToken cancellationToken = default)
        {
            Writes.Add(write);
            return Task.FromResult(new AccountingSourceDocumentAdmissionRecordV1(write.Request.SourceDocumentId, write.Request.DocumentKind,
                write.Request.InvoiceId, write.Request.FinalizedVersion, write.KeyHash, write.RequestHash, write.Status, write.ReasonCode,
                write.Draft?.DraftId, 1, 1, write.Metadata.CorrelationId));
        }

        public Task<AccountingSourceDocumentAuthorityAnswerV1> CheckAsync(Guid companyId, string actorId, string documentKind, Guid sourceDocumentId,
            CancellationToken cancellationToken) => Task.FromResult(new AccountingSourceDocumentAuthorityAnswerV1(AccountingSourceDocumentAuthorityDecisionV1.Allowed, "SENTETIK", []));

        public Task<string?> ReadHeldRequestAsync(Guid sourceDocumentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(sourceDocumentId == Document && (SentBack || Writes.Count == 0) ? AccountingWaitingSourceDocumentV1.Freeze(held) : null);

        /// <summary>The voucher of the last write was sent back, so the document waits again.</summary>
        public bool SentBack { get; set; }

        public Task<IReadOnlyList<Guid>> ListAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException();

        public Task<AccountingCommandRecord?> FindCommandAsync(string commandName, string keyHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Writes.SelectMany(write => write.Preparation!.Commands).SingleOrDefault(command => command.CommandName == commandName && command.IdempotencyKeyHash == keyHash));

        public Task RecordCommandAsync(AccountingCommandRecord record, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The command is stored only together with its draft.");

        public Task<SettingsTaxRateListResolutionV1> GetRateListAsync(string kind, DateOnly on, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsTaxRateListResolutionV1(Company, kind, on, Rates.Length == 0 ? TaxResolutionStatesV1.Unresolved : TaxResolutionStatesV1.Resolved,
                Rates.Length == 0 ? null : 1, Rates.Length == 0 ? null : on, Rates, Rates.Length == 0 ? TaxRateListReasonsV1.RateListMissing : null));

        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MoneyProfileV1(Company, currencyId, "SYN", operation, new ProfileVersionV1(Guid.NewGuid(), 1), Scale, IsActive: true,
                EffectiveFrom: new DateOnly(2026, 1, 1), EffectiveThrough: null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public bool IsAuthenticated => true;

        public string UserId => Actor.ToString("D");

        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };

        public bool CanAccessCompany(Guid companyId) => companyId == Company;

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Grants-- > 0 && permission == NormalJournalPermissionNamesV1.DraftCreate
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }
}
