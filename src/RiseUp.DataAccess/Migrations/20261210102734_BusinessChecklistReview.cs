using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class BusinessChecklistReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "BusinessChecklistConfirmedAtUtc",
                table: "Startups",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BusinessChecklistConfirmedByAccountId",
                table: "Startups",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BusinessChecklistFingerprint",
                table: "Startups",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAtUtc",
                table: "ProfileEvidence",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedLegalName",
                table: "ProfileEvidence",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DocumentType",
                table: "ProfileEvidence",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "RegistrySource",
                table: "ProfileEvidence",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewedAtUtc",
                table: "ProfileEvidence",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProfileEvidence_StartupId_LegalStructure_DocumentType",
                table: "ProfileEvidence",
                columns: new[] { "StartupId", "LegalStructure", "DocumentType" },
                unique: true,
                filter: "[StartupId] IS NOT NULL AND [DocumentType] <> 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ProfileEvidence_StartupId_LegalStructure_DocumentType",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "BusinessChecklistConfirmedAtUtc",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "BusinessChecklistConfirmedByAccountId",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "BusinessChecklistFingerprint",
                table: "Startups");

            migrationBuilder.DropColumn(
                name: "ApprovedAtUtc",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "ApprovedLegalName",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "DocumentType",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "RegistrySource",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "ReviewedAtUtc",
                table: "ProfileEvidence");

        }
    }
}
