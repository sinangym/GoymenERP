using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Product.Infrastructure.PriceLists.Migrations
{
    /// <inheritdoc />
    public partial class AddBarAngleRebarWeightRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductProfileWeightLines_Shape",
                schema: "product",
                table: "ProductProfileWeightLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductProfileWeightLines_Shape",
                schema: "product",
                table: "ProductProfileWeightLines",
                sql: "([SectionKind] = 'Profile' AND [WidthMm] IS NOT NULL AND [HeightMm] IS NOT NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NOT NULL AND [ProfileSeries] IS NULL AND [ProfileSize] IS NULL AND [WidthMm] > 0 AND [HeightMm] > 0 AND 2 * [WallThicknessMm] <= [WidthMm] AND 2 * [WallThicknessMm] <= [HeightMm]) OR ([SectionKind] = 'RoundTube' AND [WidthMm] IS NULL AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NOT NULL AND [WallThicknessMm] IS NOT NULL AND [ProfileSeries] IS NULL AND [ProfileSize] IS NULL AND [OuterDiameterMm] > 0 AND 2 * [WallThicknessMm] <= [OuterDiameterMm]) OR ([SectionKind] = 'StructuralProfile' AND [WidthMm] IS NULL AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NULL AND [ProfileSeries] IN ('UPN', 'NPI', 'IPE', 'HEA', 'HEB', 'HEM') AND LEN([ProfileSize]) > 0 AND [ProfileSize] NOT LIKE '%[^A-Z0-9.]%') OR ([ProfileSeries] IS NULL AND [ProfileSize] IS NULL AND (([SectionKind] = 'FlatBar' AND [WidthMm] > 0 AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NULL AND [WidthMm] IS NOT NULL AND [WallThicknessMm] IS NOT NULL AND [WallThicknessMm] <= [WidthMm]) OR ([SectionKind] = 'EqualAngle' AND [WidthMm] > 0 AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NULL AND [WidthMm] IS NOT NULL AND [WallThicknessMm] IS NOT NULL AND [WallThicknessMm] < [WidthMm]) OR ([SectionKind] = 'UnequalAngle' AND [WidthMm] IS NOT NULL AND [HeightMm] IS NOT NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NOT NULL AND [WallThicknessMm] < [WidthMm] AND [WallThicknessMm] < [HeightMm] AND [WidthMm] <> [HeightMm]) OR ([SectionKind] = 'SquareBar' AND [WidthMm] IS NOT NULL AND [WidthMm] > 0 AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NULL) OR ([SectionKind] = 'Rebar' AND [OuterDiameterMm] IS NOT NULL AND [OuterDiameterMm] > 0 AND [WidthMm] IS NULL AND [HeightMm] IS NULL AND [WallThicknessMm] IS NULL)))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward fix: a bar, angle or rebar row has no place in the old check; while one exists nothing is rolled back.
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [product].[ProductProfileWeightLines]
                           WHERE [SectionKind] IN ('FlatBar', 'SquareBar', 'EqualAngle', 'UnequalAngle', 'Rebar'))
                BEGIN
                    THROW 52668, 'A profile weight line of a bar, angle or rebar exists; AddBarAngleRebarWeightRows is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductProfileWeightLines_Shape",
                schema: "product",
                table: "ProductProfileWeightLines");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductProfileWeightLines_Shape",
                schema: "product",
                table: "ProductProfileWeightLines",
                sql: "([SectionKind] = 'Profile' AND [WidthMm] IS NOT NULL AND [HeightMm] IS NOT NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NOT NULL AND [ProfileSeries] IS NULL AND [ProfileSize] IS NULL AND [WidthMm] > 0 AND [HeightMm] > 0 AND 2 * [WallThicknessMm] <= [WidthMm] AND 2 * [WallThicknessMm] <= [HeightMm]) OR ([SectionKind] = 'RoundTube' AND [WidthMm] IS NULL AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NOT NULL AND [WallThicknessMm] IS NOT NULL AND [ProfileSeries] IS NULL AND [ProfileSize] IS NULL AND [OuterDiameterMm] > 0 AND 2 * [WallThicknessMm] <= [OuterDiameterMm]) OR ([SectionKind] = 'StructuralProfile' AND [WidthMm] IS NULL AND [HeightMm] IS NULL AND [OuterDiameterMm] IS NULL AND [WallThicknessMm] IS NULL AND [ProfileSeries] IN ('UPN', 'NPI', 'IPE', 'HEA', 'HEB', 'HEM') AND LEN([ProfileSize]) > 0 AND [ProfileSize] NOT LIKE '%[^A-Z0-9.]%')");
        }
    }
}
