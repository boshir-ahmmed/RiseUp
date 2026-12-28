using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class FundingAgreements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ContractId",
                table: "FundingCases",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FundingAgreements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvestmentType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Round = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TotalPaisa = table.Column<long>(type: "bigint", nullable: false),
                    PaymentDue = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundingAgreements", x => x.Id);
                    table.CheckConstraint("CK_FundingAgreement_Total", "[TotalPaisa] BETWEEN 1 AND 99999999999");
                });

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_ContractId",
                table: "FundingCases",
                column: "ContractId");

            migrationBuilder.AddForeignKey(
                name: "FK_FundingCases_FundingAgreements_ContractId",
                table: "FundingCases",
                column: "ContractId",
                principalTable: "FundingAgreements",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_FundingCases_FundingAgreements_ContractId",
                table: "FundingCases");

            migrationBuilder.DropTable(
                name: "FundingAgreements");

            migrationBuilder.DropIndex(
                name: "IX_FundingCases_ContractId",
                table: "FundingCases");

            migrationBuilder.DropColumn(
                name: "ContractId",
                table: "FundingCases");
        }
    }
}
