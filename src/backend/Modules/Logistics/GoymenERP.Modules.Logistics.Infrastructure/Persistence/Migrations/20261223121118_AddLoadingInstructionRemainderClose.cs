using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Logistics.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLoadingInstructionRemainderClose : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CloseReason",
                schema: "logistics",
                table: "LoadingInstructions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAtUtc",
                schema: "logistics",
                table: "LoadingInstructions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedBy",
                schema: "logistics",
                table: "LoadingInstructions",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoadingInstructions_Close",
                schema: "logistics",
                table: "LoadingInstructions",
                sql: "([ClosedBy] IS NULL AND [ClosedAtUtc] IS NULL AND [CloseReason] IS NULL) OR ([Status] = 2 AND [ClosedBy] IS NOT NULL AND LEN([ClosedBy]) > 0 AND [ClosedAtUtc] IS NOT NULL AND [CloseReason] IS NOT NULL AND LEN([CloseReason]) > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""IF EXISTS (SELECT 1 FROM [logistics].[LoadingInstructions] WHERE [ClosedAtUtc] IS NOT NULL) BEGIN THROW 52699, 'Loading instructions with a closed remainder exist; AddLoadingInstructionRemainderClose is not rolled back (forward fix).', 1; END;""");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoadingInstructions_Close",
                schema: "logistics",
                table: "LoadingInstructions");

            migrationBuilder.DropColumn(
                name: "CloseReason",
                schema: "logistics",
                table: "LoadingInstructions");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                schema: "logistics",
                table: "LoadingInstructions");

            migrationBuilder.DropColumn(
                name: "ClosedBy",
                schema: "logistics",
                table: "LoadingInstructions");
        }
    }
}
