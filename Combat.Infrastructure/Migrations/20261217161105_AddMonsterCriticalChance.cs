using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMonsterCriticalChance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MonsterDefinitionCriticalChance",
                table: "MonsterDefinitions",
                type: "integer",
                nullable: false,
                defaultValue: 10
            );

            migrationBuilder.AddColumn<int>(
                name: "CombatFighterCriticalChance",
                table: "CombatFighters",
                type: "integer",
                nullable: false,
                defaultValue: 10
            );

            // The seeder only fills an empty table: the definitions already stored that do not
            // keep the default get their own chance here.
            migrationBuilder.Sql(
                """
                UPDATE "MonsterDefinitions"
                SET "MonsterDefinitionCriticalChance" = 15
                WHERE "MonsterDefinitionId" IN (
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb202', -- Moss Wolf
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb208'  -- Crypt Sovereign
                );

                UPDATE "MonsterDefinitions"
                SET "MonsterDefinitionCriticalChance" = 5
                WHERE "MonsterDefinitionId" IN (
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb203', -- Skeleton Scout
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb204', -- Ash Ogre
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb205', -- Crypt Warden
                    '0d89a169-cfa8-4c0f-8e27-59e1cedbb207'  -- Magma Behemoth
                );
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MonsterDefinitionCriticalChance",
                table: "MonsterDefinitions"
            );

            migrationBuilder.DropColumn(
                name: "CombatFighterCriticalChance",
                table: "CombatFighters"
            );
        }
    }
}
