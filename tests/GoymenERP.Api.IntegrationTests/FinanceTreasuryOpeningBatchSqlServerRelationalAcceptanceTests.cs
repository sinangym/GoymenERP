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
/// Q-04 B (YOL-D51, YOL-D55, YOL-D61, YOL-D83, YOL-D93, YOL-D113, FNS-D23, FNS-D84, FNS-D85) against a REAL SQL Server: the
/// cash/bank opening balance batch on Finance's own migrations over the host's migrated and seeded database, with Audit's
/// real save interceptor. The Settings currency candidates, the Settings opening period and the fresh authority are ISOLATED
/// SYNTHETIC ports: no grant is implied, so these tests prove the store, its constraints and its rules, not a user outcome.
/// Every account, name, amount and currency below is SENTETIK / NOT_ENV test data. The cash account is named by its exact
/// display name.
/// </summary>
public sealed class FinanceTreasuryOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Approver = "SENTETIK-onaylayan";
    private const string SecondApprover = "SENTETIK-onaylayan-2";
    private const string Outsider = "SENTETIK-yetkisiz";
    private const int DownGuardNumber = 52677;
    private const string Header = "sourceSystem,sourceId,targetKind,accountCode,currencyCode,amount,asOfDate";
    private const string CashName = "KASA-01 Merkez TL SENTETIK";
    private const string AsOf = "2026-11-30";
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;
    private static readonly Guid Try = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Usd = Guid.Parse("7a1e3d4c-5b6a-4798-8a1b-2c3d4e5f6c03");

    [SqlServerFact]
    public async Task Treasury_opening_preview_resolves_cash_by_exact_name_and_bank_by_code_and_refuses_each_bad_line()
    {
        await using var run = await Run.StartAsync();
        var bankTry = await run.BankAsync("BNK-SNT-TL", "SENTETIK Banka TL", Try);
        await run.BankAsync("BNK-SNT-ONERI", "SENTETIK Banka Oneri", Try, approved: false);
        var cash = await run.CashAsync(CashName, Try);
        await run.CashAsync("KASA-02 Pasif SENTETIK", Try, passive: true);
        await run.CashAsync("KASA-03 USD SENTETIK", Usd);
        await run.CashAsync("KASA-09 Diger Sirket SENTETIK", Try, company: CompanyB);

        await using var scope = run.Open(CompanyA, Preparer);
        var refused = Csv(
            "MIKRO,K-1,Cash,kasa-01 merkez tl sentetik,TRY,10,2026-11-30",
            "MIKRO,K-2,Cash,KASA-01  Merkez TL SENTETIK,TRY,10,2026-11-30",
            "MIKRO,K-3,Cash,KASA-02 Pasif SENTETIK,TRY,10,2026-11-30",
            "MIKRO,K-4,Cash,KASA-09 Diger Sirket SENTETIK,TRY,10,2026-11-30",
            "MIKRO,K-5,Cash,KASA-03 USD SENTETIK,TRY,10,2026-11-30",
            "MIKRO,B-1,Bank,BNK-YOK,TRY,10,2026-11-30",
            "MIKRO,B-2,Bank,BNK-SNT-ONERI,TRY,10,2026-11-30",
            "MIKRO,B-3,Bank,BNK-SNT-TL,USD,10,2026-11-30",
            "MIKRO,B-4,Bank,BNK-SNT-TL,TRY,0,2026-11-30",
            "MIKRO,B-5,Bank,BNK-SNT-TL,TRY,-5,2026-11-30",
            "MIKRO,B-6,Bank,BNK-SNT-TL,TRY,1e3,2099-01-01",
            "MIKRO,B-7,Kredi,BNK-SNT-TL,TRY,10,2026-11-29",
            "MIKRO,B-7,Bank,BNK-SNT-TL,GBP,10,2026-11-30",
            "MIKRO,,Bank,BNK-SNT-TL,TRY,10,30.11.2026",
            "MIKRO,B-9,Bank,BNK-SNT-TL,TRY,10,2026-11-30",
            "MIKRO,B-10,Bank,bnk-snt-tl,TRY,20,2026-11-30");
        var bad = await scope.Service.PreviewAsync("SENTETIK-hatali.csv", refused, default);
        Assert.Equal([
                // The cash name is matched exactly: a case or a space difference is no match; a passive account, another
                // company's account and an account in another currency are refused.
                (2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.CashAccountUnknown),
                (3, "accountCode", FinanceTreasuryOpeningBatchCodesV1.CashAccountUnknown),
                (4, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible),
                (5, "accountCode", FinanceTreasuryOpeningBatchCodesV1.CashAccountUnknown),
                (6, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyMismatch),
                (7, "accountCode", FinanceTreasuryOpeningBatchCodesV1.BankAccountUnknown),
                (8, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible),
                (9, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyMismatch),
                // The single-amount rule unchanged: zero and negative (overdraft) are refused, exact text only.
                (10, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountInvalid),
                (11, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountInvalid),
                (12, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountInvalid),
                (12, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.AsOfDateMismatch),
                (12, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.AsOfDateInFuture),
                (13, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.AsOfDateMismatch),
                (13, "targetKind", FinanceTreasuryOpeningBatchCodesV1.ValueInvalid),
                (14, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyUnknown),
                (14, "sourceId", FinanceTreasuryOpeningBatchCodesV1.Duplicate),
                (15, "asOfDate", FinanceTreasuryOpeningBatchCodesV1.DateInvalid),
                (15, "sourceId", FinanceTreasuryOpeningBatchCodesV1.Required),
                // One opening per account and currency in the file; the bank code is normalised (YOL-D118).
                (17, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetDuplicate)],
            bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Equal((422, FinanceTreasuryOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
            () => scope.Service.SubmitAsync("SENTETIK-hatali.csv", refused, bad.ContentSha256, scope.Context, Key("bad"), default))));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.TreasuryOpeningBatches"));

        // An exact name passes and the preview shows the resolved account's name, currency and id tail (bank lines alike).
        var good = await scope.Service.PreviewAsync("SENTETIK.csv",
            Csv($"MIKRO,K-1,Cash,{CashName},TRY,15000,{AsOf}", $"MIKRO,B-1,Bank,bnk-snt-tl,TRY,125000.50,{AsOf}"), default);
        Assert.Empty(good.Issues);
        Assert.Equal([
                (2, "Cash", CashName, "TRY", cash.ToString("N")[^4..], "15000"),
                (3, "Bank", "SENTETIK Banka TL", "TRY", bankTry.ToString("N")[^4..], "125000.50")],
            good.Lines.Select(line => (line.LineNumber, line.TargetKind, line.AccountName, line.CurrencyCode, line.AccountIdSuffix, line.Amount)));
        Assert.Equal([("Bank", "TRY", 1, "125000.50"), ("Cash", "TRY", 1, "15000")],
            good.Totals.Select(total => (total.TargetKind, total.CurrencyCode, total.Lines, total.TotalAmount)));
    }

    [SqlServerFact]
    public async Task Treasury_opening_batch_is_approved_once_by_another_person_and_the_ledger_and_reconciliation_show_zero_difference()
    {
        await using var run = await Run.StartAsync();
        var bankTry = await run.BankAsync("BNK-SNT-TL", "SENTETIK Banka TL", Try);
        var bankUsd = await run.BankAsync("BNK-SNT-USD", "SENTETIK Banka USD", Usd);
        var cash = await run.CashAsync(CashName, Try);
        var file = Csv($"MIKRO,B-1,Bank,BNK-SNT-TL,TRY,125000.50,{AsOf}", $"MIKRO,B-2,Bank,BNK-SNT-USD,USD,3400.25,{AsOf}",
            $"MIKRO,K-1,Cash,{CashName},TRY,15000,{AsOf}");
        // One changed byte (the cash amount's last digit) is another file with another hash.
        var changed = Csv($"MIKRO,B-1,Bank,BNK-SNT-TL,TRY,125000.50,{AsOf}", $"MIKRO,B-2,Bank,BNK-SNT-USD,USD,3400.25,{AsOf}",
            $"MIKRO,K-1,Cash,{CashName},TRY,15001,{AsOf}");
        Assert.Equal(file.Length, changed.Length);
        Assert.Equal(1, file.Zip(changed).Count(pair => pair.First != pair.Second));

        FinanceTreasuryOpeningBatchViewV1 submitted;
        string changedSha;
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            Assert.Empty(preview.Issues);
            changedSha = (await scope.Service.PreviewAsync("SENTETIK.csv", changed, default)).ContentSha256;
            Assert.NotEqual(preview.ContentSha256, changedSha);
            // YOL-D51: the changed file never travels under the hash the preparer saw.
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.HashMismatch), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK.csv", changed, preview.ContentSha256, scope.Context, Key("changed"), default))));
            var first = await scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256, scope.Context, Key("s"), default);
            // ADR-011: the same key and payload replays the first answer with its first correlation; another payload is a conflict.
            var again = await scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256,
                scope.Context with { CorrelationId = "SENTETIK-other" }, Key("s"), default);
            Assert.Equal((false, true, run.Correlation, first.View.BatchId), (first.Replayed, again.Replayed, again.OriginalCorrelationId, again.View.BatchId));
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.IdempotencyConflict), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK-baska.csv", file, preview.ContentSha256, scope.Context, Key("s"), default))));
            submitted = first.View;
            Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.TreasuryOpeningBatches"));

            // YOL-D51: the preparer cannot approve, in the service and in the database.
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("self"), default))));
        }

        var self = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.TreasuryOpeningBatches SET Status = 2, DecidedBy = SubmittedBy, DecidedAtUtc = SYSDATETIMEOFFSET()"));
        Assert.Contains("CK_TreasuryOpeningBatches_State", self.Message, StringComparison.Ordinal);

        await using (var scope = run.Open(CompanyA, Approver))
        {
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            // The approver's decision bound to the changed file's hash is refused: the stored file is not the one they name.
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.HashMismatch), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted) with { ContentSha256 = changedSha }, scope.Context,
                    Key("changed-hash"), default))));
            var decided = await scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("approve"), default);
            Assert.Equal((FinanceTreasuryOpeningBatchStatusesV1.Approved, 3, 3, false),
                (decided.Result.Batch.Status, decided.Result.AppliedLines, decided.Result.TotalLines, decided.Replayed));
            var replay = await scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("approve"), default);
            Assert.Equal((true, 3), (replay.Replayed, replay.Result.AppliedLines));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.All((await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default)).Items,
                line => Assert.Equal(FinanceTreasuryOpeningBatchLineStatesV1.Applied, line.State));
        }

        // Each line is one approved opening exactly as the single-amount approval writes it, naming the batch and its source
        // record, with its one opening movement on the opening date (FNS-D84).
        Assert.Equal(
            "B-1|2|2|125000.50|2026-11-30|SENTETIK-hazirlayan|SENTETIK-onaylayan|1|125000.50;"
            + "B-2|2|2|3400.25|2026-11-30|SENTETIK-hazirlayan|SENTETIK-onaylayan|1|3400.25;"
            + "K-1|1|2|15000|2026-11-30|SENTETIK-hazirlayan|SENTETIK-onaylayan|1|15000",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(o.SourceId COLLATE DATABASE_DEFAULT, '|', o.TargetKind, '|', o.[Status], '|', o.AmountText, '|',
                    CONVERT(char(10), o.AsOfDate, 23), '|', o.ProposedBy, '|', o.DecidedBy, '|', m.Kind, '|', m.AmountText), ';')
                    WITHIN GROUP (ORDER BY o.SourceId)
                FROM finance.OpeningBalances o JOIN finance.OpeningBalanceMovements m ON m.OpeningBalanceId = o.Id AND m.OccurredOn = o.AsOfDate
                WHERE o.SourceBatchId = @b
                """, ("@b", submitted.BatchId)));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.opening-balance.batch-applied.v1' "
            + "AND ApprovalContextJson LIKE N'%\"preparedBy\":\"SENTETIK-hazirlayan\"%'"));

        // The treasury ledger reads the openings: the balance of each account is its line's amount in its own currency.
        await using (var scope = run.Open(CompanyA, Approver))
        {
            Assert.Equal("125000.50", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Bank, bankTry));
            Assert.Equal("3400.25", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Bank, bankUsd));
            Assert.Equal("15000", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Cash, cash));
        }

        // Reconciliation (zero unexplained difference): per kind, account and currency the opening movements the treasury ledger
        // reads equal the approved file's lines. The trial balance (M1 / IP-08) is not on this branch: not run here.
        Assert.Equal(0, await run.ScalarAsync<int>("""
            SELECT COUNT(*) FROM (
                SELECT l.TargetKind, l.AccountId, l.CurrencyId, SUM(CAST(l.AmountText AS decimal(38, 10))) AS FileTotal
                FROM finance.TreasuryOpeningBatchLines l WHERE l.BatchId = @b AND l.Released = 0
                GROUP BY l.TargetKind, l.AccountId, l.CurrencyId) f
            FULL JOIN (
                SELECT m.TargetKind, m.TargetId, m.CurrencyId,
                    SUM(CASE m.Kind WHEN 1 THEN 1 ELSE -1 END * CAST(m.AmountText AS decimal(38, 10))) AS LedgerTotal
                FROM finance.OpeningBalanceMovements m GROUP BY m.TargetKind, m.TargetId, m.CurrencyId) g
                ON g.TargetKind = f.TargetKind AND g.TargetId = f.AccountId AND g.CurrencyId = f.CurrencyId
            WHERE f.FileTotal IS NULL OR g.LedgerTotal IS NULL OR f.FileTotal <> g.LedgerTotal
            """, ("@b", submitted.BatchId)));

        // The same file loaded again records nothing more: its source records and targets are held.
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var again = await scope.Service.PreviewAsync("SENTETIK-tekrar.csv", file, default);
            Assert.Equal([
                    (2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists),
                    (2, "sourceId", FinanceTreasuryOpeningBatchCodesV1.SourceLoaded),
                    (3, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists),
                    (3, "sourceId", FinanceTreasuryOpeningBatchCodesV1.SourceLoaded),
                    (4, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists),
                    (4, "sourceId", FinanceTreasuryOpeningBatchCodesV1.SourceLoaded)],
                again.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(() => scope.Service.SubmitAsync(
                "SENTETIK-tekrar.csv", file, again.ContentSha256, scope.Context, Key("again"), default))).Status);
        }

        // The single-amount path cannot add a second opening for a target the batch recorded.
        Assert.Equal("opening_balance_exists", await run.ProposeSingleAsync(OpeningBalanceTargetKind.BankAccount, bankTry, Try, "single"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
    }

    [SqlServerFact]
    public async Task Single_and_batch_openings_hold_each_others_target_and_concurrent_approvals_write_one_movement()
    {
        await using var run = await Run.StartAsync();
        var bankTry = await run.BankAsync("BNK-SNT-TL", "SENTETIK Banka TL", Try);
        var cash = await run.CashAsync(CashName, Try);

        // A pending batch line holds the bank account in TRY: the single-amount proposal is refused and writes nothing.
        var submitted = await run.SubmitAsync(Csv($"MIKRO,B-1,Bank,BNK-SNT-TL,TRY,500,{AsOf}"), "bank");
        Assert.Equal(FinanceOpeningBalanceService.OpeningBalanceInBatch,
            await run.ProposeSingleAsync(OpeningBalanceTargetKind.BankAccount, bankTry, Try, "bank-single"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));

        // The other way round: a single-amount proposal for the cash account keeps it out of a batch.
        Assert.Null(await run.ProposeSingleAsync(OpeningBalanceTargetKind.CashAccount, cash, Try, "cash-single"));
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var held = await scope.Service.PreviewAsync("SENTETIK-kasa.csv", Csv($"MIKRO,K-1,Cash,{CashName},TRY,100,{AsOf}"), default);
            Assert.Equal([(2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists)],
                held.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        // A single-amount proposal for the bank account that raced the batch's submit (seeded, as if both checks passed). The
        // single approval and the batch approval run at once on two connections: one opening and one movement are written, the
        // batch is refused with a typed code.
        await run.ExecuteAsync("""
            INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText, AsOfDate,
                [Status], OpeningPeriodVersion, ProposedBy, ProposedAtUtc, Version, UpdatedAtUtc)
            VALUES (NEWID(), @company, 2, @account, NULL, @currency, NULL, N'500', '2026-11-30', 1, N'1', N'SENTETIK-uzman',
                SYSDATETIMEOFFSET(), 1, SYSDATETIMEOFFSET());
            """, ("@company", CompanyA), ("@account", bankTry), ("@currency", Try));
        await using var batchScope = run.Open(CompanyA, Approver);
        var race = await Task.WhenAll(
            Task.Run(async () => (object?)await run.ApproveSingleAsync(bankTry, Try, SecondApprover)),
            Task.Run(async () =>
            {
                try
                {
                    await batchScope.Service.DecideAsync(submitted.BatchId, Approve(submitted), batchScope.Context, Key("race"), default);
                    return (object?)"batch-recorded";
                }
                catch (FinanceTreasuryOpeningBatchException exception)
                {
                    return exception;
                }
            }));
        Assert.Null(race[0]);
        var refusal = Assert.IsType<FinanceTreasuryOpeningBatchException>(race[1]);
        Assert.Equal(409, refusal.Status);
        Assert.Contains(refusal.Code, new[] { FinanceTreasuryOpeningBatchCodesV1.Stale, FinanceTreasuryOpeningBatchCodesV1.ApplyRefused });
        Assert.Equal([(2, FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists)], refusal.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpeningBalanceMovements WHERE TargetId = @a AND CurrencyId = @c", ("@a", bankTry), ("@c", Try)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances WHERE SourceBatchId IS NOT NULL"));

        // UX_OpeningBalances_Live stays the last defence: a second live opening for the target is refused by the database.
        var second = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("""
            INSERT INTO finance.OpeningBalances (Id, CompanyId, TargetKind, TargetId, PartyId, CurrencyId, Direction, AmountText, AsOfDate,
                [Status], OpeningPeriodVersion, ProposedBy, ProposedAtUtc, Version, UpdatedAtUtc, SourceBatchId, SourceId)
            VALUES (NEWID(), @company, 2, @account, NULL, @currency, NULL, N'500', '2026-11-30', 1, N'1', N'SENTETIK-uzman',
                SYSDATETIMEOFFSET(), 1, SYSDATETIMEOFFSET(), @batch, N'B-1');
            """, ("@company", CompanyA), ("@account", bankTry), ("@currency", Try), ("@batch", submitted.BatchId)));
        Assert.Equal(2601, second.Number);
        Assert.Contains("UX_OpeningBalances_Live", second.Message, StringComparison.Ordinal);
    }

    [SqlServerFact]
    public async Task A_cash_account_passivated_after_preview_is_refused_at_approval_and_the_approver_excludes_a_blocked_line()
    {
        await using var run = await Run.StartAsync();
        var bankUsd = await run.BankAsync("BNK-SNT-USD", "SENTETIK Banka USD", Usd);
        var cash = await run.CashAsync(CashName, Try);
        var file = Csv($"MIKRO,K-1,Cash,{CashName},TRY,750.75,{AsOf}", $"MIKRO,B-2,Bank,BNK-SNT-USD,USD,99.5,{AsOf}");
        var submitted = await run.SubmitAsync(file, "s");

        // Passivated between the preview and the approval: the approval resolves it again and nothing changes.
        await run.SetCashPassiveAsync(cash, passive: true);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stale = await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("stale"), default));
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.Stale), Refusal(stale));
            Assert.Equal([(2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT [Status] FROM finance.TreasuryOpeningBatches"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));

        // Active again; passivated once more after the approval's own re-check (a race): the line is not recorded.
        await run.SetCashPassiveAsync(cash, passive: false);
        run.OnCandidates(calls => calls == 1 ? run.SetCashPassiveAsync(cash, passive: true) : Task.CompletedTask);
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var stopped = await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("approve"), default));
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
            Assert.Equal([(2, FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible)], stopped.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((1, 0, FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible), (view.AppliedLines, view.ExcludedLines, view.ApplyFailureCode));
            var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
            Assert.Equal([(2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible)],
                pending.Items.SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));
            var invalid = await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceTreasuryOpeningLinesV1(view.Version, view.ContentSha256, [2, 3], "SENTETIK"), scope.Context, Key("x-bad"), default));
            Assert.Equal([(3, FinanceTreasuryOpeningBatchCodesV1.LineNotPending)], invalid.Issues.Select(issue => (issue.LineNumber, issue.Code)));
        }

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: false, default);
            // The preparer cannot exclude either (YOL-D55: an approver other than the submitter).
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.SelfDecision), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(submitted.BatchId, new ExcludeFinanceTreasuryOpeningLinesV1(view.Version, view.ContentSha256,
                    [2], "SENTETIK"), scope.Context, Key("x-self"), default))));
        }

        await using (var scope = run.Open(CompanyA, SecondApprover))
        {
            var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            var done = await scope.Service.ExcludeLinesAsync(submitted.BatchId,
                new ExcludeFinanceTreasuryOpeningLinesV1(view.Version, view.ContentSha256, [2], "SENTETIK kasa pasif"), scope.Context, Key("x"), default);
            Assert.Equal((1, 1, 1, null), (done.Result.AppliedLines, done.Result.TotalLines, done.Result.Batch.ExcludedLines,
                done.Result.Batch.ApplyFailureCode));
            Assert.Equal([FinanceTreasuryOpeningBatchLineStatesV1.Excluded, FinanceTreasuryOpeningBatchLineStatesV1.Applied],
                (await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default)).Items.Select(line => line.State));
            Assert.Equal("99.5", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Bank, bankUsd));
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.treasury-opening-batch.lines-excluded.v1'"));
        // YOL-D61: the excluded line's source record is free again for a corrected file (the account itself is still passive).
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var reload = await scope.Service.PreviewAsync("SENTETIK-duzeltilmis.csv", Csv($"MIKRO,K-1,Cash,{CashName},TRY,750.75,{AsOf}"), default);
            Assert.Equal([(2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible)],
                reload.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }
    }

    [SqlServerFact]
    public async Task An_account_changed_between_the_check_and_the_record_of_its_line_gets_no_opening()
    {
        await using var run = await Run.StartAsync();
        var cash = await run.CashAsync(CashName, Try);
        var recoded = await run.BankAsync("BNK-SNT-TL", "SENTETIK Banka TL", Try);
        var otherCurrency = await run.BankAsync("BNK-SNT-USD", "SENTETIK Banka USD", Usd);
        await run.BankAsync("BNK-SNT-SAGLAM", "SENTETIK Banka Saglam", Try);
        var submitted = await run.SubmitAsync(Csv($"MIKRO,K-1,Cash,{CashName},TRY,750.75,{AsOf}", $"MIKRO,B-2,Bank,BNK-SNT-TL,TRY,12500,{AsOf}",
            $"MIKRO,B-3,Bank,BNK-SNT-USD,USD,99.5,{AsOf}", $"MIKRO,B-4,Bank,BNK-SNT-SAGLAM,TRY,12500.50,{AsOf}"), "arada");

        // The second currency answer belongs to the check right before the lines are recorded, and comes after it read the accounts.
        run.OnCandidates(async calls =>
        {
            if (calls != 2) return;
            await run.SetCashPassiveAsync(cash, passive: true);
            await run.ExecuteAsync("UPDATE finance.BankAccounts SET Code = N'BNK-SNT-YENI' WHERE Id = @id", ("@id", recoded));
            await run.ExecuteAsync("UPDATE finance.BankAccounts SET CurrencyId = @cur WHERE Id = @id", ("@cur", Try), ("@id", otherCurrency));
        });
        await using var scope = run.Open(CompanyA, Approver);
        var stopped = await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
            () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("arada-onay"), default));
        Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
        Assert.Equal([(2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.TargetNotEligible),
                (3, "accountCode", FinanceTreasuryOpeningBatchCodesV1.BankAccountUnknown),
                (4, "currencyCode", FinanceTreasuryOpeningBatchCodesV1.CurrencyMismatch)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Equal("B-4|12500.50", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONCAT(SourceId, '|', AmountText), ';') FROM finance.OpeningBalances"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
    }

    [SqlServerFact]
    public async Task An_ambiguous_amount_a_comma_and_a_source_system_with_a_Turkish_letter_are_refused_and_no_total_counts_a_refused_line()
    {
        await using var run = await Run.StartAsync();
        foreach (var code in new[] { "BNK-1", "BNK-2", "BNK-3", "BNK-4", "BNK-5", "BNK-6" }) await run.BankAsync(code, $"SENTETIK {code}", Try);
        await using var scope = run.Open(CompanyA, Preparer);
        var file = Csv($"MIKRO,B-1,Bank,BNK-1,TRY,12.500,{AsOf}", $"MIKRO,B-2,Bank,BNK-2,TRY,1.250.000,{AsOf}",
            $"MIKRO,B-3,Bank,BNK-3,TRY,\"12,5\",{AsOf}", $"M\u0130KRO,B-4,Bank,BNK-4,TRY,40,{AsOf}",
            $"MIKRO,B-5,Bank,BNK-5,TRY,12500,{AsOf}", $"MIKRO,B-6,Bank,BNK-6,TRY,12500.50,{AsOf}", $"MIKRO,B-7,Bank,BNK-YOK,TRY,7,{AsOf}");
        var preview = await scope.Service.PreviewAsync("SENTETIK-belirsiz.csv", file, default);
        Assert.Equal([(2, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous), (3, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountAmbiguous),
                (4, "amount", FinanceTreasuryOpeningBatchCodesV1.AmountDecimalComma),
                (5, "sourceSystem", FinanceTreasuryOpeningBatchCodesV1.SourceSystemNotAscii),
                (8, "accountCode", FinanceTreasuryOpeningBatchCodesV1.BankAccountUnknown)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Equal([("Bank", "TRY", 2, "25000.50")],
            preview.Totals.Select(total => (total.TargetKind, total.CurrencyCode, total.Lines, total.TotalAmount)));
        Assert.Equal((422, FinanceTreasuryOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
            () => scope.Service.SubmitAsync("SENTETIK-belirsiz.csv", file, preview.ContentSha256, scope.Context, Key("belirsiz"), default))));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.TreasuryOpeningBatches"));
    }

    [SqlServerFact]
    public async Task Treasury_opening_batch_needs_an_open_period_hides_from_another_company_refuses_the_unauthorized_and_Down_refuses()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddTreasuryOpeningBatches().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        await run.BankAsync("BNK-SNT-TL", "SENTETIK Banka TL", Try);
        var file = Csv($"MIKRO,B-1,Bank,BNK-SNT-TL,TRY,10,{AsOf}");

        await using (var scope = run.Open(CompanyA, Preparer))
        {
            // A closed opening period: the preview still answers, nothing is submitted.
            run.Period = OpeningPeriodState.Closed;
            var preview = await scope.Service.PreviewAsync("SENTETIK.csv", file, default);
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SENTETIK.csv", file, preview.ContentSha256, scope.Context, Key("closed"), default))));
            run.Period = OpeningPeriodState.Open;
        }

        // A caller without the permission is refused (403) before anything is read.
        await using (var scope = run.Open(CompanyA, Outsider))
            Assert.Equal(403, (await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.PreviewAsync("SENTETIK.csv", file, default))).Status);

        var submitted = await run.SubmitAsync(file, "s");
        await using (var scope = run.Open(CompanyA, Approver))
        {
            run.Period = OpeningPeriodState.Closed;
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.PeriodNotOpen), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("closed"), default))));
            run.Period = OpeningPeriodState.Open;
        }

        await using (var scope = run.Open(CompanyB, Approver))
        {
            Assert.Equal((404, FinanceTreasuryOpeningBatchCodesV1.NotFound), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))));
            Assert.Equal(404, (await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, Approve(submitted), scope.Context, Key("b"), default))).Status);
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
        }

        await using (var scope = run.Open(CompanyA, Approver))
        {
            var reject = new DecideFinanceTreasuryOpeningBatchV1(false, submitted.Version, submitted.ContentSha256, null);
            Assert.Equal((400, FinanceTreasuryOpeningBatchCodesV1.ReasonRequired), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject, scope.Context, Key("r0"), default))));
            var rejected = await scope.Service.DecideAsync(submitted.BatchId, reject with { Reason = "SENTETIK duzeltilsin" }, scope.Context,
                Key("r1"), default);
            Assert.Equal((FinanceTreasuryOpeningBatchStatusesV1.Rejected, 0), (rejected.Result.Batch.Status, rejected.Result.AppliedLines));
            Assert.Equal((409, FinanceTreasuryOpeningBatchCodesV1.AlreadyDecided), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, reject with { ExpectedVersion = 2, Reason = "x" }, scope.Context, Key("r2"), default))));
        }

        // The rejected file's lines are released: the same file loads again under a new key; a rejection records no opening.
        var second = await run.SubmitAsync(file, "s2");
        Assert.NotEqual(submitted.BatchId, second.BatchId);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(DownGuardNumber, refused.Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.TreasuryOpeningBatches"));
    }

    [SqlServerFact]
    public async Task A_wrong_file_opening_is_reversed_by_maker_checker_and_reentered_once_by_file_or_single_under_a_new_source()
    {
        await using var run = await Run.StartAsync();
        const string SingleCashName = "KASA-02 Tekil TL SENTETIK";
        var fileCash = await run.CashAsync(CashName, Try);
        var singleCash = await run.CashAsync(SingleCashName, Try);

        // Both accounts: the wrong 10000 TRY opening comes from a file approved by another person, and is then reversed through
        // the single-amount reversal (FNS-D85), proposed by one person and approved by another.
        var fileOpening = await ApprovedWrongOpeningAsync(CashName, "K-1", "dosya");
        var singleOpening = await ApprovedWrongOpeningAsync(SingleCashName, "K-2", "tekil");
        await ReverseAsync(fileOpening, "dosya");
        await ReverseAsync(singleOpening, "tekil");

        // The reversed opening's source record stays loaded: the corrected amount under the old source id is refused.
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            foreach (var (name, source) in new[] { (CashName, "K-1"), (SingleCashName, "K-2") })
            {
                var old = Csv($"MIKRO,{source},Cash,{name},TRY,8000,{AsOf}");
                var preview = await scope.Service.PreviewAsync("SENTETIK-eski-kaynak.csv", old, default);
                Assert.Equal([(2, "sourceId", FinanceTreasuryOpeningBatchCodesV1.SourceLoaded)],
                    preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal((422, FinanceTreasuryOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceTreasuryOpeningBatchException>(
                    () => scope.Service.SubmitAsync("SENTETIK-eski-kaynak.csv", old, preview.ContentSha256, scope.Context, Key($"old-{source}"),
                        default))));
            }
        }

        // File path: 8000 under a new source id, approved by another person. Single path: 8000 proposed and approved singly.
        var corrected = await run.SubmitAsync(Csv($"MIKRO,K-1-DUZ,Cash,{CashName},TRY,8000,{AsOf}"), "duzeltme");
        await using (var scope = run.Open(CompanyA, Approver))
        {
            var decided = await scope.Service.DecideAsync(corrected.BatchId, Approve(corrected), scope.Context, Key("duzeltme-onay"), default);
            Assert.Equal((FinanceTreasuryOpeningBatchStatusesV1.Approved, 1), (decided.Result.Batch.Status, decided.Result.AppliedLines));
        }

        Assert.Null(await run.ProposeSingleAsync(OpeningBalanceTargetKind.CashAccount, singleCash, Try, "tekil-duzeltme", "8000"));
        Assert.Null(await run.ApproveSingleAsync(singleCash, Try, Approver));

        // The treasury ledger reads 8000 on each account: the wrong opening, its reversal and the corrected opening.
        await using (var scope = run.Open(CompanyA, Approver))
        {
            Assert.Equal("8000", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Cash, fileCash));
            Assert.Equal("8000", await run.BalanceAsync(scope, FinanceTreasuryAccountKindV1.Cash, singleCash));
        }

        const string Movements = """
            SELECT STRING_AGG(CONCAT(COALESCE(o.SourceId COLLATE DATABASE_DEFAULT, N'-'), '|', o.[Status], '|', m.Kind, '|', m.AmountText, '|',
                CONVERT(char(10), m.OccurredOn, 23)), ';') WITHIN GROUP (ORDER BY o.ProposedAtUtc, m.Kind)
            FROM finance.OpeningBalances o JOIN finance.OpeningBalanceMovements m ON m.OpeningBalanceId = o.Id
            WHERE o.TargetKind = 1 AND o.TargetId = @a AND m.TargetId = @a AND m.CurrencyId = @c
            """;
        Assert.Equal("K-1|4|1|10000|2026-11-30;K-1|4|2|10000|2026-11-30;K-1-DUZ|2|1|8000|2026-11-30",
            await run.ScalarAsync<string>(Movements, ("@a", fileCash), ("@c", Try)));
        Assert.Equal("K-2|4|1|10000|2026-11-30;K-2|4|2|10000|2026-11-30;-|2|1|8000|2026-11-30",
            await run.ScalarAsync<string>(Movements, ("@a", singleCash), ("@c", Try)));

        // A second opening for either account is refused by both paths and writes nothing.
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var second = await scope.Service.PreviewAsync("SENTETIK-ikinci.csv",
                Csv($"MIKRO,K-1-IKINCI,Cash,{CashName},TRY,1,{AsOf}", $"MIKRO,K-2-IKINCI,Cash,{SingleCashName},TRY,1,{AsOf}"), default);
            Assert.Equal([
                    (2, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists),
                    (3, "accountCode", FinanceTreasuryOpeningBatchCodesV1.OpeningBalanceExists)],
                second.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        Assert.Equal("opening_balance_exists", await run.ProposeSingleAsync(OpeningBalanceTargetKind.CashAccount, fileCash, Try, "ikinci-dosya"));
        Assert.Equal("opening_balance_exists", await run.ProposeSingleAsync(OpeningBalanceTargetKind.CashAccount, singleCash, Try, "ikinci-tekil"));
        Assert.Equal(6, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalanceMovements"));
        Assert.Equal(4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningBalances"));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.opening-balance.reversal-approved.v1'"));

        async Task<Guid> ApprovedWrongOpeningAsync(string name, string source, string key)
        {
            var wrong = await run.SubmitAsync(Csv($"MIKRO,{source},Cash,{name},TRY,10000,{AsOf}"), $"yanlis-{key}");
            await using var scope = run.Open(CompanyA, Approver);
            var decided = await scope.Service.DecideAsync(wrong.BatchId, Approve(wrong), scope.Context, Key($"yanlis-onay-{key}"), default);
            Assert.Equal((FinanceTreasuryOpeningBatchStatusesV1.Approved, 1), (decided.Result.Batch.Status, decided.Result.AppliedLines));
            return await run.ScalarAsync<Guid>("SELECT Id FROM finance.OpeningBalances WHERE SourceBatchId = @b", ("@b", wrong.BatchId));
        }

        async Task ReverseAsync(Guid openingId, string key)
        {
            Assert.Null(await run.ProposeReversalAsync(openingId, Preparer, $"ters-{key}"));
            // Maker-checker: the reversal's proposer cannot approve it.
            Assert.Equal("finance_approver_is_proposer", await run.ApproveReversalAsync(openingId, Preparer, $"ters-onay-self-{key}"));
            Assert.Null(await run.ApproveReversalAsync(openingId, Approver, $"ters-onay-{key}"));
            Assert.Equal(4, await run.ScalarAsync<int>("SELECT [Status] FROM finance.OpeningBalances WHERE Id = @o", ("@o", openingId)));
        }
    }

    private static DecideFinanceTreasuryOpeningBatchV1 Approve(FinanceTreasuryOpeningBatchViewV1 batch) =>
        new(true, batch.Version, batch.ContentSha256, null);

    private static (int Status, string Code) Refusal(FinanceTreasuryOpeningBatchException exception) => (exception.Status, exception.Code);

    private static CommandMetadata Key(string key) => new($"SENTETIK-{key}");

    private static byte[] Csv(params string[] lines) => Encoding.UTF8.GetBytes(Header + "\n" + string.Join("\n", lines) + "\n");

    private sealed class Run : IAsyncDisposable
    {
        private readonly string baseConnectionString;
        private int candidateCalls;

        private Run(string baseConnectionString, SqlServerRelationalApiFactory factory)
        {
            this.baseConnectionString = baseConnectionString;
            Factory = factory;
        }

        public SqlServerRelationalApiFactory Factory { get; }
        public string Correlation { get; } = $"q04b-{Guid.NewGuid():N}";
        public OpeningPeriodState Period { get; set; } = OpeningPeriodState.Open;
        private Func<int, Task>? AfterCandidates { get; set; }

        /// <summary>Runs <paramref name="after"/> after each Settings currency answer from now on, with the answer's number (1, 2, …).</summary>
        public void OnCandidates(Func<int, Task> after)
        {
            candidateCalls = 0;
            AfterCandidates = after;
        }

        public async Task CandidatesAnsweredAsync()
        {
            if (AfterCandidates is { } after) await after(Interlocked.Increment(ref candidateCalls));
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

        /// <summary>A SENTETIK bank account with a short code (YOL-D118), approved unless told otherwise.</summary>
        public async Task<Guid> BankAsync(string code, string name, Guid currency, bool approved = true)
        {
            var id = Guid.NewGuid();
            await ExecuteAsync(approved
                ? "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, Code, Status, Version, ProposedBy, ProposedAtUtc, "
                  + "ApprovedBy, ApprovedAtUtc, UpdatedAtUtc) VALUES (@id, @c, @cur, @name, @code, 2, 2, N'SENTETIK-oneren', SYSDATETIMEOFFSET(), "
                  + "N'SENTETIK-onaylayan-hesap', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())"
                : "INSERT INTO finance.BankAccounts (Id, CompanyId, CurrencyId, DisplayName, Code, Status, Version, ProposedBy, ProposedAtUtc, "
                  + "UpdatedAtUtc) VALUES (@id, @c, @cur, @name, @code, 1, 1, N'SENTETIK-oneren', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())",
                ("@id", id), ("@c", CompanyA), ("@cur", currency), ("@name", name), ("@code", code));
            return id;
        }

        /// <summary>A SENTETIK approved cash account (or a passive one, passivated by an approved two-person change).</summary>
        public async Task<Guid> CashAsync(string name, Guid currency, bool passive = false, Guid? company = null)
        {
            var id = Guid.NewGuid();
            await ExecuteAsync(
                "INSERT INTO finance.CashAccounts (Id, CompanyId, CurrencyId, DisplayName, Status, Version, ProposedBy, ProposedAtUtc, "
                + "DecidedBy, DecidedAtUtc, UpdatedAtUtc) VALUES (@id, @c, @cur, @name, 2, 2, N'SENTETIK-oneren', SYSDATETIMEOFFSET(), "
                + "N'SENTETIK-onaylayan-hesap', SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET())",
                ("@id", id), ("@c", company ?? CompanyA), ("@cur", currency), ("@name", name));
            if (passive) await SetCashPassiveAsync(id, passive: true);
            return id;
        }

        /// <summary>An approved passivation (or reactivation) of a SENTETIK cash account, as the two-person change leaves it.</summary>
        public Task SetCashPassiveAsync(Guid id, bool passive) => ExecuteAsync(
            "UPDATE finance.CashAccounts SET [Status] = @status, Version = Version + 1, ChangeKind = @kind, ChangeStatus = 2, "
            + "ChangeProposedBy = N'SENTETIK-z', ChangeProposedAtUtc = SYSDATETIMEOFFSET(), ChangeDecidedBy = N'SENTETIK-w', "
            + "ChangeDecidedAtUtc = SYSDATETIMEOFFSET(), ChangeRejectionReason = NULL, UpdatedAtUtc = SYSDATETIMEOFFSET() WHERE Id = @id",
            ("@status", passive ? 4 : 2), ("@kind", passive ? 1 : 2), ("@id", id));

        public async Task<FinanceTreasuryOpeningBatchViewV1> SubmitAsync(byte[] file, string key)
        {
            await using var scope = Open(CompanyA, Preparer);
            var preview = await scope.Service.PreviewAsync($"SENTETIK-{key}.csv", file, default);
            Assert.Empty(preview.Issues);
            return (await scope.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256, scope.Context, Key(key), default)).View;
        }

        /// <summary>The treasury ledger balance of an account through the authorized read (FNS-D102).</summary>
        public async Task<string> BalanceAsync(Scope scope, FinanceTreasuryAccountKindV1 kind, Guid accountId)
        {
            var read = await new FinanceTreasuryBalanceReadService(scope.Db, scope.Company, new FixedCurrentUser(scope.Context.ActorId, scope.Context.CompanyId),
                new AllowedPermissions()).ReadAuthorizedAsync(scope.Context, kind, accountId, null, default);
            Assert.Equal(ReadOutcome.Found, read.Outcome);
            return read.Resource!.Balance;
        }

        /// <summary>Proposes a single-amount cash/bank opening as the preparer; null when proposed, else the issue code.</summary>
        public async Task<string?> ProposeSingleAsync(OpeningBalanceTargetKind kind, Guid accountId, Guid currency, string key,
            string amount = "500")
        {
            var (dbContext, openings, context) = OpeningBalances(Preparer);
            await using (dbContext)
            {
                var result = await openings.ProposeAsync(context, Key(key), new OpeningBalanceProposeRequest(kind, accountId, null, currency,
                    null, amount, new DateOnly(2026, 11, 30)), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        /// <summary>Proposes the reversal of an approved opening (FNS-D85); null when proposed, else the issue code.</summary>
        public async Task<string?> ProposeReversalAsync(Guid openingId, string actor, string key)
        {
            var version = await ScalarAsync<long>("SELECT Version FROM finance.OpeningBalances WHERE Id = @o", ("@o", openingId));
            var (dbContext, openings, context) = OpeningBalances(actor);
            await using (dbContext)
            {
                var result = await openings.ProposeReversalAsync(context, Key(key), new OpeningBalanceReversalProposeRequest(openingId,
                    version.ToString(System.Globalization.CultureInfo.InvariantCulture), "SENTETIK yanlis tutar"), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        /// <summary>Approves the opening's pending reversal; null when approved, else the issue code.</summary>
        public async Task<string?> ApproveReversalAsync(Guid openingId, string actor, string key)
        {
            var version = await ScalarAsync<long>(
                "SELECT Version FROM finance.OpeningBalanceReversals WHERE OpeningBalanceId = @o AND [Status] = 1", ("@o", openingId));
            var (dbContext, openings, context) = OpeningBalances(actor);
            await using (dbContext)
            {
                var result = await openings.ApproveReversalAsync(context, Key(key), new OpeningBalanceReversalApproveRequest(openingId,
                    version.ToString(System.Globalization.CultureInfo.InvariantCulture)), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        /// <summary>Approves the target's proposed single-amount opening; null when approved, else the issue code.</summary>
        public async Task<string?> ApproveSingleAsync(Guid accountId, Guid currency, string actor)
        {
            var id = await ScalarAsync<Guid>("SELECT Id FROM finance.OpeningBalances WHERE TargetId = @a AND CurrencyId = @c AND [Status] = 1",
                ("@a", accountId), ("@c", currency));
            var (dbContext, openings, context) = OpeningBalances(actor);
            await using (dbContext)
            {
                var result = await openings.ApproveAsync(context, Key($"approve-{id:N}"), new OpeningBalanceApproveRequest(id, "1"), default);
                return result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code;
            }
        }

        private (FinanceDbContext Db, FinanceOpeningBalanceService Openings, FinanceContext Context) OpeningBalances(string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            var collector = new AuditEventCollector();
            var dbContext = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            var openings = new FinanceOpeningBalanceService(dbContext, companyContext, new FixedCurrentUser(actor, CompanyA),
                new AllowedPermissions(), new SyntheticCandidates(this), new NoPartyAccounts(), new SyntheticPeriod(this),
                collector, new FinanceOpeningBalanceEnvelopes(
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesPropose, ["SENTETIK-FINANCE"], "Web"),
                    new FinanceAuditEnvelope(ErpPermissions.FinanceOpeningBalancesApprove, ["SENTETIK-FINANCE"], "Web")),
                TimeProvider.System, new InternalLedgerTreasuryBalanceGuard(dbContext, companyContext));
            return (dbContext, openings, new FinanceContext(CompanyA, actor, Correlation, null));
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
            var service = new FinanceTreasuryOpeningBatchService(dbContext, new SyntheticCandidates(this), new SyntheticPeriod(this),
                companyContext, currentUser, new SyntheticAuthority(actor), collector, correlation, TimeProvider.System);
            return new Scope(dbContext, companyContext, service, new FinanceContext(company, actor, Correlation, null));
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

    private sealed class Scope(FinanceDbContext dbContext, CompanyContext company, FinanceTreasuryOpeningBatchService service,
        FinanceContext context) : IAsyncDisposable
    {
        public FinanceDbContext Db => dbContext;
        public CompanyContext Company => company;
        public FinanceTreasuryOpeningBatchService Service => service;
        public FinanceContext Context => context;

        public ValueTask DisposeAsync() => dbContext.DisposeAsync();
    }

    /// <summary>SENTETIK: no party account answers (the cash/bank opening names none). Not a Counterparty source.</summary>
    private sealed class NoPartyAccounts : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: the run's opening period state. Not a Settings source.</summary>
    private sealed class SyntheticPeriod(Run run) : IFinanceOpeningPeriodReader
    {
        public Task<FinanceOpeningPeriodAnswer> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceOpeningPeriodAnswer(run.Period, "1"));
    }

    /// <summary>SENTETIK: two currency candidates, with the run's hook after each answer. Not a Settings source.</summary>
    private sealed class SyntheticCandidates(Run run) : ISettingsMoneyCandidateReader
    {
        public async Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default)
        {
            await run.CandidatesAnsweredAsync();
            return [new MoneyCurrencyCandidateV1(Try, "TRY", "SENTETIK TL"), new MoneyCurrencyCandidateV1(Usd, "USD", "SENTETIK Dolar")];
        }
    }

    /// <summary>SENTETIK: every Finance action allowed for the single-amount path and the treasury read. Not a grant.</summary>
    private sealed class AllowedPermissions : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult<FinanceOpenItemReadAuthorityV1?>(
            new FinanceOpenItemReadAuthorityV1(context.CompanyId, context.ActorId, PermissionDecision.Allowed, PermissionDecision.Allowed));

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    /// <summary>
    /// SENTETIK fresh authority, company-wide: the preparer holds both names (so the self-decision rule, not a missing name,
    /// refuses them), the approvers only the approve name, the outsider none. Not a grant.
    /// </summary>
    private sealed class SyntheticAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted(permission) ? new PermissionScope(true, true,
            new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
            : PermissionScope.Denied);

        private bool Granted(string permission) => actor switch
        {
            Preparer => permission is ErpPermissions.FinanceOpeningBalancesPropose or ErpPermissions.FinanceOpeningBalancesApprove,
            Approver or SecondApprover => permission == ErpPermissions.FinanceOpeningBalancesApprove,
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
