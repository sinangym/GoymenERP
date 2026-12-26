using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutputAccountClasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OutputAccountClasses",
                schema: "inventory",
                columns: table => new
                {
                    CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LabelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountClass = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    Basis = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    RecordedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutputAccountClasses", x => new { x.CompanyId, x.LabelId });
                    table.CheckConstraint("CK_OutputAccountClasses_Values", "[AccountClass] IN ('SemiFinished','FinishedProduced') AND LEN([RecordedBy]) > 0 AND LEN([CorrelationId]) > 0 AND (([Basis] IN ('ProductCard','Recorder') AND [Reason] IS NULL) OR ([Basis] = 'Later' AND [Reason] IS NOT NULL AND LEN(LTRIM(RTRIM([Reason]))) > 0))");
                    table.ForeignKey(
                        name: "FK_OutputAccountClasses_Labels_CompanyId_LabelId",
                        columns: x => new { x.CompanyId, x.LabelId },
                        principalSchema: "inventory",
                        principalTable: "Labels",
                        principalColumns: new[] { "CompanyId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [inventory].[OutputAccountClasses])
                BEGIN
                    THROW 52736, 'Accounting classes given to production outputs would be lost; AddOutputAccountClasses is not rolled back (forward fix).', 1;
                END;
                """);

            migrationBuilder.DropTable(
                name: "OutputAccountClasses",
                schema: "inventory");
        }
    }
}
