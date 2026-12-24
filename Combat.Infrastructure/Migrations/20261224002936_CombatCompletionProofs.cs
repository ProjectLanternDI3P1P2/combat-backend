using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CombatCompletionProofs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MonsterClass",
                table: "CombatFighters",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<Guid>(
                name: "MonsterDefinitionId",
                table: "CombatFighters",
                type: "uuid",
                nullable: true
            );

            migrationBuilder.CreateTable(
                name: "CombatProofs",
                columns: table => new
                {
                    CombatId = table.Column<Guid>(type: "uuid", nullable: false),
                    DungeonAcceptanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    RewardsConfirmationId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedAcceptanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    MessageId = table.Column<Guid>(type: "uuid", nullable: true),
                    Payload = table.Column<byte[]>(type: "bytea", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CombatProofs", x => x.CombatId);
                    table.ForeignKey(
                        name: "FK_CombatProofs_CombatInstances_CombatId",
                        column: x => x.CombatId,
                        principalTable: "CombatInstances",
                        principalColumn: "CombatId",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_CombatId",
                table: "CombatProofs",
                column: "CombatId",
                filter: "\"Payload\" IS NOT NULL AND \"PublishedAt\" IS NULL"
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_DungeonAcceptanceId",
                table: "CombatProofs",
                column: "DungeonAcceptanceId",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_MessageId",
                table: "CombatProofs",
                column: "MessageId",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_RewardsConfirmationId",
                table: "CombatProofs",
                column: "RewardsConfirmationId",
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CombatProofs");

            migrationBuilder.DropColumn(name: "MonsterClass", table: "CombatFighters");

            migrationBuilder.DropColumn(name: "MonsterDefinitionId", table: "CombatFighters");
        }
    }
}
