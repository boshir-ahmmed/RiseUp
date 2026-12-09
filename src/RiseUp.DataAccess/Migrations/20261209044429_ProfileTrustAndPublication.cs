using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class ProfileTrustAndPublication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HideContactPhone",
                table: "UserAccounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "IdentityVerifiedUntilUtc",
                table: "TeamAccounts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCofounder",
                table: "TeamAccounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "ListingApprovedAtUtc",
                table: "TeamAccounts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "City",
                table: "Startups",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Country",
                table: "Startups",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "IsRaising",
                table: "Startups",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LegalStructure",
                table: "Startups",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ProductStage",
                table: "Startups",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PublicationStatus",
                table: "Startups",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateOnly>(
                name: "Period",
                table: "StartupMetrics",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AffiliationVerified",
                table: "InvestorProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AnyIndustry",
                table: "InvestorProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AnyStage",
                table: "InvestorProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "NoFeePledgeAcceptedAtUtc",
                table: "InvestorProfiles",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CompanyPublicationApprovedAtUtc",
                table: "InvestorClaims",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CompanyApprovedAmount",
                table: "InvestmentRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CompanyApprovedPublication",
                table: "InvestmentRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "InvestorApprovedAmount",
                table: "InvestmentRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "InvestorApprovedPublication",
                table: "InvestmentRevisions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "NdaAcceptances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    StartupId = table.Column<int>(type: "int", nullable: false),
                    InvestorId = table.Column<int>(type: "int", nullable: false),
                    AgreementVersion = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NdaAcceptances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NdaAcceptances_InvestorProfiles_InvestorId",
                        column: x => x.InvestorId,
                        principalTable: "InvestorProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_NdaAcceptances_Startups_StartupId",
                        column: x => x.StartupId,
                        principalTable: "Startups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProfileEvidence",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TeamAccountId = table.Column<int>(type: "int", nullable: true),
                    AccountId = table.Column<int>(type: "int", nullable: true),
                    StartupId = table.Column<int>(type: "int", nullable: true),
                    InvestorId = table.Column<int>(type: "int", nullable: true),
                    Label = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    ReferenceUrl = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    StorageKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    LegalStructure = table.Column<int>(type: "int", nullable: false),
                    Required = table.Column<bool>(type: "bit", nullable: false),
                    AwaitingReview = table.Column<bool>(type: "bit", nullable: false),
                    ApprovedStorageKey = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ApprovedReferenceUrl = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Approved = table.Column<bool>(type: "bit", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OpenedByAccountId = table.Column<int>(type: "int", nullable: true),
                    ReviewerAccountId = table.Column<int>(type: "int", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Version = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProfileEvidence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProfileEvidence_InvestorProfiles_InvestorId",
                        column: x => x.InvestorId,
                        principalTable: "InvestorProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfileEvidence_Startups_StartupId",
                        column: x => x.StartupId,
                        principalTable: "Startups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfileEvidence_TeamAccounts_TeamAccountId",
                        column: x => x.TeamAccountId,
                        principalTable: "TeamAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProfileEvidence_UserAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "UserAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_NdaAcceptances_InvestorId",
                table: "NdaAcceptances",
                column: "InvestorId");

            migrationBuilder.CreateIndex(
                name: "IX_NdaAcceptances_StartupId_InvestorId_AgreementVersion",
                table: "NdaAcceptances",
                columns: new[] { "StartupId", "InvestorId", "AgreementVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileEvidence_AccountId",
                table: "ProfileEvidence",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileEvidence_InvestorId",
                table: "ProfileEvidence",
                column: "InvestorId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileEvidence_StartupId",
                table: "ProfileEvidence",
                column: "StartupId");

            migrationBuilder.CreateIndex(
                name: "IX_ProfileEvidence_TeamAccountId",
                table: "ProfileEvidence",
                column: "TeamAccountId");
            migrationBuilder.Sql("""
                UPDATE Startups SET PublicationStatus = 1 WHERE VerificationStatus IN (1, 2);
                UPDATE t SET AuthorName = COALESCE(a.PublicName, N'Founder') FROM PostComments t JOIN UserAccounts a ON a.Id = t.AuthorAccountId WHERE a.PrimaryRole = 1;
                UPDATE t SET AuthorName = COALESCE(a.PublicName, N'Founder') FROM Messages t JOIN UserAccounts a ON a.Id = t.AuthorAccountId WHERE a.PrimaryRole = 1;
                UPDATE t SET AskerName = COALESCE(a.PublicName, N'Founder') FROM PitchQuestions t JOIN UserAccounts a ON a.Id = t.AskedByAccountId WHERE a.PrimaryRole = 1;
                UPDATE t SET ProposedByName = COALESCE(a.PublicName, N'Founder') FROM Meetings t JOIN UserAccounts a ON a.Id = t.ProposedByAccountId WHERE a.PrimaryRole = 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "NdaAcceptances");

            migrationBuilder.DropTable(
                name: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "HideContactPhone",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "IdentityVerifiedUntilUtc",
                table: "TeamAccounts");

            migrationBuilder.DropColumn(
                name: "IsCofounder",
                table: "TeamAccounts");

            migrationBuilder.DropColumn(
                name: "ListingApprovedAtUtc",
                table: "TeamAccounts");

            migrationBuilder.DropColumn(
                name: "City",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "Country",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "IsRaising",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "LegalStructure",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "ProductStage",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "PublicationStatus",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "Period",
                table: "StartupMetrics");

            migrationBuilder.DropColumn(
                name: "AffiliationVerified",
                table: "InvestorProfiles");

            migrationBuilder.DropColumn(
                name: "AnyIndustry",
                table: "InvestorProfiles");

            migrationBuilder.DropColumn(
                name: "AnyStage",
                table: "InvestorProfiles");

            migrationBuilder.DropColumn(
                name: "NoFeePledgeAcceptedAtUtc",
                table: "InvestorProfiles");

            migrationBuilder.DropColumn(
                name: "CompanyPublicationApprovedAtUtc",
                table: "InvestorClaims");

            migrationBuilder.DropColumn(
                name: "CompanyApprovedAmount",
                table: "InvestmentRevisions");

            migrationBuilder.DropColumn(
                name: "CompanyApprovedPublication",
                table: "InvestmentRevisions");

            migrationBuilder.DropColumn(
                name: "InvestorApprovedAmount",
                table: "InvestmentRevisions");

            migrationBuilder.DropColumn(
                name: "InvestorApprovedPublication",
                table: "InvestmentRevisions");
        }
    }
}
