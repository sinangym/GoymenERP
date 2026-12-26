using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;

// SAT-D556: migration-only SQL, fixed owner tables, no runtime SQL surface.
internal static class SalesLineCertificateRequestGuards
{
    internal const string DownGuardSql = """
        IF EXISTS (SELECT 1 FROM [sales].[QuoteLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified')
           OR EXISTS (SELECT 1 FROM [sales].[DraftLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified')
           OR EXISTS (SELECT 1 FROM [sales].[DraftRevisionLines] WITH (UPDLOCK, HOLDLOCK) WHERE [CertificateRequest] <> N'NotSpecified')
        BEGIN
            THROW 52766, 'A quote or order line holds a certificate request; AddLineCertificateRequests is not rolled back (forward fix).', 1;
        END;
        """;
}
