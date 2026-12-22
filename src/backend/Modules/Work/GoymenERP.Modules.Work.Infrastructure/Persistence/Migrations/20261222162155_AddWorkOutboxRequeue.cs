using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Work.Infrastructure.Persistence.Migrations
{
    /// <summary>AG-064: two empty columns on the delivery record; existing rows keep them empty.</summary>
    public partial class AddWorkOutboxRequeue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PreviousPosition",
                schema: "work",
                table: "OutboxDeliveries",
                type: "varchar(256)",
                unicode: false,
                maxLength: 256,
                nullable: true,
                collation: "Latin1_General_100_BIN2");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RequeuedAtUtc",
                schema: "work",
                table: "OutboxDeliveries",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_WorkOutboxDeliveries_Requeue",
                schema: "work",
                table: "OutboxDeliveries",
                sql: "([PreviousPosition] IS NULL OR LEN([PreviousPosition]) > 0) AND ([RequeuedAtUtc] IS NULL OR [Status] = 2)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [work].[OutboxDeliveries] WITH (UPDLOCK, HOLDLOCK)
                    WHERE [PreviousPosition] IS NOT NULL OR [RequeuedAtUtc] IS NOT NULL)
                BEGIN
                    THROW 52640, 'Outbox deliveries carry the position a requeue reads from or a waiting requeue; AddWorkOutboxRequeue is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_WorkOutboxDeliveries_Requeue",
                schema: "work",
                table: "OutboxDeliveries");

            migrationBuilder.DropColumn(
                name: "PreviousPosition",
                schema: "work",
                table: "OutboxDeliveries");

            migrationBuilder.DropColumn(
                name: "RequeuedAtUtc",
                schema: "work",
                table: "OutboxDeliveries");
        }
    }
}
