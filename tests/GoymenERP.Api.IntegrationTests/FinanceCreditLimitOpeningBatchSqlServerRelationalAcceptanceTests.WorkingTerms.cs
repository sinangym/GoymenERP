using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Peşin müşteri kuralı, Adım 1 on the credit limit opening file,
/// against a REAL SQL Server: "Pesin" with a limit above 0 is an ERROR (it was a warning); "Pesin, 0" on an account with a live
/// limit (or a pending limit proposal) is an ERROR (0 removes nothing); the approval writes every line's working terms with the
/// file as its audited source, re-checks them at approval (a change after submission is stale), and a limit line is applied
/// only while the account is Credit. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceCreditLimitOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_opening_file_refuses_a_cash_customer_with_a_limit_and_a_cash_zero_line_over_a_live_limit()
    {
        await using var run = await Run.StartAsync();
        run.Customer("120.01.SNT401", "SENTETIK PESIN LIMITLI", "CAR-000401");
        var live = run.Customer("120.01.SNT402", "SENTETIK CANLI LIMIT", "CAR-000402");
        run.Customer("120.01.SNT403", "SENTETIK BOS SEKIL", "CAR-000403");
        await run.SeedLimitAsync(live, "500", Try);

        await using var scope = run.Open(CompanyA, Preparer);
        var preview = await scope.Service.PreviewAsync("SENTETIK-pesin.csv", Csv(
            "CAR-000401,,Pesin,TRY,2000,,",
            "CAR-000402,,Pesin,TRY,0,,",
            "CAR-000403,,,TRY,0,,"), default);
        Assert.Equal([
                (2, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerHasLimit),
                (3, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLiveLimit),
                (4, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.Required)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.DoesNotContain(preview.Warnings, warning => warning.Code == FinanceCreditLimitOpeningBatchCodesV1.CashCustomerHasLimit);
        var single = Csv("CAR-000401,,Pesin,TRY,2000,,");
        var singlePreview = await scope.Service.PreviewAsync("SENTETIK-pesin-tek.csv", single, default);
        Assert.Equal((422, FinanceCreditLimitOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
            () => scope.Service.SubmitAsync("SENTETIK-pesin-tek.csv", single, singlePreview.ContentSha256, scope.Context,
                Key("pesin"), default))));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditLimitOpeningBatches"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyWorkingTerms"));
    }

    [SqlServerFact]
    public async Task The_opening_file_approval_writes_each_lines_working_terms_from_the_file_with_its_source()
    {
        await using var run = await Run.StartAsync();
        var credit = run.Customer("120.01.SNT411", "SENTETIK VADELI", "CAR-000411");
        var cash = run.Customer("120.01.SNT412", "SENTETIK PESIN", "CAR-000412");
        var zero = run.Customer("120.01.SNT413", "SENTETIK VADELI SIFIR", "CAR-000413");
        var result = await ApproveFileAsync(run, "sekil", Csv(
            "CAR-000411,,Vadeli,TRY,900,,SENTETIK vadeli",
            "CAR-000412,,Pesin,TRY,0,,SENTETIK pesin",
            "CAR-000413,,Vadeli,TRY,0,,"), Approver);
        Assert.Equal((1, 1), (result.AppliedLines, result.TotalLines));

        // One approved record per account, from the file (source 3, the batch and line), under the approver.
        Assert.Equal($"{FinancePartyWorkingTermsStore.Credit}|3|1|SENTETIK-onaylayan|{result.Batch.BatchId:D}#2", await run.ScalarAsync<string>(
            "SELECT CONCAT(Terms, '|', Source, '|', AccountRevision, '|', DecidedBy COLLATE DATABASE_DEFAULT, '|', SourceReference) "
            + "FROM finance.PartyWorkingTerms "
            + "WHERE CompanyAccountId = @a AND Status = 2", ("@a", credit.CompanyAccountId)));
        Assert.Equal(FinancePartyWorkingTermsStore.Cash, await run.ScalarAsync<int>(
            "SELECT Terms FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a AND Status = 2", ("@a", cash.CompanyAccountId)));
        Assert.Equal(FinancePartyWorkingTermsStore.Credit, await run.ScalarAsync<int>(
            "SELECT Terms FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a AND Status = 2", ("@a", zero.CompanyAccountId)));
        // The cash customer got no limit; the limit line's limit is recorded on the Credit account.
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a", ("@a", cash.CompanyAccountId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND Status = 2", ("@a", credit.CompanyAccountId)));
        // The audit names the file as the source.
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.working-terms.opening-batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%SENTETIK-sekil.csv%' AND ApprovalContextJson LIKE N'%\"preparedBy\":\"SENTETIK-hazirlayan\"%'"));

        // A second file with the same terms writes nothing new for the unchanged accounts.
        await ApproveFileAsync(run, "ayni", Csv("CAR-000412,,Pesin,TRY,0,,"), Approver);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyWorkingTerms WHERE CompanyAccountId = @a", ("@a", cash.CompanyAccountId)));
    }

    [SqlServerFact]
    public async Task The_opening_file_approval_rechecks_working_terms_and_a_cash_line_over_a_limit_set_after_submission()
    {
        await using var run = await Run.StartAsync();
        var cash = run.Customer("120.01.SNT421", "SENTETIK SONRADAN LIMIT", "CAR-000421");
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        var file = Csv("CAR-000421,,Pesin,TRY,0,,");
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-sonra.csv", file, default);
            Assert.Empty(preview.Issues);
            submitted = (await scope.Service.SubmitAsync("SENTETIK-sonra.csv", file, preview.ContentSha256, scope.Context, Key("sonra"),
                default)).View;
        }

        // After the submission the account got a limit (a legacy NotSelected account): the cash line is stale at approval.
        await run.SeedLimitAsync(cash, "300", Try);
        var approve = new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stale = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("sonra-onay"), default));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.Stale), Refusal(stale));
            Assert.Equal([(2, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.CashCustomerLiveLimit)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyWorkingTerms"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT Status FROM finance.CreditLimitOpeningBatches"));

        // A working terms change after the submission makes a line stale too.
        await run.ExecuteAsync("""
            INSERT INTO finance.PartyWorkingTerms (Id, CompanyId, PartyId, CompanyAccountId, Terms, Status, Source, Reason,
                BaseRevision, AccountRevision, Version, LimitFence, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, UpdatedAtUtc)
            VALUES (NEWID(), @company, @party, @account, 1, 2, 1, N'SENTETIK', 0, 1, 1, 0, N'SENTETIK-kart', SYSDATETIMEOFFSET(),
                N'SENTETIK-kart', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            UPDATE finance.PartyCreditLimits SET Status = 4, SupersededAtUtc = SYSDATETIMEOFFSET(), Version = Version + 1
                WHERE CompanyAccountId = @account AND Status = 2;
            """, ("@company", CompanyA), ("@party", cash.PartyId), ("@account", cash.CompanyAccountId));
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stale = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("sonra-onay-2"), default));
            Assert.Equal([(2, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.WorkingTermsChanged)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }
    }

    [SqlServerFact]
    public async Task An_approved_files_limit_line_is_not_applied_once_the_account_turned_cash()
    {
        await using var run = await Run.StartAsync();
        var account = run.Customer("120.01.SNT431", "SENTETIK YARIS", "CAR-000431");
        var file = Csv("CAR-000431,,Vadeli,TRY,700,,");
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-yaris.csv", file, default);
            submitted = (await scope.Service.SubmitAsync("SENTETIK-yaris.csv", file, preview.ContentSha256, scope.Context, Key("yaris"),
                default)).View;
        }

        // After the approval wrote Credit and before the line's limit is applied, the account turns Cash (a race).
        run.OnResolve(calls => calls == 2 ? run.ExecuteAsync("""
            UPDATE finance.PartyWorkingTerms SET Status = 4, SupersededAtUtc = SYSDATETIMEOFFSET(), Version = Version + 1
                WHERE CompanyAccountId = @account AND Status = 2;
            INSERT INTO finance.PartyWorkingTerms (Id, CompanyId, PartyId, CompanyAccountId, Terms, Status, Source, Reason,
                BaseRevision, AccountRevision, Version, LimitFence, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, UpdatedAtUtc)
            VALUES (NEWID(), @company, @party, @account, 2, 2, 1, N'SENTETIK', 1, 2, 1, 0, N'SENTETIK-kart', SYSDATETIMEOFFSET(),
                N'SENTETIK-kart', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@party", account.PartyId), ("@account", account.CompanyAccountId)) : Task.CompletedTask);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(() => scope.Service.DecideAsync(
                submitted.BatchId, new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null),
                scope.Context, Key("yaris-onay"), default));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(2, FinanceCreditLimitOpeningBatchCodesV1.WorkingTermsNotCredit)],
                stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        }

        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a", ("@a", account.CompanyAccountId)));
    }
}
