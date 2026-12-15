using Microsoft.EntityFrameworkCore.Migrations;

namespace Combat.Infrastructure.Migrations;

public partial class AddFighterWeapon : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(
            "ActiveWeaponJson",
            "CombatFighters",
            type: "jsonb",
            nullable: true
        );

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("ActiveWeaponJson", "CombatFighters");
}
