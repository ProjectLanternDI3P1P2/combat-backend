using Combat.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Combat.Infrastructure.Migrations;

[DbContext(typeof(CombatDbContext))]
[Migration("20261224161000_CombatReliability")]
public sealed class CombatReliability : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            -- The final envelope (including C10) remains in CombatProofs. Earlier parts
            -- commit with it, but each has an independent publisher acknowledgement.
            CREATE TABLE combat_evidence_parts (
                combat_id uuid NOT NULL REFERENCES "CombatProofs"("CombatId") ON DELETE CASCADE,
                part_number int NOT NULL CHECK(part_number>0),
                message_id uuid NOT NULL UNIQUE,
                payload bytea NOT NULL,
                published_at timestamptz,
                PRIMARY KEY(combat_id,part_number)
            );
            CREATE INDEX combat_pending_parts ON combat_evidence_parts(combat_id,part_number)
                WHERE published_at IS NULL;

            -- Role overrides only. An empty table uses Dungeon's current generation rules.
            CREATE TABLE combat_generated_roles (
                role text PRIMARY KEY CHECK(role IN ('Ordinary','Boss','SubBoss')),
                enabled boolean NOT NULL
            );
            CREATE CONSTRAINT TRIGGER update_generated_roles
                AFTER INSERT OR UPDATE OR DELETE ON combat_generated_roles
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION capture_bestiary_at_commit();
            """
        );
        migrationBuilder.Sql(
            Capture(
                """
                coalesce(
                    (SELECT enabled FROM combat_generated_roles WHERE role = "MonsterDefinitionClass"),
                    "MonsterDefinitionClass" IN ('Ordinary','Boss')
                )
                """
            )
        );
    }

    private static string Capture(string accessible) => $$"""
        CREATE OR REPLACE FUNCTION capture_bestiary() RETURNS void LANGUAGE plpgsql AS $$
        DECLARE
            contents jsonb;
            latest combat_bestiary%ROWTYPE;
        BEGIN
            PERFORM pg_advisory_xact_lock(7813421);
            SELECT * INTO latest FROM combat_bestiary ORDER BY version DESC LIMIT 1;
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                'monster_type_id',"MonsterDefinitionId",
                'rank',CASE "MonsterDefinitionClass"
                    WHEN 'Ordinary' THEN 'normal' WHEN 'SubBoss' THEN 'mini_boss'
                    WHEN 'Boss' THEN 'boss' ELSE 'unknown' END,
                'accessible',{{accessible}},
                'eligibility',"MonsterDefinitionClass"
            ) ORDER BY "MonsterDefinitionId"),'[]'::jsonb) INTO contents FROM "MonsterDefinitions";
            IF contents IS DISTINCT FROM latest.monsters AND (contents <> '[]' OR latest.version IS NOT NULL) THEN
                INSERT INTO combat_bestiary(valid_from,monsters)
                VALUES (greatest(clock_timestamp(),latest.valid_from + interval '1 microsecond'),contents);
            END IF;
        END $$;
        SELECT capture_bestiary();
        """;

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            DO $$
            BEGIN
                IF EXISTS (SELECT FROM combat_evidence_parts WHERE published_at IS NULL) THEN
                    RAISE EXCEPTION 'Drain the pending combat evidence before rolling back.';
                END IF;
            END $$;
            DROP TABLE combat_evidence_parts;
            DROP TABLE combat_generated_roles;
            """
        );
        migrationBuilder.Sql(
            Capture("\"MonsterDefinitionClass\" IN ('Ordinary','SubBoss','Boss')")
        );
    }
}
