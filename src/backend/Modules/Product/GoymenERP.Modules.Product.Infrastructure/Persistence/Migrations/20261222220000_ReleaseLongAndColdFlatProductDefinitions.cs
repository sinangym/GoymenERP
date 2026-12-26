using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Product.Infrastructure.Persistence.Migrations;

/// <summary>
/// KIM-D69, KIM-D120..KIM-D123, KIM-D130: publishes the long product families and the cold flat product families with their templates and controlled
/// values, exactly the rows of <see cref="ProductLongProductDefinitionV1"/> and <see cref="ProductColdFlatProductDefinitionV1"/> (a unit test compares
/// them). The two released cold coil families move from the shared coil template to the cold one. Data only; no card is written: Up refuses while a
/// card of those two families exists, because it would lose its template silently. Down is a forward-fix guard (THROW 52629, used by no other
/// migration): it refuses while a released row is missing or changed, or while a card or the replay history uses a released family, template or hot
/// grade; only then are the exact rows removed and the two cold families returned to the shared template.
/// </summary>
[DbContext(typeof(ProductDbContext))]
[Migration(MigrationId)]
public sealed class ReleaseLongAndColdFlatProductDefinitions : Migration
{
    public const string MigrationId = "20261222220000_ReleaseLongAndColdFlatProductDefinitions";

    private const string Released = """
        DECLARE @Families TABLE ([Id] uniqueidentifier NOT NULL, [Code] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Name] nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
            [Cins] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Tur] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Tip] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [RuleSet] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [SourceRef] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL);
        INSERT INTO @Families VALUES
            ('868b2b27-053f-49fe-80a8-20aa7624e35b', 'flat-bar', N'Lama/Silme', N'Hadde Profili', N'Sıcak Haddelenmiş', N'Lama/Silme', 'gdc-flat-bar', 'KIM-D69+KIM-D130'),
            ('5a12197b-b696-4b14-95ba-741efec9b5a9', 'square-bar', N'Kare Demir', N'Hadde Profili', N'Sıcak Haddelenmiş', N'Kare', 'gdc-square-bar', 'KIM-D69+KIM-D130'),
            ('29bc7b5c-c55a-49f3-a8c5-37c33c1a8275', 'equal-angle', N'Eşit Kollu Köşebent', N'Hadde Profili', N'Sıcak Haddelenmiş', N'Eşit Kollu Köşebent', 'gdc-equal-angle', 'KIM-D69+KIM-D130'),
            ('5e8eef0d-d256-475d-bb73-fdcf31cd39a7', 'unequal-angle', N'Farklı Kollu Köşebent', N'Hadde Profili', N'Sıcak Haddelenmiş', N'Farklı Kollu Köşebent', 'gdc-unequal-angle', 'KIM-D69+KIM-D130'),
            ('72f8a69f-e963-4c27-92b0-d1c577dc7d2d', 'rebar-straight', N'Nervürlü İnşaat Demiri (Düz Boy)', N'İnşaat Demiri', N'Nervürlü', N'Düz Boy', 'gdc-rebar', 'KIM-D69+KIM-D130'),
            ('85f76105-32ec-4a83-a503-b274a6b0c3b2', 'erw-round-tube', N'ERW Yuvarlak Boru', N'Boru ve Profil', N'ERW (Boyuna Dikişli)', N'Yuvarlak Boru', 'gdc-round-tube', 'KIM-D69+KIM-D130'),
            ('639e5b94-eadb-4ea9-ab93-930cee54a98b', 'erw-square-hollow', N'ERW Kare Kutu Profil', N'Boru ve Profil', N'ERW (Boyuna Dikişli)', N'Kare Kutu Profil', 'gdc-square-hollow', 'KIM-D69+KIM-D130'),
            ('0dad0624-f927-4ce5-ad84-34ed36300ed8', 'erw-rectangular-hollow', N'ERW Dikdörtgen Kutu Profil', N'Boru ve Profil', N'ERW (Boyuna Dikişli)', N'Dikdörtgen Kutu Profil', 'gdc-rectangular-hollow', 'KIM-D69+KIM-D130'),
            ('808d2fbd-0ea1-4d67-99b0-414b79d4753e', 'hea-profile', N'HEA Profil', N'Hadde Profili', N'Sıcak Haddelenmiş', N'HEA', 'gdc-structural-profile', 'KIM-D69+KIM-D130'),
            ('bf961047-8368-4314-9266-5f9c0f56499d', 'heb-profile', N'HEB Profil', N'Hadde Profili', N'Sıcak Haddelenmiş', N'HEB', 'gdc-structural-profile', 'KIM-D69+KIM-D130'),
            ('19803d29-b966-453e-916e-48f0fc7f79a1', 'ipe-profile', N'IPE Profil', N'Hadde Profili', N'Sıcak Haddelenmiş', N'IPE', 'gdc-structural-profile', 'KIM-D69+KIM-D130'),
            ('8c36638a-7d78-48e5-a3bc-8a0e673590dd', 'npu-profile', N'NPU Profil', N'Hadde Profili', N'Sıcak Haddelenmiş', N'NPU', 'gdc-structural-profile', 'KIM-D69+KIM-D130'),
            ('1210a156-2dc9-426e-bb52-c3dc1a5b804f', 'npi-profile', N'NPI Profil', N'Hadde Profili', N'Sıcak Haddelenmiş', N'NPI', 'gdc-structural-profile', 'KIM-D69+KIM-D130'),
            ('4d125879-ca35-4006-9d75-9c98ff44dc2a', 'cr-cut-sheet', N'Soğuk Haddelenmiş Kesilmiş Sac', N'Sac', N'Soğuk Haddelenmiş', N'Kesilmiş Sac', 'gdc-cut-sheet-plate', 'KIM-D69+KIM-D120+KIM-D121');
        DECLARE @Templates TABLE ([Id] uniqueidentifier NOT NULL, [Version] bigint NOT NULL, [Code] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Name] nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL, [SourceRef] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL);
        INSERT INTO @Templates VALUES
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, 'gdc-flat-bar-v1', N'GDC Lama/Silme Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('c92e9e5c-69d3-47f2-afc6-b28275760756', 1, 'gdc-square-bar-v1', N'GDC Kare Demir Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, 'gdc-equal-angle-v1', N'GDC Eşit Kollu Köşebent Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'gdc-unequal-angle-v1', N'GDC Farklı Kollu Köşebent Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('f5957aab-c03c-4bed-ab1b-600fd7a46a7e', 1, 'gdc-rebar-straight-v1', N'GDC Nervürlü İnşaat Demiri (Düz Boy) Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'gdc-erw-round-tube-v1', N'GDC ERW Yuvarlak Boru Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'gdc-erw-square-hollow-v1', N'GDC ERW Kare Kutu Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'gdc-erw-rectangular-hollow-v1', N'GDC ERW Dikdörtgen Kutu Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('16dc674d-356e-4be1-a097-cc764b1a81cd', 1, 'gdc-hea-profile-v1', N'GDC HEA Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('88b1f339-85cd-41d2-8fbe-292190865421', 1, 'gdc-heb-profile-v1', N'GDC HEB Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('bbd8de08-bc05-422f-9b49-7cc1024fae90', 1, 'gdc-ipe-profile-v1', N'GDC IPE Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('89d10498-3c48-410c-ab85-8c0a8c299d56', 1, 'gdc-npu-profile-v1', N'GDC NPU Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('7d5969c0-ee0d-451f-aa87-6c98f9a78f49', 1, 'gdc-npi-profile-v1', N'GDC NPI Profil Teknik Kartı', 'KIM-D69+KIM-D130'),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'gdc-cold-flat-coil-v1', N'GDC Soğuk, Galvanizli ve Boyalı Rulo ve Dilinmiş Bant Teknik Kartı', 'KIM-D69+KIM-D120+KIM-D121'),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'gdc-cold-cut-sheet-v1', N'GDC Soğuk, Galvanizli ve Boyalı Kesilmiş Sac Teknik Kartı', 'KIM-D69+KIM-D120+KIM-D121');
        DECLARE @Links TABLE ([TemplateId] uniqueidentifier NOT NULL, [TemplateVersion] bigint NOT NULL, [FamilyId] uniqueidentifier NOT NULL);
        INSERT INTO @Links VALUES
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, '868b2b27-053f-49fe-80a8-20aa7624e35b'),
            ('c92e9e5c-69d3-47f2-afc6-b28275760756', 1, '5a12197b-b696-4b14-95ba-741efec9b5a9'),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, '29bc7b5c-c55a-49f3-a8c5-37c33c1a8275'),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, '5e8eef0d-d256-475d-bb73-fdcf31cd39a7'),
            ('f5957aab-c03c-4bed-ab1b-600fd7a46a7e', 1, '72f8a69f-e963-4c27-92b0-d1c577dc7d2d'),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, '85f76105-32ec-4a83-a503-b274a6b0c3b2'),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, '639e5b94-eadb-4ea9-ab93-930cee54a98b'),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, '0dad0624-f927-4ce5-ad84-34ed36300ed8'),
            ('16dc674d-356e-4be1-a097-cc764b1a81cd', 1, '808d2fbd-0ea1-4d67-99b0-414b79d4753e'),
            ('88b1f339-85cd-41d2-8fbe-292190865421', 1, 'bf961047-8368-4314-9266-5f9c0f56499d'),
            ('bbd8de08-bc05-422f-9b49-7cc1024fae90', 1, '19803d29-b966-453e-916e-48f0fc7f79a1'),
            ('89d10498-3c48-410c-ab85-8c0a8c299d56', 1, '8c36638a-7d78-48e5-a3bc-8a0e673590dd'),
            ('7d5969c0-ee0d-451f-aa87-6c98f9a78f49', 1, '1210a156-2dc9-426e-bb52-c3dc1a5b804f'),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, '75e15f39-bfcb-4fea-9065-a602e2539439'),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, '1917d6df-f2de-4717-80fc-56255161b0d0'),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, '4d125879-ca35-4006-9d75-9c98ff44dc2a');
        DECLARE @Fields TABLE ([TemplateId] uniqueidentifier NOT NULL, [TemplateVersion] bigint NOT NULL, [Key] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Position] int NOT NULL, [Kind] int NOT NULL,
            [Role] varchar(32) COLLATE Latin1_General_100_BIN2 NULL, [Required] bit NOT NULL, [Dictionary] varchar(64) COLLATE Latin1_General_100_BIN2 NULL, [AllowsCandidate] bit NOT NULL,
            [AppliesWhenField] varchar(64) COLLATE Latin1_General_100_BIN2 NULL, [AppliesWhenCode] nvarchar(64) COLLATE Latin1_General_100_BIN2 NULL, [ParentField] varchar(64) COLLATE Latin1_General_100_BIN2 NULL);
        INSERT INTO @Fields VALUES
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, 'thickness-mm', 1, 1, 'thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, 'width-mm', 2, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, 'length-mm', 3, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('08f2fc44-b8d6-4ecc-a68f-969182a2e23f', 1, 'steel-grade', 4, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('c92e9e5c-69d3-47f2-afc6-b28275760756', 1, 'width-mm', 1, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('c92e9e5c-69d3-47f2-afc6-b28275760756', 1, 'length-mm', 2, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('c92e9e5c-69d3-47f2-afc6-b28275760756', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, 'thickness-mm', 1, 1, 'thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, 'width-mm', 2, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, 'length-mm', 3, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('944b8541-75d9-4985-b5f4-5c75481b48b0', 1, 'steel-grade', 4, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'thickness-mm', 1, 1, 'thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'width-mm', 2, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'height-mm', 3, 1, 'height', 1, NULL, 0, NULL, NULL, NULL),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'length-mm', 4, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('b835f963-0083-4039-9cc6-610e336a9d7f', 1, 'steel-grade', 5, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('f5957aab-c03c-4bed-ab1b-600fd7a46a7e', 1, 'outer-diameter-mm', 1, 1, 'outer-diameter', 1, NULL, 0, NULL, NULL, NULL),
            ('f5957aab-c03c-4bed-ab1b-600fd7a46a7e', 1, 'length-mm', 2, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('f5957aab-c03c-4bed-ab1b-600fd7a46a7e', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-rebar-grades', 0, NULL, NULL, NULL),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'outer-diameter-mm', 1, 1, 'outer-diameter', 1, NULL, 0, NULL, NULL, NULL),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'wall-thickness-mm', 2, 1, 'wall-thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'length-mm', 3, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'steel-grade', 4, 2, 'quality', 1, 'gdc-tube-grades', 0, NULL, NULL, NULL),
            ('f7ba3789-6093-4e01-af21-c691d05a896c', 1, 'coating', 5, 2, 'coating', 1, 'gdc-tube-finishes', 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'width-mm', 1, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'height-mm', 2, 1, 'height', 1, NULL, 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'wall-thickness-mm', 3, 1, 'wall-thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'length-mm', 4, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'steel-grade', 5, 2, 'quality', 1, 'gdc-tube-grades', 0, NULL, NULL, NULL),
            ('b8ad8ae4-8f85-4364-b6c0-6a3b265c8e4e', 1, 'coating', 6, 2, 'coating', 1, 'gdc-tube-finishes', 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'width-mm', 1, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'height-mm', 2, 1, 'height', 1, NULL, 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'wall-thickness-mm', 3, 1, 'wall-thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'length-mm', 4, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'steel-grade', 5, 2, 'quality', 1, 'gdc-tube-grades', 0, NULL, NULL, NULL),
            ('58325145-76f6-4232-8eb2-6eb008185e12', 1, 'coating', 6, 2, 'coating', 1, 'gdc-tube-finishes', 0, NULL, NULL, NULL),
            ('16dc674d-356e-4be1-a097-cc764b1a81cd', 1, 'length-mm', 1, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('16dc674d-356e-4be1-a097-cc764b1a81cd', 1, 'section-size', 2, 2, 'section-size', 1, 'gdc-hea-sizes', 0, NULL, NULL, NULL),
            ('16dc674d-356e-4be1-a097-cc764b1a81cd', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('88b1f339-85cd-41d2-8fbe-292190865421', 1, 'length-mm', 1, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('88b1f339-85cd-41d2-8fbe-292190865421', 1, 'section-size', 2, 2, 'section-size', 1, 'gdc-heb-sizes', 0, NULL, NULL, NULL),
            ('88b1f339-85cd-41d2-8fbe-292190865421', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('bbd8de08-bc05-422f-9b49-7cc1024fae90', 1, 'length-mm', 1, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('bbd8de08-bc05-422f-9b49-7cc1024fae90', 1, 'section-size', 2, 2, 'section-size', 1, 'gdc-ipe-sizes', 0, NULL, NULL, NULL),
            ('bbd8de08-bc05-422f-9b49-7cc1024fae90', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('89d10498-3c48-410c-ab85-8c0a8c299d56', 1, 'length-mm', 1, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('89d10498-3c48-410c-ab85-8c0a8c299d56', 1, 'section-size', 2, 2, 'section-size', 1, 'gdc-npu-sizes', 0, NULL, NULL, NULL),
            ('89d10498-3c48-410c-ab85-8c0a8c299d56', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('7d5969c0-ee0d-451f-aa87-6c98f9a78f49', 1, 'length-mm', 1, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('7d5969c0-ee0d-451f-aa87-6c98f9a78f49', 1, 'section-size', 2, 2, 'section-size', 1, 'gdc-npi-sizes', 0, NULL, NULL, NULL),
            ('7d5969c0-ee0d-451f-aa87-6c98f9a78f49', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-long-grades', 0, NULL, NULL, NULL),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'thickness-mm', 1, 1, 'thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'width-mm', 2, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'steel-grade', 3, 2, 'quality', 1, 'gdc-cold-grades', 0, NULL, NULL, NULL),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'coating', 4, 2, 'coating', 1, 'gdc-cold-finishes', 0, NULL, NULL, 'steel-grade'),
            ('66a05180-443f-438b-afd2-cbefe2493deb', 1, 'colour', 5, 2, NULL, 1, 'gdc-ral-colours', 0, 'coating', N'painted-z100', NULL),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'thickness-mm', 1, 1, 'thickness', 1, NULL, 0, NULL, NULL, NULL),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'width-mm', 2, 1, 'width', 1, NULL, 0, NULL, NULL, NULL),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'length-mm', 3, 1, 'length', 1, NULL, 0, NULL, NULL, NULL),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'steel-grade', 4, 2, 'quality', 1, 'gdc-cold-grades', 0, NULL, NULL, NULL),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'coating', 5, 2, 'coating', 1, 'gdc-cold-finishes', 0, NULL, NULL, 'steel-grade'),
            ('a3b3df92-4ea7-4d38-bac4-0b2fb02e4c00', 1, 'colour', 6, 2, NULL, 1, 'gdc-ral-colours', 0, 'coating', N'painted-z100', NULL);
        DECLARE @Entries TABLE ([Dictionary] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [Code] nvarchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [DisplayName] nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL,
            [Status] int NOT NULL, [SourceRef] varchar(64) COLLATE Latin1_General_100_BIN2 NOT NULL, [ParentCode] nvarchar(64) COLLATE Latin1_General_100_BIN2 NULL, [IsExplicitNone] bit NOT NULL);
        INSERT INTO @Entries VALUES
            ('gdc-long-grades', N'S235JR', N'S235JR', 1, 'KIM-D120+KIM-D123', NULL, 0),
            ('gdc-long-grades', N'S275JR', N'S275JR', 1, 'KIM-D120+KIM-D123', NULL, 0),
            ('gdc-long-grades', N'S355J2+N', N'S355J2+N', 1, 'KIM-D120+KIM-D123', NULL, 0),
            ('gdc-rebar-grades', N'B500C', N'B500C', 1, 'KIM-D69+KIM-D123', NULL, 0),
            ('gdc-tube-grades', N'S235JRH', N'S235JRH', 1, 'KIM-D120', NULL, 0),
            ('gdc-tube-finishes', N'uncoated', N'Boyasız (siyah)', 1, 'KIM-D122', NULL, 1),
            ('gdc-tube-finishes', N'primer', N'Antipas/astar boyalı', 1, 'KIM-D122', NULL, 0),
            ('gdc-hea-sizes', N'100', N'HEA 100', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'120', N'HEA 120', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'140', N'HEA 140', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'160', N'HEA 160', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'180', N'HEA 180', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'200', N'HEA 200', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'220', N'HEA 220', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'240', N'HEA 240', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'260', N'HEA 260', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'280', N'HEA 280', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'300', N'HEA 300', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'320', N'HEA 320', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'340', N'HEA 340', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'360', N'HEA 360', 1, 'KIM-D123', NULL, 0),
            ('gdc-hea-sizes', N'400', N'HEA 400', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'100', N'HEB 100', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'120', N'HEB 120', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'140', N'HEB 140', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'160', N'HEB 160', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'180', N'HEB 180', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'200', N'HEB 200', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'220', N'HEB 220', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'240', N'HEB 240', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'260', N'HEB 260', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'280', N'HEB 280', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'300', N'HEB 300', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'320', N'HEB 320', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'340', N'HEB 340', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'360', N'HEB 360', 1, 'KIM-D123', NULL, 0),
            ('gdc-heb-sizes', N'400', N'HEB 400', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'80', N'IPE 80', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'100', N'IPE 100', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'120', N'IPE 120', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'140', N'IPE 140', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'160', N'IPE 160', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'180', N'IPE 180', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'200', N'IPE 200', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'220', N'IPE 220', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'240', N'IPE 240', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'270', N'IPE 270', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'300', N'IPE 300', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'330', N'IPE 330', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'360', N'IPE 360', 1, 'KIM-D123', NULL, 0),
            ('gdc-ipe-sizes', N'400', N'IPE 400', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'80', N'NPU 80', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'100', N'NPU 100', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'120', N'NPU 120', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'140', N'NPU 140', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'160', N'NPU 160', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'180', N'NPU 180', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'200', N'NPU 200', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'220', N'NPU 220', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'240', N'NPU 240', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'260', N'NPU 260', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'280', N'NPU 280', 1, 'KIM-D123', NULL, 0),
            ('gdc-npu-sizes', N'300', N'NPU 300', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'80', N'NPI 80', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'100', N'NPI 100', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'120', N'NPI 120', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'140', N'NPI 140', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'160', N'NPI 160', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'180', N'NPI 180', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'200', N'NPI 200', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'220', N'NPI 220', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'240', N'NPI 240', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'260', N'NPI 260', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'280', N'NPI 280', 1, 'KIM-D123', NULL, 0),
            ('gdc-npi-sizes', N'300', N'NPI 300', 1, 'KIM-D123', NULL, 0),
            ('gdc-steel-grades', N'S275JR', N'S275JR', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-steel-grades', N'S355JR', N'S355JR', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-steel-grades', N'S355J2+N', N'S355J2+N', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-steel-grades', N'DD11', N'DD11', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-steel-grades', N'DD12', N'DD12', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-cold-grades', N'DC01', N'DC01', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-cold-grades', N'DC03', N'DC03', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-cold-grades', N'DC04', N'DC04', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-cold-grades', N'DX51D', N'DX51D', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-cold-finishes', N'uncoated', N'Kaplamasız', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 1),
            ('gdc-cold-finishes', N'Z40', N'Galvanizli Z40', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'Z50', N'Galvanizli Z50', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'Z60', N'Galvanizli Z60', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'Z100', N'Galvanizli Z100', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'Z140', N'Galvanizli Z140', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'Z275', N'Galvanizli Z275', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-cold-finishes', N'painted-z100', N'Boyalı (Z100 altlık)', 1, 'KIM-D69+KIM-D120+KIM-D121', N'DX51D', 0),
            ('gdc-ral-colours', N'RAL9002', N'RAL 9002', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL9006', N'RAL 9006', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL9010', N'RAL 9010', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL3009', N'RAL 3009', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL5010', N'RAL 5010', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL7016', N'RAL 7016', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0),
            ('gdc-ral-colours', N'RAL8017', N'RAL 8017', 1, 'KIM-D69+KIM-D120+KIM-D121', NULL, 0);

        """;

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(Released + """
            IF EXISTS (SELECT 1 FROM [product].[Families] AS [stored] INNER JOIN @Families AS [released] ON [released].[Id] = [stored].[Id] OR [released].[Code] = [stored].[Code])
                OR EXISTS (SELECT 1 FROM [product].[Templates] AS [stored] INNER JOIN @Templates AS [released] ON [released].[Id] = [stored].[Id] OR [released].[Code] = [stored].[Code])
                OR EXISTS (SELECT 1 FROM [product].[DictionaryEntries] AS [stored] INNER JOIN @Entries AS [released] ON [released].[Dictionary] = [stored].[Dictionary]
                    AND ([released].[Dictionary] <> 'gdc-steel-grades' OR [released].[Code] = [stored].[Code]))
                THROW 52629, 'A family, template or controlled value of the long and cold flat product release already exists; use a reviewed forward reconciliation.', 1;

            IF (SELECT COUNT(*) FROM [product].[TemplateFamilies] WHERE [FamilyId] IN ('75e15f39-bfcb-4fea-9065-a602e2539439', '1917d6df-f2de-4717-80fc-56255161b0d0') AND [TemplateId] = 'ca5be23e-1f56-40c7-9e4a-6cdfc5e884b2' AND [TemplateVersion] = 1) <> 2
                OR (SELECT COUNT(*) FROM [product].[TemplateFamilies] WHERE [FamilyId] IN ('75e15f39-bfcb-4fea-9065-a602e2539439', '1917d6df-f2de-4717-80fc-56255161b0d0')) <> 2
                THROW 52629, 'The released cold coil families are not on the shared coil template; use a reviewed forward reconciliation.', 1;

            IF EXISTS (SELECT 1 FROM [product].[Products] WITH (UPDLOCK, HOLDLOCK) WHERE [FamilyId] IN ('75e15f39-bfcb-4fea-9065-a602e2539439', '1917d6df-f2de-4717-80fc-56255161b0d0'))
                THROW 52629, 'A Product card of a cold coil family exists and would lose its template; use a reviewed forward reconciliation.', 1;

            DELETE FROM [product].[TemplateFamilies] WHERE [FamilyId] IN ('75e15f39-bfcb-4fea-9065-a602e2539439', '1917d6df-f2de-4717-80fc-56255161b0d0');
            INSERT INTO [product].[Families] ([Id], [Code], [Name], [Cins], [Tur], [Tip], [RuleSet], [SourceRef])
                SELECT [Id], [Code], [Name], [Cins], [Tur], [Tip], [RuleSet], [SourceRef] FROM @Families;
            INSERT INTO [product].[Templates] ([Id], [Version], [Code], [Name], [SourceRef])
                SELECT [Id], [Version], [Code], [Name], [SourceRef] FROM @Templates;
            INSERT INTO [product].[TemplateFamilies] ([TemplateId], [TemplateVersion], [FamilyId])
                SELECT [TemplateId], [TemplateVersion], [FamilyId] FROM @Links;
            INSERT INTO [product].[TemplateFields] ([TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField])
                SELECT [TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField] FROM @Fields;
            INSERT INTO [product].[DictionaryEntries] ([Dictionary], [Code], [DisplayName], [Status], [SourceRef], [ParentCode], [MassGm2], [IsExplicitNone])
                SELECT [Dictionary], [Code], [DisplayName], [Status], [SourceRef], [ParentCode], NULL, [IsExplicitNone] FROM @Entries;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(Released + """
            IF EXISTS (SELECT [Id], [Code], [Name], [Cins], [Tur], [Tip], [RuleSet], [SourceRef] FROM @Families EXCEPT SELECT [Id], [Code], [Name] COLLATE Latin1_General_100_BIN2 AS [Name], [Cins] COLLATE Latin1_General_100_BIN2 AS [Cins], [Tur] COLLATE Latin1_General_100_BIN2 AS [Tur], [Tip] COLLATE Latin1_General_100_BIN2 AS [Tip], [RuleSet], [SourceRef] COLLATE Latin1_General_100_BIN2 AS [SourceRef] FROM [product].[Families])
                OR EXISTS (SELECT [Id], [Version], [Code], [Name], [SourceRef] FROM @Templates EXCEPT SELECT [Id], [Version], [Code], [Name] COLLATE Latin1_General_100_BIN2 AS [Name], [SourceRef] COLLATE Latin1_General_100_BIN2 AS [SourceRef] FROM [product].[Templates])
                OR EXISTS (SELECT [TemplateId], [TemplateVersion], [FamilyId] FROM @Links EXCEPT SELECT [TemplateId], [TemplateVersion], [FamilyId] FROM [product].[TemplateFamilies])
                OR EXISTS (SELECT [TemplateId], [TemplateVersion], [FamilyId] FROM [product].[TemplateFamilies] WHERE [TemplateId] IN (SELECT [Id] FROM @Templates) OR [FamilyId] IN (SELECT [Id] FROM @Families) EXCEPT SELECT [TemplateId], [TemplateVersion], [FamilyId] FROM @Links)
                OR EXISTS (SELECT [TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField] FROM @Fields EXCEPT SELECT [TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField] FROM [product].[TemplateFields])
                OR EXISTS (SELECT [TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField] FROM [product].[TemplateFields] WHERE [TemplateId] IN (SELECT [Id] FROM @Templates) EXCEPT SELECT [TemplateId], [TemplateVersion], [Key], [Position], [Kind], [Role], [Required], [Dictionary], [AllowsCandidate], [AppliesWhenField], [AppliesWhenCode], [ParentField] FROM @Fields)
                OR EXISTS (SELECT [Dictionary], [Code], [DisplayName], [Status], [SourceRef], [ParentCode], [IsExplicitNone] FROM @Entries EXCEPT SELECT [Dictionary], [Code], [DisplayName] COLLATE Latin1_General_100_BIN2 AS [DisplayName], [Status], [SourceRef] COLLATE Latin1_General_100_BIN2 AS [SourceRef], [ParentCode], [IsExplicitNone] FROM [product].[DictionaryEntries])
                OR EXISTS (SELECT [Dictionary], [Code], [DisplayName] COLLATE Latin1_General_100_BIN2 AS [DisplayName], [Status], [SourceRef] COLLATE Latin1_General_100_BIN2 AS [SourceRef], [ParentCode], [IsExplicitNone] FROM [product].[DictionaryEntries] WHERE [Dictionary] IN (SELECT [Dictionary] FROM @Entries WHERE [Dictionary] <> 'gdc-steel-grades') EXCEPT SELECT [Dictionary], [Code], [DisplayName], [Status], [SourceRef], [ParentCode], [IsExplicitNone] FROM @Entries)
                OR EXISTS (SELECT 1 FROM [product].[DictionaryEntries] AS [stored] INNER JOIN @Entries AS [released] ON [released].[Dictionary] = [stored].[Dictionary] AND [released].[Code] = [stored].[Code] WHERE [stored].[MassGm2] IS NOT NULL)
                THROW 52629, 'The long and cold flat product release is partial or changed; use a reviewed forward fix.', 1;

            IF EXISTS (SELECT 1 FROM [product].[Products] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [FamilyId] IN (SELECT [Id] FROM @Families)
                       OR TRY_CONVERT(uniqueidentifier, JSON_VALUE([ReferencesJson], '$.templateId')) IN (SELECT [Id] FROM @Templates)
                       OR (TRY_CONVERT(uniqueidentifier, JSON_VALUE([ReferencesJson], '$.templateId')) IN ('ca5be23e-1f56-40c7-9e4a-6cdfc5e884b2', '57937348-393e-4982-a5a4-63eff8be40c9')
                           AND JSON_VALUE([ReferencesJson], '$.attributes."steel-grade"') COLLATE Latin1_General_100_BIN2 IN (SELECT [Code] FROM @Entries WHERE [Dictionary] = 'gdc-steel-grades')))
                THROW 52629, 'Product cards reference the long and cold flat product release; rollback requires a reviewed forward fix.', 1;

            IF OBJECT_ID(N'[idempotency].[GroupSharedCommandTerminals]', N'U') IS NOT NULL
               AND EXISTS (SELECT 1 FROM [idempotency].[GroupSharedCommandTerminals]
                    WHERE [Subject] = 'Product'
                      AND (TRY_CONVERT(uniqueidentifier, JSON_VALUE([ResponseJson], '$.card.product.familyId')) IN (SELECT [Id] FROM @Families)
                       OR TRY_CONVERT(uniqueidentifier, JSON_VALUE([ResponseJson], '$.card.references.templateId')) IN (SELECT [Id] FROM @Templates)
                       OR (TRY_CONVERT(uniqueidentifier, JSON_VALUE([ResponseJson], '$.card.references.templateId')) IN ('ca5be23e-1f56-40c7-9e4a-6cdfc5e884b2', '57937348-393e-4982-a5a4-63eff8be40c9')
                           AND JSON_VALUE([ResponseJson], '$.card.references.attributes."steel-grade"') COLLATE Latin1_General_100_BIN2 IN (SELECT [Code] FROM @Entries WHERE [Dictionary] = 'gdc-steel-grades'))))
                THROW 52629, 'Product replay history references the long and cold flat product release; rollback requires a reviewed forward fix.', 1;

            DELETE FROM [product].[TemplateFields] WHERE [TemplateId] IN (SELECT [Id] FROM @Templates);
            DELETE FROM [product].[TemplateFamilies] WHERE [TemplateId] IN (SELECT [Id] FROM @Templates);
            DELETE FROM [product].[Templates] WHERE [Id] IN (SELECT [Id] FROM @Templates);
            DELETE FROM [product].[Families] WHERE [Id] IN (SELECT [Id] FROM @Families);
            DELETE [stored] FROM [product].[DictionaryEntries] AS [stored]
                INNER JOIN @Entries AS [released] ON [released].[Dictionary] = [stored].[Dictionary] AND [released].[Code] = [stored].[Code];
            INSERT INTO [product].[TemplateFamilies] ([TemplateId], [TemplateVersion], [FamilyId])
                SELECT 'ca5be23e-1f56-40c7-9e4a-6cdfc5e884b2', 1, [Id] FROM [product].[Families] WHERE [Id] IN ('75e15f39-bfcb-4fea-9065-a602e2539439', '1917d6df-f2de-4717-80fc-56255161b0d0');
            """);
    }
}
