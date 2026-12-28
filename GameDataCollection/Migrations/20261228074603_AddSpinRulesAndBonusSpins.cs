using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDataCollection.Migrations
{
    /// <inheritdoc />
    public partial class AddSpinRulesAndBonusSpins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RulesText",
                table: "SpinSettings",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BonusSpins",
                table: "SpinPrizes",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "MaxCashout",
                table: "SpinPrizes",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MinCashout",
                table: "SpinPrizes",
                type: "decimal(18,2)",
                nullable: true);

            // A "Try Again" slice gives 1 free spin from now on
            migrationBuilder.Sql("UPDATE [SpinPrizes] SET [BonusSpins] = 1 WHERE [Label] LIKE N'%try again%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RulesText",
                table: "SpinSettings");

            migrationBuilder.DropColumn(
                name: "BonusSpins",
                table: "SpinPrizes");

            migrationBuilder.DropColumn(
                name: "MaxCashout",
                table: "SpinPrizes");

            migrationBuilder.DropColumn(
                name: "MinCashout",
                table: "SpinPrizes");
        }
    }
}
