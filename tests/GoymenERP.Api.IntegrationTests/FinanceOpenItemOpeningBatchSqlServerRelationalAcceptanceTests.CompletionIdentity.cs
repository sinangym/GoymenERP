using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Combined opening base (FNS-D293): the late completion's exception to "one document, one holder" is only the one
/// applied opening line it completes. The same sales number on another Cari, or a document the ERP admitted, is still refused
/// at the preview; a completion line is never accepted for them. SENTETIK parties, numbers and amounts.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_late_completion_is_refused_for_the_same_number_on_another_Cari_and_for_a_document_the_ERP_admitted()
    {
        await using var run = await Run.StartAsync();
        var first = run.Party("CAR-000381", "SENTETIK TAMAMLAMA ALFA", salesCode: "120.01.SNT381", isCustomer: true);
        run.Party("CAR-000382", "SENTETIK TAMAMLAMA BETA", salesCode: "120.01.SNT382", isCustomer: true);
        await ApproveNormalAsync(run, Csv("MIKRO,CI-1,CAR-000381,Fatura,SNT-CI-1,2026-12-01,,TRY,1000,400,,"), "ci-1");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(first, FinanceInvoiceProducerV1.Sales, "ci-erp",
            new DateOnly(2027, 1, 5), "10.00", officialNo: "SNT2026000000381")).Outcome);
        run.Late.Posted();

        await using var scope = run.Open(CompanyA, Preparer);
        // The completed opening line's own Cari: the missing part is accepted (the narrow exception).
        var own = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-ci-own.csv",
            Declared("MIKRO,CI-2,CAR-000381,Fatura,SNT-CI-1,2026-12-01,,TRY,1000,600,,,0,SENTETIK dekont"), default);
        Assert.Empty(own.Issues);
        Assert.Single(own.Completions);

        // The same sales number on another Cari is the same document; it is not that Cari's opening line to complete.
        var other = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-ci-other.csv",
            Declared("MIKRO,CI-3,CAR-000382,Fatura,SNT-CI-1,2026-12-01,,TRY,1000,600,,,0,SENTETIK dekont"), default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherPartyInOpenBatch),
                (2, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionDeclarationNotAllowed)],
            other.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)).OrderBy(issue => issue.Field, StringComparer.Ordinal));
        Assert.Empty(other.Completions);

        // A document the ERP admitted is never an opening line, completion or not.
        var erp = await scope.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-ci-erp.csv",
            Declared("MIKRO,CI-4,CAR-000381,Fatura,SNT2026000000381,2026-12-01,,TRY,10,5,,,0,SENTETIK dekont"), default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp),
                (2, "kesimOncesiOdenen", FinanceOpeningLateTransferCodesV1.CompletionDeclarationNotAllowed)],
            erp.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)).OrderBy(issue => issue.Field, StringComparer.Ordinal));
        Assert.Empty(erp.Completions);
    }
}
