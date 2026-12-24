using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PublishBestiary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- Version 1 was the historical placeholder on C05. No retrospective denominator.
                CREATE TABLE combat_bestiary (
                    version integer GENERATED ALWAYS AS IDENTITY (START WITH 2) PRIMARY KEY,
                    message_id uuid NOT NULL UNIQUE DEFAULT gen_random_uuid(),
                    valid_from timestamptz NOT NULL UNIQUE,
                    monsters jsonb NOT NULL,
                    published_at timestamptz
                );
                CREATE INDEX pending_bestiaries ON combat_bestiary(version) WHERE published_at IS NULL;

                CREATE FUNCTION capture_bestiary() RETURNS void LANGUAGE plpgsql AS $$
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
                        'accessible',"MonsterDefinitionClass" IN ('Ordinary','SubBoss','Boss'),
                        'eligibility',"MonsterDefinitionClass"
                    ) ORDER BY "MonsterDefinitionId"),'[]'::jsonb) INTO contents FROM "MonsterDefinitions";
                    IF contents IS DISTINCT FROM latest.monsters AND (contents <> '[]' OR latest.version IS NOT NULL) THEN
                        INSERT INTO combat_bestiary(valid_from,monsters)
                        VALUES (greatest(clock_timestamp(),latest.valid_from + interval '1 microsecond'),contents);
                    END IF;
                END $$;

                -- Defer until commit so a bulk import only exposes its final set.
                CREATE FUNCTION capture_bestiary_at_commit() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF current_setting('combat.captured_catalogue',true) IS DISTINCT FROM 'yes' THEN
                        PERFORM capture_bestiary();
                        PERFORM set_config('combat.captured_catalogue','yes',true);
                    END IF;
                    RETURN NULL;
                END $$;
                CREATE CONSTRAINT TRIGGER update_bestiary
                    AFTER INSERT OR DELETE OR UPDATE OF "MonsterDefinitionId","MonsterDefinitionClass"
                    ON "MonsterDefinitions" DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION capture_bestiary_at_commit();
                SELECT capture_bestiary();
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER update_bestiary ON "MonsterDefinitions";
                DROP FUNCTION capture_bestiary_at_commit();
                DROP FUNCTION capture_bestiary();
                DROP TABLE combat_bestiary;
                """
            );
        }
    }
}
