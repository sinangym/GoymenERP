using System.Text.Json;
using System.Text.Json.Nodes;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// AG-067: one finalised customer return is one admission offer of the returned amounts and one mirrored voucher plan; nothing is
/// posted from totals, another company has no effect and a waiting configuration is retried, not dropped.
/// </summary>
public sealed class AccountingSalesReturnInvoiceFinalizedInboxConsumerV1Tests
{
    private static readonly Guid CompanyA = Guid.Parse("a0000000-0000-0000-0000-0000000067a1");
    private static readonly Guid CompanyB = Guid.Parse("b0000000-0000-0000-0000-0000000067b1");
    private static readonly Guid ReturnId = Guid.Parse("10000000-0000-0000-0000-0000000067c1");
    private static readonly Guid OriginalInvoiceId = Guid.Parse("20000000-0000-0000-0000-0000000067c2");
    private static readonly Guid FinalizedBy = Guid.Parse("60000000-0000-0000-0000-0000000067c6");
    private static readonly Guid EventId = Guid.Parse("70000000-0000-0000-0000-0000000067c7");

    [Fact]
    public void A_partial_return_offers_only_the_returned_amount_under_the_returns_own_identity()
    {
        var request = Read(Payload());

        Assert.Equal("sales-return-invoice", request.DocumentKind);
        Assert.Equal($"sales-return-invoice-accounting:{ReturnId:D}:4", request.IdempotencyKey);
        Assert.Equal(ReturnId, request.SourceDocumentId);
        Assert.Equal(ReturnId, request.InvoiceId);
        Assert.NotEqual(OriginalInvoiceId, request.InvoiceId);
        Assert.Equal(FinalizedBy, request.SourceActorId);
        Assert.Equal(new DateOnly(2026, 12, 21), request.DocumentDate);
        Assert.Equal("SENTETIK-IADE-1", request.OfficialInvoiceNo);
        Assert.Equal(new AccountingSourceDocumentTotalsV1("100", "20", "0", "120"), request.DocumentTotals);
        Assert.Equal(request.DocumentTotals, request.FunctionalTotals);
        Assert.Equal(new AccountingSourceDocumentLineV1(1, null, "sales-return", null, "20", "100", "20", "0"),
            Assert.Single(request.Lines));
    }

    [Fact]
    public void The_plan_credits_the_receivable_and_debits_revenue_and_vat_and_names_the_return_on_every_line()
    {
        var plan = AccountingSalesReturnVoucherPlanV1.Plan(Read(Payload()));

        Assert.Null(plan.RefusalReason);
        Assert.Collection(plan.Lines,
            line => AssertLine(line, AccountingPostingAccountMappingKeysV1.Receivable, AccountingSourceDocumentSidesV1.Credit, 120m),
            line => AssertLine(line, AccountingPostingAccountMappingKeysV1.Revenue, AccountingSourceDocumentSidesV1.Debit, 100m),
            line => AssertLine(line, AccountingPostingAccountMappingKeysV1.VatOutput, AccountingSourceDocumentSidesV1.Debit, 20m));
        Assert.Equal("20", plan.Lines[2].VatRateCode);
        Assert.All(plan.Lines, line => Assert.Equal("sales-return", line.LinePurpose));
    }

    [Fact]
    public void A_foreign_currency_return_is_planned_in_TL_at_its_locked_rate()
    {
        var request = Read(Payload(node =>
        {
            node["rate"] = 40m;
            node["functionalNet"] = 4000m;
            node["functionalVat"] = 800m;
            node["functionalWithholding"] = 0m;
            node["functionalLineTotal"] = 4800m;
            var line = node["lines"]![0]!;
            line["functionalNet"] = 4000m;
            line["functionalVat"] = 800m;
            line["functionalWithholding"] = 0m;
        }));

        Assert.Equal("40", request.ExchangeRate);
        Assert.Equal("120", request.DocumentTotals.Payable);
        Assert.Equal([4800m, 4000m, 800m], AccountingSalesReturnVoucherPlanV1.Plan(request).Lines.Select(line => line.Amount));
    }

    [Fact]
    public void A_withheld_return_mirrors_the_full_vat_and_its_counter_line()
    {
        var plan = AccountingSalesReturnVoucherPlanV1.Plan(Read(Payload(node =>
        {
            node["withholding"] = 6m;
            node["lineTotal"] = 114m;
            node["lines"]![0]!["withholding"] = 6m;
        })));

        Assert.Equal([("receivable", 2, 114m), ("revenue", 1, 100m), ("vat-output", 1, 20m), ("withholding-receivable", 2, 6m)],
            plan.Lines.Select(line => (line.MappingKey, line.Side, line.Amount)));
    }

    [Fact]
    public void Inconsistent_totals_or_another_document_kind_produce_no_line()
    {
        var mismatch = AccountingSalesReturnVoucherPlanV1.Plan(Read(Payload(node => node["net"] = 99m)));
        var sale = AccountingSalesReturnVoucherPlanV1.Plan(
            Read(Payload()) with { DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice });

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.TotalsMismatch, mismatch.RefusalReason);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.DocumentKindUnsupported, sale.RefusalReason);
        Assert.Empty(mismatch.Lines);
        Assert.Empty(sale.Lines);
    }

    [Fact]
    public void A_kurus_drift_between_the_line_total_and_its_parts_waits_for_a_rule_and_is_not_booked_to_a_guessed_account()
    {
        // SAT-D292 (5) prorates every amount type separately, so a return total may differ from net + VAT - withholding.
        var plan = AccountingSalesReturnVoucherPlanV1.Plan(Read(Payload(node => node["lineTotal"] = 120.01m)));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnTotalDifferencePending, plan.RefusalReason);
        Assert.Empty(plan.Lines);
    }

    [Fact]
    public void A_negative_rounding_residue_of_the_last_partial_return_waits_and_an_unreadable_amount_stays_a_content_fault()
    {
        // 0.05 VAT over 7 pieces returned one by one: 6 x 0.01 leaves -0.01 for the last return.
        var residue = Read(Payload(node =>
        {
            node["vat"] = -0.01m;
            node["lineTotal"] = 99.99m;
            node["lines"]![0]!["vat"] = -0.01m;
        }));
        var unreadable = residue with { Lines = [residue.Lines[0] with { Net = "1e2" }] };
        var sale = residue with { DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice };

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnResiduePending,
            AccountingSalesReturnVoucherPlanV1.Plan(residue).RefusalReason);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.AmountInvalid,
            AccountingSalesReturnVoucherPlanV1.Plan(unreadable).RefusalReason);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.AmountInvalid,
            AccountingSourceDocumentVoucherPlanV1.Plan(sale).RefusalReason);
    }

    [Fact]
    public void A_withholding_residue_above_the_vat_waits_on_a_return_and_stays_refused_on_a_sale()
    {
        var residue = Read(Payload(node =>
        {
            node["vat"] = 0.01m;
            node["withholding"] = 0.02m;
            node["lineTotal"] = 99.99m;
            node["lines"]![0]!["vat"] = 0.01m;
            node["lines"]![0]!["withholding"] = 0.02m;
        }));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnResiduePending,
            AccountingSalesReturnVoucherPlanV1.Plan(residue).RefusalReason);
        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.WithholdingExceedsVat, AccountingSourceDocumentVoucherPlanV1.Plan(
            residue with { DocumentKind = AccountingSourceDocumentKindsV1.SalesInvoice }).RefusalReason);
    }

    [Fact]
    public async Task An_unavailable_Accounting_never_completes_the_return_delivery()
    {
        var error = await Assert.ThrowsAsync<AccountingInvoiceJournalRetryException>(() =>
            new AccountingSalesReturnInvoiceFinalizedInboxConsumer(
                    new SyntheticPort(AccountingSourceDocumentAdmissionAnswerV1.Unavailable), new FixedCompany(CompanyA))
                .HandleAsync(Event(Payload()), CancellationToken.None));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.Unavailable, error.Reason);
    }

    [Fact]
    public async Task A_waiting_return_that_Accounting_holds_completes_its_delivery()
    {
        var port = new SyntheticPort(AccountingSourceDocumentAdmissionAnswerV1.Refused(
            AccountingSourceDocumentAdmissionReasonsV1.MappingPending, retryable: true) with { Parked = true });

        await new AccountingSalesReturnInvoiceFinalizedInboxConsumer(port, new FixedCompany(CompanyA))
            .HandleAsync(Event(Payload()), CancellationToken.None);

        Assert.Single(port.Requests);
    }

    /// <summary>
    /// The payload shape Sales publishes (field names of <c>SalesStore.CustomerReturnFinalizedPayload</c>, SENTETIK values),
    /// with a known and an unknown item type. No export scenario is published, so it stays unknown.
    /// </summary>
    [Fact]
    public void The_published_sales_payload_is_read_field_by_field()
    {
        const string payload = """
            {"customerReturnId":"10000000-0000-0000-0000-0000000067c1","companyId":"a0000000-0000-0000-0000-0000000067a1","version":4,
            "originalInvoiceId":"20000000-0000-0000-0000-0000000067c2","originalDocumentNo":"SENTETIK-FATURA-1",
            "shipmentId":"50000000-0000-0000-0000-0000000067c5","customerDocumentNo":"SENTETIK-IADE-1","customerDocumentDate":"2026-12-21",
            "partyId":"30000000-0000-0000-0000-0000000067c3","companyAccountId":"90000000-0000-0000-0000-0000000067c9",
            "currencyId":"40000000-0000-0000-0000-0000000067c4","amountScale":2,"rate":30,
            "functionalCurrencyId":"40000000-0000-0000-0000-0000000067d4","functionalScale":2,
            "net":150.00,"vat":25.00,"withholding":0.00,"lineTotal":175.00,
            "functionalNet":4500.00,"functionalVat":750.00,"functionalWithholding":0.00,"functionalLineTotal":5250.00,
            "finalizedBy":"60000000-0000-0000-0000-0000000067c6","finalizedAtUtc":"2026-12-21T09:00:00+00:00",
            "financeAcceptanceId":"10000000-0000-0000-0000-0000000067c1","drift":0.00,"functionalDrift":0.00,
            "lines":[
            {"lineNo":1,"vatPercent":20,"net":100.00,"vat":20.00,"withholding":0.00,"lineTotal":120.00,"drift":0.00,
            "functionalNet":3000.00,"functionalVat":600.00,"functionalWithholding":0.00,"functionalLineTotal":3600.00,"functionalDrift":0.00,
            "itemType":"Scrap","buyerSituation":"Standard"},
            {"lineNo":2,"vatPercent":10,"net":50.00,"vat":5.00,"withholding":0.00,"lineTotal":55.00,"drift":0.00,
            "functionalNet":1500.00,"functionalVat":150.00,"functionalWithholding":0.00,"functionalLineTotal":1650.00,"functionalDrift":0.00,
            "itemType":null,"buyerSituation":null}]}
            """;

        var request = Read(payload.Replace("a0000000-0000-0000-0000-0000000067a1", CompanyA.ToString("D"), StringComparison.Ordinal));

        Assert.Equal((ReturnId, 4L, FinalizedBy, "30", new DateOnly(2026, 12, 21)), (request.SourceDocumentId, request.FinalizedVersion,
            request.SourceActorId, request.ExchangeRate, request.DocumentDate));
        Assert.Equal(new AccountingSourceDocumentTotalsV1("150", "25", "0", "175"), request.DocumentTotals);
        Assert.Equal(new AccountingSourceDocumentTotalsV1("4500", "750", "0", "5250"), request.FunctionalTotals);
        Assert.Equal(
            [
                new AccountingSourceDocumentLineV1(1, "Scrap", "sales-return", null, "20", "3000", "600", "0"),
                new AccountingSourceDocumentLineV1(2, null, "sales-return", null, "10", "1500", "150", "0"),
            ],
            request.Lines);
        Assert.Equal([5250m, 3000m, 1500m, 150m, 600m], AccountingSalesReturnVoucherPlanV1.Plan(request).Lines.Select(line => line.Amount));
    }

    [Theory]
    [InlineData("customerDocumentDate", "return_document_date_missing")]
    [InlineData("finalizedBy", "finalized_by_missing")]
    [InlineData("originalInvoiceId", "invalid_payload")]
    [InlineData("vat", "invalid_payload")]
    public void A_missing_fact_is_a_visible_permanent_failure_and_is_never_guessed(string key, string code)
    {
        var error = Assert.Throws<OutboxPermanentFailureException>(() => Read(Payload(node => node.Remove(key))));

        Assert.Equal(code, error.Code);
    }

    [Fact]
    public void A_return_without_lines_is_offered_as_waiting_and_is_never_posted_from_its_totals()
    {
        var plan = AccountingSalesReturnVoucherPlanV1.Plan(Read(Payload(node => node.Remove("lines"))));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.ReturnLinesPending, plan.RefusalReason);
        Assert.Empty(plan.Lines);
    }

    [Fact]
    public void A_line_without_its_vat_rate_is_refused()
    {
        var error = Assert.Throws<OutboxPermanentFailureException>(() =>
            Read(Payload(node => node["lines"]![0]!.AsObject().Remove("vatPercent"))));

        Assert.Equal("invalid_payload", error.Code);
    }

    [Fact]
    public async Task Another_company_never_reaches_the_admission_port()
    {
        var port = new SyntheticPort(AccountingSourceDocumentAdmissionAnswerV1.Unavailable);
        var ambient = new AccountingSalesReturnInvoiceFinalizedInboxConsumer(port, new FixedCompany(CompanyB));
        var payload = new AccountingSalesReturnInvoiceFinalizedInboxConsumer(port, new FixedCompany(CompanyA));

        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => ambient.HandleAsync(Event(Payload()), CancellationToken.None));
        await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            payload.HandleAsync(Event(Payload(node => node["companyId"] = CompanyB)), CancellationToken.None));

        Assert.Empty(port.Requests);
    }

    [Fact]
    public async Task A_second_delivery_offers_the_same_key_and_content()
    {
        var draft = Guid.Parse("80000000-0000-0000-0000-0000000067c8");
        var port = new SyntheticPort(AccountingSourceDocumentAdmissionAnswerV1.Admitted(draft, false),
            AccountingSourceDocumentAdmissionAnswerV1.Admitted(draft, true));
        var consumer = new AccountingSalesReturnInvoiceFinalizedInboxConsumer(port, new FixedCompany(CompanyA));

        await consumer.HandleAsync(Event(Payload()), CancellationToken.None);
        await consumer.HandleAsync(Event(Payload()), CancellationToken.None);

        Assert.Equal(2, port.Requests.Count);
        Assert.Equal(JsonSerializer.Serialize(port.Requests[0]), JsonSerializer.Serialize(port.Requests[1]));
    }

    [Theory]
    [InlineData(AccountingSourceDocumentAdmissionReasonsV1.MappingPending, true)]
    [InlineData(AccountingSourceDocumentAdmissionReasonsV1.ReturnTotalDifferencePending, true)]
    [InlineData(AccountingSourceDocumentAdmissionReasonsV1.ReturnResiduePending, true)]
    [InlineData(AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied, false)]
    [InlineData(AccountingSourceDocumentAdmissionReasonsV1.DocumentKindUnsupported, false)]
    public async Task A_configuration_gap_is_retried_and_not_dropped(string reason, bool retryable)
    {
        var consumer = new AccountingSalesReturnInvoiceFinalizedInboxConsumer(
            new SyntheticPort(AccountingSourceDocumentAdmissionAnswerV1.Refused(reason, retryable: retryable)), new FixedCompany(CompanyA));

        var error = await Assert.ThrowsAsync<AccountingInvoiceJournalRetryException>(() =>
            consumer.HandleAsync(Event(Payload()), CancellationToken.None));

        Assert.Equal(reason, error.Reason);
    }

    [Fact]
    public async Task A_content_conflict_is_final()
    {
        var consumer = new AccountingSalesReturnInvoiceFinalizedInboxConsumer(new SyntheticPort(
            AccountingSourceDocumentAdmissionAnswerV1.Refused(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict)),
            new FixedCompany(CompanyA));

        var error = await Assert.ThrowsAsync<OutboxPermanentFailureException>(() =>
            consumer.HandleAsync(Event(Payload()), CancellationToken.None));

        Assert.Equal(AccountingSourceDocumentAdmissionReasonsV1.IdempotencyConflict, error.Code);
    }

    private static void AssertLine(AccountingSourceDocumentPlannedLineV1 line, string key, int side, decimal amount)
    {
        Assert.Equal(key, line.MappingKey);
        Assert.Equal(side, line.Side);
        Assert.Equal(amount, line.Amount);
    }

    private static AccountingSourceDocumentAdmissionRequestV1 Read(string payload) =>
        AccountingSalesReturnInvoiceFinalizedInboxConsumer.Read(Event(payload), new FixedCompany(CompanyA));

    private static WorkInboxEventV1 Event(string payload) => new(AccountingSalesReturnInvoiceFinalizedInboxV1.SourceName, EventId, CompanyA,
        AccountingSalesReturnInvoiceFinalizedInboxV1.EventType, 1, payload, new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero),
        "synthetic-ag-067", null);

    /// <summary>1,000 TL original, 100 TL + 20 TL VAT returned; the published keys plus the proposed <c>lines</c>.</summary>
    private static string Payload(Action<JsonObject>? change = null)
    {
        var node = JsonSerializer.SerializeToNode(new
        {
            customerReturnId = ReturnId,
            companyId = CompanyA,
            version = 4,
            originalInvoiceId = OriginalInvoiceId,
            originalDocumentNo = "SENTETIK-FATURA-1",
            shipmentId = (Guid?)null,
            customerDocumentNo = "SENTETIK-IADE-1",
            customerDocumentDate = new DateOnly(2026, 12, 21),
            partyId = Guid.Parse("30000000-0000-0000-0000-0000000067c3"),
            companyAccountId = Guid.Parse("90000000-0000-0000-0000-0000000067c9"),
            currencyId = Guid.Parse("40000000-0000-0000-0000-0000000067c4"),
            amountScale = 2,
            rate = (decimal?)null,
            net = 100.00m,
            vat = 20.00m,
            withholding = 0.00m,
            lineTotal = 120.00m,
            functionalNet = (decimal?)null,
            functionalVat = (decimal?)null,
            functionalWithholding = (decimal?)null,
            functionalLineTotal = (decimal?)null,
            finalizedBy = FinalizedBy.ToString("D"),
            financeAcceptanceId = ReturnId,
            lines = new[] { new { lineNo = 1, vatPercent = 20.00m, net = 100.00m, vat = 20.00m, withholding = 0.00m } },
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        change?.Invoke(node);
        return node.ToJsonString();
    }

    private sealed class FixedCompany(Guid companyId) : ICompanyContext
    {
        public bool IsResolved => true;

        public Guid CompanyId => companyId;

        public void Set(Guid value) => throw new NotSupportedException();
    }

    private sealed class SyntheticPort(params AccountingSourceDocumentAdmissionAnswerV1[] answers) : IAccountingSourceDocumentAdmissionPortV1
    {
        public List<AccountingSourceDocumentAdmissionRequestV1> Requests { get; } = [];

        public Task<AccountingSourceDocumentAdmissionAnswerV1> AdmitAsync(
            AccountingSourceDocumentAdmissionRequestV1 request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(answers[Math.Min(Requests.Count, answers.Length) - 1]);
        }
    }
}
