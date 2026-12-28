using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class FundingSandbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FundingCases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestKey = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConnectionId = table.Column<int>(type: "int", nullable: false),
                    FounderId = table.Column<int>(type: "int", nullable: false),
                    SenderId = table.Column<int>(type: "int", nullable: false),
                    ReviewerId = table.Column<int>(type: "int", nullable: true),
                    Agreement = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Purpose = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Beneficiary = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    AgreedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountPaisa = table.Column<long>(type: "bigint", nullable: false),
                    PriorPaisa = table.Column<long>(type: "bigint", nullable: false),
                    Stage = table.Column<int>(type: "int", nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    OrderNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    MatchedReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SenderLists = table.Column<bool>(type: "bit", nullable: false),
                    SenderDiscloses = table.Column<bool>(type: "bit", nullable: false),
                    FounderLists = table.Column<bool>(type: "bit", nullable: false),
                    FounderDiscloses = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundingCases", x => x.Id);
                    table.CheckConstraint("CK_Funding_Amount", "[AmountPaisa] BETWEEN 1 AND 99999999999 AND [PriorPaisa] >= 0");
                    table.ForeignKey(
                        name: "FK_FundingCases_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FundingCases_UserAccounts_FounderId",
                        column: x => x.FounderId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FundingCases_UserAccounts_ReviewerId",
                        column: x => x.ReviewerId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_FundingCases_UserAccounts_SenderId",
                        column: x => x.SenderId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FundingEvents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FundingCaseId = table.Column<int>(type: "int", nullable: false),
                    ActorId = table.Column<int>(type: "int", nullable: true),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Reference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AmountPaisa = table.Column<long>(type: "bigint", nullable: true),
                    ValueDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundingEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FundingEvents_FundingCases_FundingCaseId",
                        column: x => x.FundingCaseId,
                        principalTable: "FundingCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FundingDocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FundingEventId = table.Column<int>(type: "int", nullable: false),
                    ProtectedPdf = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FundingDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FundingDocuments_FundingEvents_FundingEventId",
                        column: x => x.FundingEventId,
                        principalTable: "FundingEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_ConnectionId",
                table: "FundingCases",
                column: "ConnectionId",
                unique: true,
                filter: "[Active] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_FounderId",
                table: "FundingCases",
                column: "FounderId");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_MatchedReference",
                table: "FundingCases",
                column: "MatchedReference",
                unique: true,
                filter: "[MatchedReference] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_OrderNumber",
                table: "FundingCases",
                column: "OrderNumber",
                unique: true,
                filter: "[OrderNumber] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_ProviderReference",
                table: "FundingCases",
                column: "ProviderReference",
                unique: true,
                filter: "[ProviderReference] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_RequestKey",
                table: "FundingCases",
                column: "RequestKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_ReviewerId",
                table: "FundingCases",
                column: "ReviewerId");

            migrationBuilder.CreateIndex(
                name: "IX_FundingCases_SenderId",
                table: "FundingCases",
                column: "SenderId");

            migrationBuilder.CreateIndex(
                name: "IX_FundingDocuments_FundingEventId",
                table: "FundingDocuments",
                column: "FundingEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FundingEvents_Fingerprint",
                table: "FundingEvents",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_FundingEvents_FundingCaseId",
                table: "FundingEvents",
                column: "FundingCaseId");

            migrationBuilder.CreateIndex(
                name: "IX_FundingEvents_Reference",
                table: "FundingEvents",
                column: "Reference");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FundingDocuments");

            migrationBuilder.DropTable(
                name: "FundingEvents");

            migrationBuilder.DropTable(
                name: "FundingCases");
        }
    }
}
