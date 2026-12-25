using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class BusinessVerificationForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ApprovedDetails",
                table: "ProfileEvidence",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Decision",
                table: "ProfileEvidence",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DraftDetails",
                table: "ProfileEvidence",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAtUtc",
                table: "ProfileEvidence",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubmittedDetails",
                table: "ProfileEvidence",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovedDetails",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "Decision",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "DraftDetails",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "SubmittedAtUtc",
                table: "ProfileEvidence");

            migrationBuilder.DropColumn(
                name: "SubmittedDetails",
                table: "ProfileEvidence");
        }
    }
}
