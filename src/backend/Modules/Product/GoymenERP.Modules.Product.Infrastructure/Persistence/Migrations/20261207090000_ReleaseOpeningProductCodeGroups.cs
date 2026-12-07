using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;

/// <summary>
/// Publishes the approved opening Product code groups BRP, INS, HAD (KIM-D89, KIM-D106) and HRD, HZM
/// (KIM-D108) exactly like <see cref="ReleaseInitialProductCodeGroup"/>: data only, global rows with the
/// UUIDv5 ids of <see cref="ProductInitialCodeGroupV1"/>. Up refuses an existing identity, name or prefix
/// collision instead of adopting an unverified row. Down is a forward-fix guard (THROW 52548, used by no
/// other migration): it refuses while any of the five rows is missing or changed, or while a Product card,
/// code counter, code registration or replay history references one of them; only then are the exact
/// unused rows removed.
/// </summary>
[DbContext(typeof(ProductDbContext))]
[Migration(MigrationId)]
public sealed class ReleaseOpeningProductCodeGroups : Migration
{
    public const string MigrationId = "20261207090000_ReleaseOpeningProductCodeGroups";

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF EXISTS (SELECT 1 FROM [product].[CodeGroups]
                WHERE [Id] IN ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                               'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                               '06c8b876-2a0c-5abd-a210-bcb78c66c1fa')
                   OR [Name] IN (N'Boru ve profil', N'İnşaat demiri ve çelik hasır', N'Hadde profili', N'Hurda', N'Hizmet')
                   OR [Prefix] IN ('BRP', 'INS', 'HAD', 'HRD', 'HZM'))
                THROW 52548, 'Product opening code-group release conflicts with an existing group; use a reviewed forward reconciliation.', 1;

            INSERT INTO [product].[CodeGroups] ([Id], [Name], [Prefix])
            VALUES ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', N'Boru ve profil', 'BRP'),
                   ('7ced2162-4fec-51f4-ad79-1b86b0591adb', N'İnşaat demiri ve çelik hasır', 'INS'),
                   ('c24b6c61-c6e6-55b6-a9e9-fe856080916f', N'Hadde profili', 'HAD'),
                   ('f8d0e107-caca-552b-ac23-8117f4d80f4a', N'Hurda', 'HRD'),
                   ('06c8b876-2a0c-5abd-a210-bcb78c66c1fa', N'Hizmet', 'HZM');
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            IF (SELECT COUNT(*) FROM [product].[CodeGroups] AS [g]
                    INNER JOIN (VALUES
                        (CAST('7cc2cccb-1ae9-50da-bd96-9a36e630a785' AS uniqueidentifier), N'Boru ve profil', CAST('BRP' AS varchar(32))),
                        (CAST('7ced2162-4fec-51f4-ad79-1b86b0591adb' AS uniqueidentifier), N'İnşaat demiri ve çelik hasır', CAST('INS' AS varchar(32))),
                        (CAST('c24b6c61-c6e6-55b6-a9e9-fe856080916f' AS uniqueidentifier), N'Hadde profili', CAST('HAD' AS varchar(32))),
                        (CAST('f8d0e107-caca-552b-ac23-8117f4d80f4a' AS uniqueidentifier), N'Hurda', CAST('HRD' AS varchar(32))),
                        (CAST('06c8b876-2a0c-5abd-a210-bcb78c66c1fa' AS uniqueidentifier), N'Hizmet', CAST('HZM' AS varchar(32))))
                        AS [e] ([Id], [Name], [Prefix])
                        ON [g].[Id] = [e].[Id]
                       AND [g].[Name] COLLATE Latin1_General_100_BIN2 = [e].[Name] COLLATE Latin1_General_100_BIN2
                       AND DATALENGTH([g].[Name]) = DATALENGTH([e].[Name])
                       AND [g].[Prefix] COLLATE Latin1_General_100_BIN2 = [e].[Prefix] COLLATE Latin1_General_100_BIN2
                       AND DATALENGTH([g].[Prefix]) = DATALENGTH([e].[Prefix])) <> 5
                OR (SELECT COUNT(*) FROM [product].[CodeGroups]
                    WHERE [Id] IN ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                                   'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                                   '06c8b876-2a0c-5abd-a210-bcb78c66c1fa')
                       OR [Name] IN (N'Boru ve profil', N'İnşaat demiri ve çelik hasır', N'Hadde profili', N'Hurda', N'Hizmet')
                       OR [Prefix] IN ('BRP', 'INS', 'HAD', 'HRD', 'HZM')) <> 5
                THROW 52548, 'Product opening code-group release is missing or changed; ReleaseOpeningProductCodeGroups is not rolled back (forward fix).', 1;

            IF EXISTS (SELECT 1 FROM [product].[Products]
                    WHERE [GroupId] IN ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                                        'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                                        '06c8b876-2a0c-5abd-a210-bcb78c66c1fa'))
                OR EXISTS (SELECT 1 FROM [product].[CodeCounters] WHERE [Prefix] IN ('BRP', 'INS', 'HAD', 'HRD', 'HZM'))
                OR EXISTS (SELECT 1 FROM [product].[CodeRegistrations]
                    WHERE [Code] LIKE 'BRP-%' OR [Code] LIKE 'INS-%' OR [Code] LIKE 'HAD-%'
                       OR [Code] LIKE 'HRD-%' OR [Code] LIKE 'HZM-%')
                THROW 52548, 'Product cards or code history reference an opening code group; ReleaseOpeningProductCodeGroups is not rolled back (forward fix).', 1;

            IF OBJECT_ID(N'[idempotency].[GroupSharedCommandTerminals]', N'U') IS NOT NULL
               AND EXISTS (SELECT 1 FROM [idempotency].[GroupSharedCommandTerminals]
                    WHERE [Subject] = 'Product'
                      AND [CommandName] IN ('product.draft.create.v1', 'product.draft.basic-edit.v1',
                                            'product.card.activate.v1', 'product.card.deactivate.v1',
                                            'product.card.reactivate.v1')
                      AND (TRY_CAST(JSON_VALUE([ResponseJson], '$.card.product.groupId') AS uniqueidentifier) IN
                               ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                                'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                                '06c8b876-2a0c-5abd-a210-bcb78c66c1fa')
                           OR EXISTS (SELECT 1
                               FROM OPENJSON([ResponseJson], '$.products')
                                   WITH ([GroupId] uniqueidentifier '$.groupId') AS [product]
                               WHERE [product].[GroupId] IN
                                   ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                                    'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                                    '06c8b876-2a0c-5abd-a210-bcb78c66c1fa'))))
                THROW 52548, 'Product replay history references an opening code group; ReleaseOpeningProductCodeGroups is not rolled back (forward fix).', 1;

            DELETE FROM [product].[CodeGroups]
            WHERE [Id] IN ('7cc2cccb-1ae9-50da-bd96-9a36e630a785', '7ced2162-4fec-51f4-ad79-1b86b0591adb',
                           'c24b6c61-c6e6-55b6-a9e9-fe856080916f', 'f8d0e107-caca-552b-ac23-8117f4d80f4a',
                           '06c8b876-2a0c-5abd-a210-bcb78c66c1fa');
            """);
    }
}
