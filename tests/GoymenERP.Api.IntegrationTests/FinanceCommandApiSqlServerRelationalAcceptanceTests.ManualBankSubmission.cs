using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceCommandApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Manual_bank_payment_reaches_the_approval_list_only_after_submission_and_the_submission_down_refuses()
    {
        // SINAN-CEVAP Issue #1189 7884498226 (option A): a saved draft is not in Onaylarım and cannot be approved; the preparer
        // checks it and sends it for approval (only the preparer may send); it is then listed and approved once. A SQL check rejects a submitted row
        // without its submitter, and the migration's Down refuses (52598) while a submission is stored. SENTETIK data only.
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<IFinancePartyAccountPort>();
            services.AddSingleton<SyntheticGate>();
            services.AddScoped<IFinancePartyAccountPort, SyntheticParties>();
        });
        var guard = Assert.IsType<SqlOperation>(new AddManualBankPaymentSubmission().DownOperations[0]).Sql;
        var bank = await run.ApprovedBankAccountAsync(CompanyA);
        await run.GrantAsync(Proposer, CompanyA, ManualPaymentPreparerGrants);
        await run.GrantAsync(Approver, CompanyA, ManualPaymentDeciderGrants);
        using var maker = run.Client(Proposer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);

        Guid id;
        string preparer;
        using (var saved = await maker.SendAsync(Post(FinanceEndpoints.ManualBankPaymentsPath,
                   "SENTETIK-submission-save", Guid.NewGuid().ToString("N"), PaymentSave(bank, null))))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var resource = (await Json(saved)).GetProperty("resource");
            id = resource.GetProperty("id").GetGuid();
            preparer = resource.GetProperty("preparedBy").GetString()!;
        }
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");
        Assert.False(await ListedAsync());
        using (var early = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/approval",
                   "SENTETIK-submission-early", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(id, "1"))))
        {
            Assert.Equal((HttpStatusCode)422, early.StatusCode);
        }

        // A checker without the draft save grant cannot send someone else's draft.
        using (var foreignSend = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/submission",
                   "SENTETIK-submission-checker", Guid.NewGuid().ToString("N"), new SubmitManualBankPaymentRequest(id, "1"))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, foreignSend.StatusCode);
        }
        // SINAN-CEVAP R18 (decision 13): even with the draft save grant, only the preparer sends; nothing changes.
        await run.GrantAsync(Approver, CompanyA, FinancePermissionNames.ManualBankPaymentDraftSave);
        using (var otherEditor = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/submission",
                   "SENTETIK-submission-other-editor", Guid.NewGuid().ToString("N"), new SubmitManualBankPaymentRequest(id, "1"))))
        {
            Assert.Equal((HttpStatusCode)422, otherEditor.StatusCode);
            Assert.Equal(ManualBankPaymentService.SubmitterNotPreparerCode, Issue(await Json(otherEditor)));
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id=@id AND Status=0 AND Version=1 AND SubmittedBy IS NULL",
            ("@id", id)));
        Assert.False(await ListedAsync());
        var original = Guid.NewGuid().ToString("N");
        using (var submitted = await maker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/submission",
                   "SENTETIK-submission-send", original, new SubmitManualBankPaymentRequest(id, "1"))))
        {
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
            var resource = (await Json(submitted)).GetProperty("resource");
            Assert.Equal(("Submitted", "2", preparer), (resource.GetProperty("status").GetString(),
                resource.GetProperty("version").GetString(), resource.GetProperty("submittedBy").GetString()));
        }
        using (var replay = await maker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/submission",
                   "SENTETIK-submission-send", Guid.NewGuid().ToString("N"), new SubmitManualBankPaymentRequest(id, "1"))))
        {
            Assert.Equal(HttpStatusCode.OK, replay.StatusCode); AssertReplayOf(replay, original);
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.ManualBankPayments WHERE Id=@id AND Status=3 AND Version=2 AND SubmittedBy=@by "
            + "AND SubmittedAtUtc IS NOT NULL AND ApprovedBy IS NULL", ("@id", id), ("@by", preparer)));
        Assert.True(await ListedAsync());

        // The table itself refuses a submitted row without its submitter.
        var shape = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.ManualBankPayments SET SubmittedBy = NULL WHERE Id = @id; SELECT 1;", ("@id", id)));
        Assert.Contains("CK_ManualBankPayments_Submission", shape.Message, StringComparison.Ordinal);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52598, refused.Number);

        using (var approved = await checker.SendAsync(Post($"{FinanceEndpoints.ManualBankPaymentsPath}/{id:D}/approval",
                   "SENTETIK-submission-approve", Guid.NewGuid().ToString("N"), new ApproveManualBankPaymentRequest(id, "2"))))
        {
            Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
            var resource = (await Json(approved)).GetProperty("resource");
            Assert.Equal(("Approved", "3", preparer), (resource.GetProperty("status").GetString(),
                resource.GetProperty("version").GetString(), resource.GetProperty("submittedBy").GetString()));
        }
        Assert.False(await ListedAsync());
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId=@id", ("@id", id)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.Commands WHERE ManualBankPaymentId=@id AND CommandName=@name",
            ("@id", id), ("@name", "finance.manual-bank-payment.submit")));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.manual-bank-payment.submitted.v1' AND EntityId=@id",
            ("@id", id.ToString("D"))));
        var stillRefused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52598, stillRefused.Number);

        async Task<bool> ListedAsync()
        {
            using var inbox = await checker.GetAsync(WorkInboxEndpoints.Path + "?view=awaiting-my-decision");
            Assert.Equal(HttpStatusCode.OK, inbox.StatusCode);
            return (await Json(inbox)).GetProperty("items").EnumerateArray()
                .Any(item => item.GetProperty("itemId").GetGuid() == id);
        }
    }
}
