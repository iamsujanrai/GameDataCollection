using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDataCollection.Migrations
{
    /// <inheritdoc />
    public partial class AddSpinGiven : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "GivenAt",
                table: "SpinHistories",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GivenByAdminId",
                table: "SpinHistories",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsGiven",
                table: "SpinHistories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Spins from before this change were already handled, so they count as given.
            // New spins start as "not given".
            migrationBuilder.Sql("UPDATE [SpinHistories] SET [IsGiven] = 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GivenAt",
                table: "SpinHistories");

            migrationBuilder.DropColumn(
                name: "GivenByAdminId",
                table: "SpinHistories");

            migrationBuilder.DropColumn(
                name: "IsGiven",
                table: "SpinHistories");
        }
    }
}
