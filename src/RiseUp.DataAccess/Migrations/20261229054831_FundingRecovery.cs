using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class FundingRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PartialRefundPaisa",
                table: "FundingCases",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconciliationDueUtc",
                table: "FundingCases",
                type: "datetime2",
                nullable: true);

            // Closed = 14, attempt under review = 3. Keep the evidence events intact.
            migrationBuilder.Sql("""
                UPDATE [FundingCases] SET [MatchedReference] = NULL WHERE [Stage] = 14 AND [MatchedReference] IS NOT NULL;
                UPDATE f SET [ReconciliationDueUtc] = DATEADD(day, 3, COALESCE(f.[UpdatedAtUtc], f.[CreatedAtUtc]))
                FROM [FundingCases] f WHERE f.[ReviewerId] IS NOT NULL AND EXISTS
                    (SELECT 1 FROM [FundingPaymentAttempts] a WHERE a.[FundingCaseId] = f.[Id] AND a.[Status] = 3);
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Funding_PartialRefund",
                table: "FundingCases",
                sql: "[PartialRefundPaisa] >= 0 AND [PartialRefundPaisa] < [AmountPaisa]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Funding_PartialRefund",
                table: "FundingCases");

            migrationBuilder.DropColumn(
                name: "PartialRefundPaisa",
                table: "FundingCases");

            migrationBuilder.DropColumn(
                name: "ReconciliationDueUtc",
                table: "FundingCases");
        }
    }
}
