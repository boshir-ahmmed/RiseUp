using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class ConfirmedInvestments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InvestmentRevisions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectionId = table.Column<int>(type: "int", nullable: false),
                    PreviousRevisionId = table.Column<int>(type: "int", nullable: false),
                    AmountPaisa = table.Column<long>(type: "bigint", nullable: false),
                    AsOf = table.Column<DateOnly>(type: "date", nullable: false),
                    ProposedByAccountId = table.Column<int>(type: "int", nullable: false),
                    DecidedByAccountId = table.Column<int>(type: "int", nullable: true),
                    Decision = table.Column<int>(type: "int", nullable: false),
                    EvidenceOpenedByAccountId = table.Column<int>(type: "int", nullable: true),
                    EvidenceKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvestmentRevisions", x => x.Id);
                    table.CheckConstraint("CK_Investment_Positive", "[AmountPaisa] > 0");
                    table.ForeignKey(
                        name: "FK_InvestmentRevisions_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvestmentRevisions_UserAccounts_DecidedByAccountId",
                        column: x => x.DecidedByAccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InvestmentRevisions_UserAccounts_ProposedByAccountId",
                        column: x => x.ProposedByAccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvestmentRevisions_ConnectionId",
                table: "InvestmentRevisions",
                column: "ConnectionId",
                unique: true,
                filter: "[Decision] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_InvestmentRevisions_ConnectionId_PreviousRevisionId",
                table: "InvestmentRevisions",
                columns: new[] { "ConnectionId", "PreviousRevisionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InvestmentRevisions_DecidedByAccountId",
                table: "InvestmentRevisions",
                column: "DecidedByAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_InvestmentRevisions_ProposedByAccountId",
                table: "InvestmentRevisions",
                column: "ProposedByAccountId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InvestmentRevisions");
        }
    }
}
