using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddFighterBaseStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CombatFighterBaseAttack",
                table: "CombatFighters",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<int>(
                name: "CombatFighterBaseDefense",
                table: "CombatFighters",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<int>(
                name: "CombatFighterBaseSpeed",
                table: "CombatFighters",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<string>(
                name: "CombatFighterStatModifiers",
                table: "CombatFighters",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]"
            );

            // The combats already running had no modifier: their base stats are the initial ones.
            migrationBuilder.Sql(
                """
                UPDATE "CombatFighters"
                SET "CombatFighterBaseAttack" = "CombatFighterInitialAttack",
                    "CombatFighterBaseDefense" = "CombatFighterInitialDefense",
                    "CombatFighterBaseSpeed" = "CombatFighterInitialSpeed";
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CombatFighterBaseAttack", table: "CombatFighters");

            migrationBuilder.DropColumn(name: "CombatFighterBaseDefense", table: "CombatFighters");

            migrationBuilder.DropColumn(name: "CombatFighterBaseSpeed", table: "CombatFighters");

            migrationBuilder.DropColumn(
                name: "CombatFighterStatModifiers",
                table: "CombatFighters"
            );
        }
    }
}
