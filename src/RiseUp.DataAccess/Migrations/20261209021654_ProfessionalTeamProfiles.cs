using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiseUp.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class ProfessionalTeamProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PendingPhone",
                table: "UserAccounts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneChallenge",
                table: "UserAccounts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PhoneRequestedAtUtc",
                table: "UserAccounts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VerifiedPhone",
                table: "UserAccounts",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfessionalJson",
                table: "MemberProfiles",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReviewedPortraitId",
                table: "MemberProfiles",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PendingPhone",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "PhoneChallenge",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "PhoneRequestedAtUtc",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "VerifiedPhone",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "ProfessionalJson",
                table: "MemberProfiles");

            migrationBuilder.DropColumn(
                name: "ReviewedPortraitId",
                table: "MemberProfiles");
        }
    }
}
