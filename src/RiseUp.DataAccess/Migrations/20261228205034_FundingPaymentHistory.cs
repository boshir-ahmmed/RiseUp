using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class FundingPaymentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FundingPaymentAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FundingCaseId = table.Column<int>(type: "int", nullable: false),
                    OrderNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    AmountPaisa = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CheckedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundingPaymentAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FundingPaymentAttempts_FundingCases_FundingCaseId",
                        column: x => x.FundingCaseId,
                        principalTable: "FundingCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FundingPaymentAttempts_FundingCaseId",
                table: "FundingPaymentAttempts",
                column: "FundingCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_FundingPaymentAttempts_OrderNumber",
                table: "FundingPaymentAttempts",
                column: "OrderNumber",
                unique: true);

            migrationBuilder.Sql("""
            INSERT INTO FundingPaymentAttempts (FundingCaseId, OrderNumber, AmountPaisa, Status, ProviderReference, Version, CreatedAtUtc)
            SELECT f.Id, e.Note, f.AmountPaisa,
                CASE WHEN f.OrderNumber=e.Note AND f.Stage=2 THEN 0 WHEN f.OrderNumber=e.Note AND f.Stage=4 THEN 2 ELSE 1 END,
                CASE WHEN f.OrderNumber=e.Note THEN f.ProviderReference END, f.Version, e.CreatedAtUtc
            FROM FundingEvents e JOIN FundingCases f ON e.FundingCaseId=f.Id
            WHERE e.Action='Test checkout requested' AND e.Note LIKE 'RF-%'
                AND NOT EXISTS (SELECT 1 FROM FundingPaymentAttempts a WHERE a.OrderNumber=e.Note);
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FundingPaymentAttempts");
        }
    }
}
