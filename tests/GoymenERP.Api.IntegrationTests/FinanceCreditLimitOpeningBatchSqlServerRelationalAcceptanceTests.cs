using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D76 (YOL-D51, YOL-D55, YOL-D78, FNS-D27, FNS-D56) against a REAL SQL Server: the customer credit limit opening batch
/// on Finance's own migrations over the host's migrated and seeded database, with Audit's real save interceptor. The Cari
/// code answer, the Settings currency candidates and the fresh authority are ISOLATED SYNTHETIC ports: no credit-limit grant
/// exists, so these tests prove the store, its constraints and its rules, not a user outcome. Every code, name, amount and
/// currency below is SENTETIK / NOT_ENV test data. A credit limit moves no money.
/// </summary>
public sealed partial class FinanceCreditLimitOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";
    private const string SecondApprover = "SENTETIK-onaylayan-2";
    private const string Reader = "SENTETIK-okur";
    private const int DownGuardNumber = 52549;
    private const string Header = "partyCode,cariUnvan,calismaSekli,currencyCode,creditLimit,belirleyen,gerekce";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Try = Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6b01");
    private static readonly Guid Eur = Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6b02");

    [SqlServerFact]
    public async Task Credit_limit_opening_batch_is_previewed_submitted_approved_by_another_person_and_recorded_once()
    {
        await using var run = await Run.StartAsync();
        var a = run.Customer("120.01.SNT001", "SENTETIK ALFA TICARET", "CAR-000101");
        var b = run.Customer("120.01.SNT002", "SENTETIK BETA SANAYI", "CAR-000102");
        var c = run.Customer("120.01.SNT003", "SENTETIK GAMA LTD", "CAR-000103");
        run.Customer("120.01.SNT004", "SENTETIK PASIF", "CAR-000104", accountActive: false);
        run.Customer("320.01.SNT005", "SENTETIK TEDARIKCI", "CAR-000105", isCustomer: false);
        // Account A already has an approved limit (revision 1): the file replaces it, as the one-step change does.
        var previous = await run.SeedLimitAsync(a, "1000", Try);

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var refused = Csv(
                "120.01.SNT999,,Vadeli,TRY,10,,",
                "120.01.SNT004,,Vadeli,TRY,10,,",
                "320.01.SNT005,,Vadeli,TRY,10,,",
                // YOL-D268: a limit over two decimals of value ("1.234" would be the ambiguous shape, refused on its own).
                "120.01.SNT001,,Kredili,GBP,1.2345,,",
                "120.01.SNT002,,Vadeli,TRY,-5,,",
                "CAR-000102,,Vadeli,TRY,5,,",
                "120.01.SNT003,,,,,,");
            var bad = await scope.Service.PreviewAsync("SENTETIK-hatali.csv", refused, default);
            Assert.Equal([
                    (2, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyUnknown),
                    (3, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.AccountInactive),
                    (4, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyNotCustomer),
                    (5, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.ValueInvalid),
                    (5, "creditLimit", FinanceCreditLimitOpeningBatchCodesV1.AmountInvalid),
                    (5, "currencyCode", FinanceCreditLimitOpeningBatchCodesV1.CurrencyUnknown),
                    (6, "creditLimit", FinanceCreditLimitOpeningBatchCodesV1.AmountInvalid),
                    (7, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyDuplicate),
                    (8, "calismaSekli", FinanceCreditLimitOpeningBatchCodesV1.Required),
                    (8, "creditLimit", FinanceCreditLimitOpeningBatchCodesV1.Required),
                    (8, "currencyCode", FinanceCreditLimitOpeningBatchCodesV1.Required)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(() => scope.Service.SubmitAsync(
                "SENTETIK-hatali.csv", refused, bad.ContentSha256, scope.Context, Key("bad"), default))).Status);
            Assert.Equal(FinanceCreditLimitOpeningBatchCodesV1.HeaderInvalid, (await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.PreviewAsync("SENTETIK.csv", Encoding.UTF8.GetBytes("sourceSystem,sourceId\nX,1\n"), default))).Code);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditLimitOpeningBatches"));

        var file = Csv(
            "120.01.SNT001,SENTETIK ALFA TICARET,Vadeli,TRY,1500.50,SENTETIK Satis Muduru,SENTETIK sik sevk",
            "CAR-000102,SENTETIK BETA SANAYI AS,Vadeli,EUR,2000,,",
            "120.01.SNT003,SENTETIK GAMA LTD,Vadeli,TRY,0,,");
        FinanceCreditLimitOpeningBatchPreviewV1 preview;
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            preview = await scope.Service.PreviewAsync("SENTETIK-limit.csv", file, default);
            Assert.Empty(preview.Issues);
            Assert.Equal((3, 1), (preview.LineCount, preview.ZeroLines));
            Assert.Equal([("EUR", 1, "2000"), ("TRY", 1, "1500.50")],
                preview.Totals.Select(total => (total.CurrencyCode, total.Lines, total.TotalLimit)));
            Assert.Equal([
                    (2, FinanceCreditLimitOpeningBatchCodesV1.LimitReplaced),
                    (3, FinanceCreditLimitOpeningBatchCodesV1.LegalNameDiffers),
                    (4, FinanceCreditLimitOpeningBatchCodesV1.LimitZeroNotRecorded)],
                preview.Warnings.Select(warning => (warning.LineNumber, warning.Code)));
            Assert.Equal(FinanceCreditLimitOpeningBatchCodesV1.HashMismatch, (await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK-limit.csv", file, new string('0', 64), scope.Context, Key("submit"), default))).Code);
            var first = await scope.Service.SubmitAsync("SENTETIK-limit.csv", file, preview.ContentSha256, scope.Context, Key("submit"), default);
            Assert.False(first.Replayed);
            submitted = first.View;
            // ADR-011: the same key and payload is a replay of the first answer with its first correlation.
            var again = await scope.Service.SubmitAsync("SENTETIK-limit.csv", file, preview.ContentSha256,
                scope.Context with { CorrelationId = "SENTETIK-other" }, Key("submit"), default);
            Assert.Equal((true, run.Correlation, submitted.BatchId), (again.Replayed, again.OriginalCorrelationId, again.View.BatchId));
            // While it waits, another file cannot carry a limit for the same customer account.
            var second = await scope.Service.PreviewAsync("SENTETIK-ikinci.csv", Csv("CAR-000101,,Vadeli,TRY,5,,"), default);
            Assert.Equal([(2, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyInOpenBatch)],
                second.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        Assert.Equal((FinanceCreditLimitOpeningBatchStatusesV1.Submitted, 1L, 3, 1, 3),
            (submitted.Status, submitted.Version, submitted.LineCount, submitted.ZeroLines, submitted.WarningCount));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyCreditLimits"));

        var approve = new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = run.Open(CompanyA, Preparer))
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("self"), default))));
        // The database refuses a self-decision too (binary collation).
        await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.CreditLimitOpeningBatches SET Status = 2, DecidedBy = SubmittedBy, DecidedAtUtc = SYSDATETIMEOFFSET()"));

        await using (var scope = run.Open(CompanyA, Approver))
        {
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.VersionConflict), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 9 }, scope.Context, Key("v9"), default))));
            // Re-validation before the approval: customer B's account went inactive after the submit; nothing changes. The
            // 0 line (C) records nothing, so it is not re-checked.
            run.SetAccountActive(c, false);
            run.SetAccountActive(b, false);
            var stale = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("stale"), default));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.Stale), Refusal(stale));
            Assert.Equal([(3, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.AccountInactive)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(1L, (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)).Version);
            run.SetAccountActive(b, true);

            var decided = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("approve"), default);
            Assert.Equal((FinanceCreditLimitOpeningBatchStatusesV1.Approved, 2, 2, 1, null),
                (decided.Result.Batch.Status, decided.Result.AppliedLines, decided.Result.TotalLines, decided.Result.Batch.ZeroLines,
                    decided.Result.Batch.ApplyFailureCode));
            // The decision's replay applies nothing more.
            var replay = await scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("approve"), default);
            Assert.Equal((true, 2), (replay.Replayed, replay.Result.AppliedLines));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            var lines = await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default);
            Assert.Equal([
                    (2, "CAR-000101", FinanceCreditLimitOpeningBatchLineStatesV1.Applied, "1000"),
                    (3, "CAR-000102", FinanceCreditLimitOpeningBatchLineStatesV1.Applied, null),
                    (4, "CAR-000103", FinanceCreditLimitOpeningBatchLineStatesV1.NotRecorded, null)],
                lines.Items.Select(line => (line.LineNumber, line.PartyCode, line.State, line.PreviousLimitAmount)));
        }

        // One approved direct record per non-zero line under the approver, in the line's own currency, exact text;
        // the earlier record is superseded; the 0 line records nothing (limit not set).
        Assert.Equal(FinancePartyCreditLimitService.Superseded, await run.ScalarAsync<int>(
            "SELECT Status FROM finance.PartyCreditLimits WHERE Id = @id", ("@id", previous)));
        Assert.Equal("1500.50|2|2|SENTETIK-onaylayan", await run.ScalarAsync<string>(
            "SELECT CONCAT(AmountText, '|', AccountRevision, '|', Status, '|', DecidedBy) FROM finance.PartyCreditLimits "
            + "WHERE CompanyAccountId = @a AND Status = 2", ("@a", a.CompanyAccountId)));
        Assert.Equal(Eur, await run.ScalarAsync<Guid>(
            "SELECT CurrencyId FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND Status = 2", ("@a", b.CompanyAccountId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a", ("@a", c.CompanyAccountId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.credit-limit.opening-batch-applied.v1'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.credit-limit.opening-batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%\"preparedBy\":\"SENTETIK-hazirlayan\"%' AND ApprovalContextJson LIKE N'%SENTETIK sik sevk%'"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.credit-limit-opening-batch.approved.v1'"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Credit_limit_opening_batch_stops_on_a_blocked_line_and_the_approver_excludes_it_with_a_reason()
    {
        await using var run = await Run.StartAsync();
        var a = run.Customer("120.01.SNT011", "SENTETIK DELTA", "CAR-000111");
        var b = run.Customer("120.01.SNT012", "SENTETIK EPSILON", "CAR-000112");
        var file = Csv("120.01.SNT011,,Vadeli,TRY,700,,", "120.01.SNT012,,Vadeli,TRY,800,,");
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-yarim.csv", file, default);
            submitted = (await scope.Service.SubmitAsync("SENTETIK-yarim.csv", file, preview.ContentSha256, scope.Context, Key("s"), default)).View;
        }

        // A limit change on account B after the approval's own re-check (a race): the line is not recorded.
        run.OnResolve(calls => calls == 2 ? run.SeedLimitAsync(b, "50", Try) : Task.CompletedTask);
        var approve = new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, scope.Context, Key("approve"), default));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(3, FinanceCreditLimitOpeningBatchCodesV1.LimitChanged)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((FinanceCreditLimitOpeningBatchStatusesV1.Approved, 1, 0, FinanceCreditLimitOpeningBatchCodesV1.LimitChanged),
                (view.Status, view.AppliedLines, view.ExcludedLines, view.ApplyFailureCode));
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
            Assert.Equal([(3, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.LimitChanged)],
                pending.Items.SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));

            var exclude = new ExcludeFinanceCreditLimitOpeningBatchLinesV1(view.Version, view.ContentSha256, [2, 3], "SENTETIK neden");
            var invalid = await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude, scope.Context, Key("x-bad"), default));
            Assert.Equal((422, FinanceCreditLimitOpeningBatchCodesV1.LinesInvalid), Refusal(invalid));
            Assert.Equal([(2, FinanceCreditLimitOpeningBatchCodesV1.LineNotPending)], invalid.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            Assert.Equal((400, FinanceCreditLimitOpeningBatchCodesV1.ReasonRequired), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(submitted.BatchId, exclude with { LineNumbers = [3], Reason = " " }, scope.Context, Key("x-r"), default))));
        }

        // The preparer (who here also holds the approve name) never excludes lines of their own file.
        await using (var scope = run.Open(CompanyA, Preparer))
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(submitted.BatchId, new ExcludeFinanceCreditLimitOpeningBatchLinesV1(2, submitted.ContentSha256, [3],
                    "SENTETIK"), scope.Context, Key("x-self"), default))));
        // Without the approve name the pending lines are not even read.
        await using (var scope = run.Open(CompanyA, Reader))
            Assert.Equal(403, (await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.ReadPendingLinesAsync(submitted.BatchId, default))).Status);

        await using (var scope = run.Open(CompanyA, SecondApprover))
        {
            var done = await scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceCreditLimitOpeningBatchLinesV1(2, submitted.ContentSha256, [3], "SENTETIK neden"), scope.Context, Key("x"), default);
            Assert.Equal((1, 1, 1, null), (done.Result.AppliedLines, done.Result.TotalLines, done.Result.Batch.ExcludedLines,
                done.Result.Batch.ApplyFailureCode));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Equal(FinanceCreditLimitOpeningBatchLineStatesV1.Excluded,
                (await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default)).Items[1].State);
        }

        // The excluded line released account B: a corrected file carries it again.
        await using (var scope = run.Open(CompanyA, Preparer))
            Assert.Empty((await scope.Service.PreviewAsync("SENTETIK-duzeltme.csv", Csv("120.01.SNT012,,Vadeli,TRY,900,,"), default)).Issues);
        Assert.Equal("700", await run.ScalarAsync<string>(
            "SELECT AmountText FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND Status = 2", ("@a", a.CompanyAccountId)));
        Assert.Equal("50", await run.ScalarAsync<string>(
            "SELECT AmountText FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a AND Status = 2", ("@a", b.CompanyAccountId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.credit-limit-opening-batch.lines-excluded.v1'"));
    }

    [SqlServerFact]
    public async Task Credit_limit_opening_batch_rejection_releases_lines_other_company_sees_nothing_and_Down_refuses_while_a_batch_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCreditLimitOpeningBatches().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        run.Customer("120.01.SNT021", "SENTETIK ZETA", "CAR-000121");
        var file = Csv("120.01.SNT021,,Vadeli,TRY,10,,");
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-ret.csv", file, default);
            submitted = (await scope.Service.SubmitAsync("SENTETIK-ret.csv", file, preview.ContentSha256, scope.Context, Key("s"), default)).View;
        }

        await using (var scope = run.Open(CompanyB, Approver))
        {
            Assert.Equal(404, (await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))).Status);
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
        }

        await using (var scope = run.Open(CompanyA, Approver))
        {
            var reject = new DecideFinanceCreditLimitOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, null);
            Assert.Equal((400, FinanceCreditLimitOpeningBatchCodesV1.ReasonRequired), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject, scope.Context, Key("r0"), default))));
            var rejected = await scope.Service.DecideAsync(submitted.BatchId, reject with { Reason = "SENTETIK duzeltilsin" }, scope.Context,
                Key("r1"), default);
            Assert.Equal((FinanceCreditLimitOpeningBatchStatusesV1.Rejected, 0), (rejected.Result.Batch.Status, rejected.Result.AppliedLines));
            Assert.Equal((409, FinanceCreditLimitOpeningBatchCodesV1.AlreadyDecided), Refusal(await Assert.ThrowsAsync<FinanceCreditLimitOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject with { ExpectedVersion = 2, Reason = "x" }, scope.Context, Key("r2"), default))));
        }

        // The rejected file's lines are released: the same file loads again under a new key.
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-ret.csv", file, default);
            Assert.Empty(preview.Issues);
            Assert.NotEqual(submitted.BatchId,
                (await scope.Service.SubmitAsync("SENTETIK-ret.csv", file, preview.ContentSha256, scope.Context, Key("s2"), default)).View.BatchId);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PartyCreditLimits"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, refused.Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CreditLimitOpeningBatches"));
    }

    [SqlServerFact]
    public async Task An_applied_credit_limit_line_lets_go_of_its_account_so_a_later_file_revises_the_limit_with_a_second_approval()
    {
        await using var run = await Run.StartAsync();
        var a = run.Customer("120.01.SNT301", "SENTETIK REVIZYON", "CAR-000301");
        var first = await ApproveFileAsync(run, "ilk", Csv("CAR-000301,,Vadeli,TRY,1000,,"), Approver);
        Assert.Equal((1, 1, 0), (first.AppliedLines, first.TotalLines, first.Batch.ExcludedLines));

        // Sinan 8 Aralık 2026 (#1189 7508619281): a lower positive value from a later opening file passes, shown with the old
        // and new limit and approved by a second person. Before the fix the applied line held the account
        // (party_in_open_batch on every later file).
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        var file = Csv("CAR-000301,,Vadeli,TRY,800,SENTETIK Satis Muduru,SENTETIK revizyon");
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK-revizyon.csv", file, default);
            Assert.Empty(preview.Issues);
            Assert.Equal([(2, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.LimitReplaced)],
                preview.Warnings.Select(warning => (warning.LineNumber, warning.Field, warning.Code)));
            submitted = (await scope.Service.SubmitAsync("SENTETIK-revizyon.csv", file, preview.ContentSha256, scope.Context,
                Key("revizyon"), default)).View;
            var waiting = await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: false, 0, 10, default);
            Assert.Equal([("TRY", "1000", "800", FinanceCreditLimitOpeningBatchLineStatesV1.Pending)],
                waiting.Items.Select(line => (line.PreviousCurrencyCode, line.PreviousLimitAmount, line.LimitAmount, line.State)));
            // While the revision waits, its line holds the account again.
            Assert.Equal([(2, "partyCode", FinanceCreditLimitOpeningBatchCodesV1.PartyInOpenBatch)],
                (await scope.Service.PreviewAsync("SENTETIK-ucuncu.csv", Csv("CAR-000301,,Vadeli,TRY,700,,"), default)).Issues
                    .Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        await using (var scope = run.Open(CompanyA, SecondApprover))
        {
            var decided = await scope.Service.DecideAsync(submitted.BatchId,
                new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context,
                Key("revizyon-onay"), default);
            Assert.Equal((1, 1, 0, null), (decided.Result.AppliedLines, decided.Result.TotalLines, decided.Result.Batch.ExcludedLines,
                decided.Result.Batch.ApplyFailureCode));
            // The first batch still reads as applied, not excluded, after its line let go of the account.
            var earlier = await scope.Service.ReadAsync(first.Batch.BatchId, forDecision: true, default);
            Assert.Equal((1, 0), (earlier.AppliedLines, earlier.ExcludedLines));
            Assert.Equal([FinanceCreditLimitOpeningBatchLineStatesV1.Applied],
                (await scope.Service.ReadLinesAsync(first.Batch.BatchId, forDecision: true, 0, 10, default)).Items.Select(line => line.State));
        }

        Assert.Equal("800|2|SENTETIK-onaylayan-2;1000|1|superseded", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(AmountText, '|', AccountRevision, '|', IIF(Status = 2, DecidedBy, N'superseded')), ';') "
            + "WITHIN GROUP (ORDER BY AccountRevision DESC) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @a",
            ("@a", a.CompanyAccountId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.CreditLimitOpeningBatchLines WHERE CompanyAccountId = @a AND Released = 1", ("@a", a.CompanyAccountId)));
    }

    private static async Task<FinanceCreditLimitOpeningBatchDecisionResultV1> ApproveFileAsync(Run run, string key, byte[] file, string approver)
    {
        FinanceCreditLimitOpeningBatchViewV1 submitted;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync($"SENTETIK-{key}.csv", file, default);
            Assert.Empty(preview.Issues);
            submitted = (await scope.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key(key),
                default)).View;
        }

        await using (var scope = run.Open(CompanyA, approver))
            return (await scope.Service.DecideAsync(submitted.BatchId,
                new DecideFinanceCreditLimitOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context,
                Key($"{key}-onay"), default)).Result;
    }

    private static (int Status, string Code) Refusal(FinanceCreditLimitOpeningBatchException exception) => (exception.Status, exception.Code);

    private static CommandMetadata Key(string key) => new($"SENTETIK-{key}");

    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes(Header + "\n" + string.Join("\n", lines) + "\n");

    private sealed record Customer(string SalesCode, string LegalName, string PartyCode, Guid PartyId, Guid CompanyAccountId);

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private readonly List<FinanceOpeningPartyCodeV1> accounts = [];
        private int resolveCalls;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Correlation { get; } = $"yol-d76-{Guid.NewGuid():N}";
        public Func<int, Task>? AfterResolve { get; private set; }

        /// <summary>Runs <paramref name="after"/> after each Cari answer from now on, with the answer's number (1, 2, …).</summary>
        public void OnResolve(Func<int, Task> after)
        {
            resolveCalls = 0;
            AfterResolve = after;
        }

        public static async Task<Run> StartAsync()
        {
            var baseConnectionString = Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
            var factory = new SqlServerRelationalApiFactory(baseConnectionString);
            var run = new Run(baseConnectionString, factory);
            using var client = factory.CreateClient();
            using var health = await client.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            await using var context = new FinanceDbContext(Options(factory.DatabaseConnectionString), companyContext);
            await context.Database.MigrateAsync();
            return run;
        }

        public Customer Customer(string salesCode, string legalName, string partyCode, bool accountActive = true, bool isCustomer = true)
        {
            var customer = new Customer(salesCode, legalName, partyCode, Guid.NewGuid(), Guid.NewGuid());
            foreach (var (code, bySales) in new[] { (salesCode, true), (partyCode, false) })
                accounts.Add(new FinanceOpeningPartyCodeV1(code,
                    bySales ? FinanceOpeningPartyCodeMatchV1.SalesCode : FinanceOpeningPartyCodeMatchV1.PartyCode, customer.PartyId,
                    partyCode, legalName, true, customer.CompanyAccountId, accountActive, isCustomer, IsSupplier: !isCustomer));
            return customer;
        }

        public void SetAccountActive(Customer customer, bool active)
        {
            for (var index = 0; index < accounts.Count; index++)
                if (accounts[index].CompanyAccountId == customer.CompanyAccountId)
                    accounts[index] = accounts[index] with { AccountIsActive = active };
        }

        public async Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes)
        {
            var answer = accounts.Where(account => codes.Contains(account.Code)).ToArray();
            if (AfterResolve is { } after) await after(Interlocked.Increment(ref resolveCalls));
            return answer;
        }

        /// <summary>An approved direct limit at the account's next revision (SENTETIK), as the one-step change records it.</summary>
        public async Task<Guid> SeedLimitAsync(Customer customer, string amount, Guid currency)
        {
            var id = Guid.NewGuid();
            await ExecuteAsync("""
                DECLARE @revision bigint = ISNULL((SELECT MAX(AccountRevision) FROM finance.PartyCreditLimits WHERE CompanyAccountId = @account), 0);
                UPDATE finance.PartyCreditLimits SET Status = 4, SupersededAtUtc = SYSDATETIMEOFFSET(), Version = Version + 1
                    WHERE CompanyAccountId = @account AND Status = 2;
                INSERT INTO finance.PartyCreditLimits (Id, CompanyId, PartyId, CompanyAccountId, Kind, CurrencyId, AmountText, Status,
                    IsDirect, BaseRevision, AccountRevision, Version, ProposedBy, ProposedAtUtc, DecidedBy, DecidedAtUtc, UpdatedAtUtc)
                VALUES (@id, @company, @party, @account, 1, @currency, @amount, 2, 1, @revision, @revision + 1, 1, N'SENTETIK-kart',
                    SYSDATETIMEOFFSET(), N'SENTETIK-kart', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
                """, ("@id", id), ("@company", CompanyA), ("@party", customer.PartyId), ("@account", customer.CompanyAccountId),
                ("@currency", currency), ("@amount", amount));
            return id;
        }

        public Scope Open(Guid company, string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var currentUser = new FixedCurrentUser(actor, company);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext))
                .Options;
            var dbContext = new FinanceDbContext(options, companyContext);
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, "Web", null, null);
            var service = new FinanceCreditLimitOpeningBatchService(dbContext, new SyntheticParties(this), new SyntheticCandidates(),
                companyContext, currentUser, new SyntheticAuthority(actor), collector, correlation, TimeProvider.System);
            return new Scope(dbContext, service, new FinanceContext(company, actor, Correlation, null));
        }

        public async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            return (T)(await command.ExecuteScalarAsync())!;
        }

        public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            await command.ExecuteNonQueryAsync();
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

        private static DbContextOptions<FinanceDbContext> Options(string connectionString) =>
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .Options;
    }

    private sealed class Scope(FinanceDbContext dbContext, FinanceCreditLimitOpeningBatchService service, FinanceContext context)
        : IAsyncDisposable
    {
        public FinanceCreditLimitOpeningBatchService Service => service;
        public FinanceContext Context => context;

        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }

    /// <summary>SENTETIK: Cari's answer from the run's synthetic accounts. Not a Counterparty source.</summary>
    private sealed class SyntheticParties(Run run) : IFinanceOpeningPartyCodePortV1
    {
        public Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) => run.ResolveAsync(codes);
    }

    /// <summary>SENTETIK: two currency candidates. Not a Settings source.</summary>
    private sealed class SyntheticCandidates : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>(
                [new MoneyCurrencyCandidateV1(Try, "TRY", "SENTETIK TL"), new MoneyCurrencyCandidateV1(Eur, "EUR", "SENTETIK Avro")]);
    }

    /// <summary>
    /// SENTETIK fresh authority, company-wide: the preparer holds both names (so the self-decision rule, not a missing name,
    /// refuses them), the approvers only the approve name, the reader none. Not a grant; no credit-limit grant exists.
    /// </summary>
    private sealed class SyntheticAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted(permission) ? new PermissionScope(true, true,
            new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);

        private bool Granted(string permission) => actor switch
        {
            Preparer => permission is ErpPermissions.FinanceCreditLimitsPropose or ErpPermissions.FinanceCreditLimitsApprove,
            Approver or SecondApprover => permission == ErpPermissions.FinanceCreditLimitsApprove,
            _ => false,
        };
    }

    private sealed class FixedCurrentUser(string userId, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => userId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
