using Combat.Domain.Enums;
using Combat.Infrastructure.Persistence;
using Combat.Infrastructure.Persistence.Records;
using Google.Protobuf;
using Leaderboard.Contracts.Collection.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Progression.Combat.V1;
using Reward.Contracts.Events.V1;
using Result = Combat.Domain.Enums.CombatResult;

namespace Combat.Infrastructure.Messaging;

/// <summary>Rendezvous for two independently redelivered proofs, in either order.</summary>
public sealed class CombatProofInbox(CombatDbContext db, IOptions<RabbitMqOptions>? options = null)
{
    public const string AcceptanceRoute = "dungeon.combat-resolved.v1";
    public const string ConfirmationRoute = "rewards.combat-confirmed.v1";

    // False means malformed, conflicting or missing evidence. Transient exceptions
    // are intentionally propagated so the worker leaves the message unacknowledged.
    public async Task<bool> StoreAsync(
        string route,
        string? messageId,
        ReadOnlyMemory<byte> body,
        CancellationToken token
    )
    {
        var delivery = Decode(route, messageId, body);
        if (delivery is null)
            return false;
        Guid combatId = delivery.CombatId;
        await using var tx = await db.Database.BeginTransactionAsync(token);
        // Same lock as the instance repository. Simultaneous D04 and R18 arrivals
        // cannot each observe an empty inbox or emit two completions.
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({combatId.ToString()}, 0))",
            token
        );
        var combat = await db
            .CombatInstances.AsNoTracking()
            .Include(c => c.Fighters)
            .SingleOrDefaultAsync(c => c.CombatId == combatId, token);
        if (
            combat is null
            || !Ready(combat)
            || combat.RunId.ToString("D")
                != (delivery.Acceptance?.RunId ?? delivery.Confirmation?.RunId)
        )
            return false;

        // Reward never confirms a simulated victory. Acknowledge a matching D04
        // without opening an inbox row. No R18 can turn this fight into a score.
        if (combat.Result == Result.Victory && combat.Fighters.Any(f => f.IsFromMockedData))
            return delivery.Acceptance is { } simulated && Matches(combat, simulated);

        var row = await db.CombatProofs.SingleOrDefaultAsync(p => p.CombatId == combatId, token);
        if (row is null)
        {
            row = new CombatProofRecord { CombatId = combatId };
            db.CombatProofs.Add(row);
        }
        if (!AttachProof(combat, row, delivery))
            return false;

        IReadOnlyList<GameEventEnvelope> parts = [];
        if (
            row.Payload is null
            && row.DungeonAcceptanceId.HasValue
            && (combat.Result == Result.Defeat || row.RewardsConfirmationId.HasValue)
        )
        {
            var envelope = CombatCompletion.Create(combat, row);
            // A late confirmation must not move this fight into a later catalogue.
            envelope.CombatCompleted.BestiaryVersion = await Bestiary.VersionAtAsync(
                db,
                combat.StartedAt,
                token
            );
            row.MessageId = Guid.Parse(envelope.MessageId);
            row.Payload = envelope.ToByteArray();
            parts = CombatEvidence.Create(
                combat,
                envelope,
                Math.Clamp(
                    options?.Value.EvidenceBatchBytes ?? CombatEvidence.TargetBytes,
                    2048,
                    CombatEvidence.TargetBytes
                )
            );
            if (parts.Count > 0)
            {
                var batch = parts[^1];
                row.EvidenceMessageId = Guid.Parse(batch.MessageId);
                row.EvidencePayload = batch.ToByteArray();
            }
        }
        try
        {
            await db.SaveChangesAsync(token);
            for (int i = 0; i + 1 < parts.Count; i++)
            {
                var part = parts[i];
                await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO combat_evidence_parts(combat_id, part_number, message_id, payload)
                    VALUES ({combatId}, {i + 1}, {Guid.Parse(part.MessageId)}, {part.ToByteArray()})
                    """,
                    token
                );
            }
            await tx.CommitAsync(token);
        }
        catch (DbUpdateException e)
            when (e.InnerException
                    is PostgresException
                    {
                        SqlState: PostgresErrorCodes.UniqueViolation,
                        ConstraintName: "IX_CombatProofs_DungeonAcceptanceId"
                            or "IX_CombatProofs_RewardsConfirmationId"
                    }
            )
        {
            // A proof ID already committed for another combat is a permanent conflict.
            return false;
        }
        return true;
    }

    private sealed record Delivery(
        Guid MessageId,
        Guid CombatId,
        CombatResolved? Acceptance,
        CombatRewardsConfirmed? Confirmation
    );

    private static Delivery? Decode(string route, string? messageId, ReadOnlyMemory<byte> body)
    {
        if (!CanonicalId(messageId, out Guid id))
            return null;
        CombatResolved? acceptance = null;
        CombatRewardsConfirmed? reward = null;
        try
        {
            if (route == AcceptanceRoute)
                acceptance = CombatResolved.Parser.ParseFrom(body.Span);
            else if (route == ConfirmationRoute)
                reward = CombatRewardsConfirmed.Parser.ParseFrom(body.Span);
            else
                return null;
        }
        catch (InvalidProtocolBufferException)
        {
            return null;
        }
        if (
            messageId != (acceptance?.MessageId ?? reward?.RewardsConfirmationId)
            || !CanonicalId(acceptance?.CombatId ?? reward?.CombatId, out Guid combatId)
        )
            return null;

        return new Delivery(id, combatId, acceptance, reward);
    }

    private static bool AttachProof(
        CombatInstanceRecord combat,
        CombatProofRecord row,
        Delivery delivery
    )
    {
        var (id, _, acceptance, reward) = delivery;
        if (acceptance is not null)
        {
            if (
                !Matches(combat, acceptance)
                || (row.DungeonAcceptanceId.HasValue && row.DungeonAcceptanceId != id)
            )
                return false;
            row.DungeonAcceptanceId = id;
            // Dungeon is authoritative. A stale early R18 cannot prevent a later
            // correct confirmation from arriving for the accepted encounter.
            if (row.ConfirmedAcceptanceId != id)
            {
                row.ConfirmedAcceptanceId = null;
                row.RewardsConfirmationId = null;
            }
        }
        else
        {
            if (
                !Matches(combat, reward!)
                || !CanonicalId(reward!.DungeonAcceptanceId, out Guid confirmed)
                || (row.DungeonAcceptanceId.HasValue && row.DungeonAcceptanceId != confirmed)
                || (row.RewardsConfirmationId.HasValue && row.RewardsConfirmationId != id)
            )
                return false;
            row.RewardsConfirmationId = id;
            row.ConfirmedAcceptanceId = confirmed;
        }

        return true;
    }

    private static bool CanonicalId(string? value, out Guid id) =>
        Guid.TryParseExact(value, "D", out id) && id != Guid.Empty && id.ToString("D") == value;

    private static bool Ready(CombatInstanceRecord combat) =>
        combat.Status == CombatStatus.Completed
        && combat.EndedAt.HasValue
        && combat.EndedAt >= combat.StartedAt
        && combat.Result is Result.Victory or Result.Defeat
        && combat.RunId != Guid.Empty
        && combat.Fighters.Any(f => f.Type == FighterType.Hero)
        && combat.Fighters.Any(f => f.Type == FighterType.Monster)
        && combat.Fighters.All(f =>
            f.Type == FighterType.Hero
                ? f.OwnerPlayerId.HasValue && f.OwnerPlayerId != Guid.Empty
                : f.MonsterDefinitionId.HasValue
                    && f.MonsterDefinitionId != Guid.Empty
                    && f.MonsterClass.HasValue
                    && Enum.IsDefined(f.MonsterClass.Value)
                    && f.Level > 0
        );

    private static bool Matches(CombatInstanceRecord combat, CombatResolved result)
    {
        if (
            !result.HasWon
            || result.Won != (combat.Result == Result.Victory)
            || result.GameSessionId != combat.SessionId.ToString("D")
            || result.EncounterId != combat.EncounterId.ToString("D")
            || result.Floor != combat.Floor
            || result.ResolutionSeq == 0
            || result.TimeOrigin != "combat"
            || result.CombatEndedAt is null
            || !result.CombatEndedAt.Equals(result.OccurredAt)
            || (
                result.HasIsSimulated
                && result.IsSimulated != combat.Fighters.Any(f => f.IsFromMockedData)
            )
            || !MatchesDefeatedMonsters(combat, result)
        )
            return false;
        try
        {
            // C06 can carry 100 ns ticks. PostgreSQL truncates timestamps to microseconds.
            if (
                result.CombatEndedAt.ToDateTimeOffset().UtcTicks / 10
                    != combat.EndedAt!.Value.UtcTicks / 10
                || (
                    result.CombatStartedAt is not null
                    && result.CombatStartedAt.ToDateTimeOffset().UtcTicks / 10
                        != combat.StartedAt.UtcTicks / 10
                )
            )
                return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        var heroes = combat.Fighters.Where(f => f.Type == FighterType.Hero).ToList();
        return heroes.Count == result.Participants.Count
            && heroes.All(hero =>
                result.Participants.Any(actor =>
                    actor.HeroId == hero.ExternalId.ToString("D")
                    && actor.PlayerId == hero.OwnerPlayerId!.Value.ToString("D")
                    && actor.StateKnown
                    && (!actor.HasHpEnd || actor.HpEnd == hero.CurrentHp)
                    && (!actor.HasManaEnd || actor.ManaEnd == hero.CurrentMana)
                    && actor.KnockedOut == (hero.State == FighterState.KnockedOut)
                )
            );
    }

    private static bool MatchesDefeatedMonsters(CombatInstanceRecord combat, CombatResolved result)
    {
        if (!result.Won || !result.HasIsSimulated || result.IsSimulated)
            return result.DefeatedMonsters.Count == 0;
        if (result.DefeatedMonsters.Count == 0)
            return false;
        var defeated = combat
            .Fighters.Where(f =>
                f.Type == FighterType.Monster && f.State == FighterState.KnockedOut
            )
            .ToList();
        return defeated.Count == result.DefeatedMonsters.Count
            && defeated.All(f =>
                result.DefeatedMonsters.Any(m =>
                    m.ElementId == f.ExternalId.ToString("D")
                    && (
                        !m.HasMonsterDefinitionId
                        || m.MonsterDefinitionId == f.MonsterDefinitionId?.ToString("D")
                    )
                    && m.IsBoss == (f.MonsterClass == MonsterClass.Boss)
                    && m.IsMiniBoss == (f.MonsterClass == MonsterClass.SubBoss)
                    && (!m.IsFinalGuardian || m.IsBoss)
                )
            );
    }

    private static bool Matches(CombatInstanceRecord combat, CombatRewardsConfirmed reward)
    {
        if (combat.Result != Result.Victory || reward.Revision != 1 || reward.ConfirmedAt is null)
            return false;
        try
        {
            _ = reward.ConfirmedAt.ToDateTimeOffset();
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        bool standing = combat.Fighters.Any(f =>
            f.Type == FighterType.Hero && f.State != FighterState.KnockedOut
        );
        return reward.Status
            == (standing ? CombatRewardStatus.RollRecorded : CombatRewardStatus.NoBeneficiaries);
    }
}
