using Microsoft.EntityFrameworkCore.Migrations;

namespace Combat.Infrastructure.Migrations;

/// <summary>Step of the end-of-combat saga that hands out the loot of a won combat.</summary>
public partial class AddCombatLootSaga : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        // Combats finished before the saga have no loot to hand out.
        migrationBuilder.AddColumn<string>(
            "CombatLootStatus",
            "CombatInstances",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "None"
        );

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("CombatLootStatus", "CombatInstances");
}
