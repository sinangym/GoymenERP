using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7560369948; KIM-D108): a service (HZM) product has no stock unit, so
    /// the four stock-unit binding columns of the draft, quote and request lines become nullable, all set or all null
    /// (<c>CK_*Lines_StockUnit</c>). Up keeps every existing row as it is. Down refuses (52553, used by no other migration)
    /// while any line has no stock unit: those service lines cannot be given an invented one (forward fix).
    /// </summary>
    public partial class AllowServiceLineWithoutStockUnit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "RequestLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "QuoteLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "DraftLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RequestLines_StockUnit",
                schema: "sales",
                table: "RequestLines",
                sql: "([StockUnitCompanyId] IS NULL AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL) OR ([StockUnitCompanyId] IS NOT NULL AND [StockUnitId] IS NOT NULL AND [StockUnitProfileId] IS NOT NULL AND [StockUnitProfileVersion] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_QuoteLines_StockUnit",
                schema: "sales",
                table: "QuoteLines",
                sql: "([StockUnitCompanyId] IS NULL AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL) OR ([StockUnitCompanyId] IS NOT NULL AND [StockUnitId] IS NOT NULL AND [StockUnitProfileId] IS NOT NULL AND [StockUnitProfileVersion] IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_DraftLines_StockUnit",
                schema: "sales",
                table: "DraftLines",
                sql: "([StockUnitCompanyId] IS NULL AND [StockUnitId] IS NULL AND [StockUnitProfileId] IS NULL AND [StockUnitProfileVersion] IS NULL) OR ([StockUnitCompanyId] IS NOT NULL AND [StockUnitId] IS NOT NULL AND [StockUnitProfileId] IS NOT NULL AND [StockUnitProfileVersion] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sales].[DraftLines] WITH (UPDLOCK, HOLDLOCK) WHERE [StockUnitId] IS NULL)
                    OR EXISTS (SELECT 1 FROM [sales].[QuoteLines] WITH (UPDLOCK, HOLDLOCK) WHERE [StockUnitId] IS NULL)
                    OR EXISTS (SELECT 1 FROM [sales].[RequestLines] WITH (UPDLOCK, HOLDLOCK) WHERE [StockUnitId] IS NULL)
                BEGIN
                    THROW 52553, 'A sales line of a service product has no stock unit; AllowServiceLineWithoutStockUnit is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_RequestLines_StockUnit",
                schema: "sales",
                table: "RequestLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_QuoteLines_StockUnit",
                schema: "sales",
                table: "QuoteLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DraftLines_StockUnit",
                schema: "sales",
                table: "DraftLines");

            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "RequestLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "RequestLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "QuoteLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "QuoteLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "StockUnitProfileVersion",
                schema: "sales",
                table: "DraftLines",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitProfileId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "StockUnitCompanyId",
                schema: "sales",
                table: "DraftLines",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);
        }
    }
}
