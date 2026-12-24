using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CombatResolutionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "EvidenceMessageId",
                table: "CombatProofs",
                type: "uuid",
                nullable: true
            );

            migrationBuilder.AddColumn<byte[]>(
                name: "EvidencePayload",
                table: "CombatProofs",
                type: "bytea",
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EvidencePublishedAt",
                table: "CombatProofs",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "HistoryJson",
                table: "CombatInstances",
                type: "jsonb",
                nullable: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_EvidenceMessageId",
                table: "CombatProofs",
                column: "EvidenceMessageId",
                unique: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_CombatProofs_EvidencePublishedAt_CombatId",
                table: "CombatProofs",
                columns: new[] { "EvidencePublishedAt", "CombatId" },
                filter: "\"EvidencePayload\" IS NOT NULL AND \"EvidencePublishedAt\" IS NULL"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CombatProofs_EvidenceMessageId",
                table: "CombatProofs"
            );

            migrationBuilder.DropIndex(
                name: "IX_CombatProofs_EvidencePublishedAt_CombatId",
                table: "CombatProofs"
            );

            migrationBuilder.DropColumn(name: "EvidenceMessageId", table: "CombatProofs");

            migrationBuilder.DropColumn(name: "EvidencePayload", table: "CombatProofs");

            migrationBuilder.DropColumn(name: "EvidencePublishedAt", table: "CombatProofs");

            migrationBuilder.DropColumn(name: "HistoryJson", table: "CombatInstances");
        }
    }
}
