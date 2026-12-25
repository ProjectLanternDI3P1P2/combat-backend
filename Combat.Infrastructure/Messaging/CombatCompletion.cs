using Combat.Domain.Enums;
using Combat.Infrastructure.Persistence.Records;
using Google.Protobuf.WellKnownTypes;
using Leaderboard.Contracts.Collection.V1;
using Result = Combat.Domain.Enums.CombatResult;

namespace Combat.Infrastructure.Messaging;

/// <summary>Builds the only scoring event from the frozen candidate and accepted proofs.</summary>
public static class CombatCompletion
{
    public const string EventType = "combat.combat-completed";

    public static GameEventEnvelope Create(CombatInstanceRecord combat, CombatProofRecord proof)
    {
        bool won = combat.Result == Result.Victory;
        if (
            combat.Result is not (Result.Victory or Result.Defeat)
            || combat.EndedAt is null
            || combat.EndedAt < combat.StartedAt
            || proof.CombatId != combat.CombatId
            || proof.DungeonAcceptanceId is not Guid acceptance
            || (
                won
                && (
                    proof.RewardsConfirmationId is null || proof.ConfirmedAcceptanceId != acceptance
                )
            )
        )
            throw new InvalidOperationException("The terminal result lacks matching proofs.");

        var result = new Leaderboard.Contracts.Collection.V1.CombatResult
        {
            CombatId = combat.CombatId.ToString("D"),
            DungeonId = combat.RunId.ToString("D"),
            GameSessionId = combat.SessionId.ToString("D"),
            Outcome = won ? CombatOutcome.Won : CombatOutcome.Lost,
            StartedAt = Timestamp.FromDateTimeOffset(combat.StartedAt),
            EndedAt = Timestamp.FromDateTimeOffset(combat.EndedAt.Value),
            TurnCount = checked((uint)combat.Turn),
        };
        var completed = new CombatCompleted
        {
            Result = result,
            EncounterId = combat.EncounterId.ToString("D"),
            DungeonAcceptanceId = acceptance.ToString("D"),
            BestiaryVersion = 1,
            IsSimulated = combat.Fighters.Any(f => f.IsFromMockedData),
        };
        if (won)
            completed.RewardsConfirmationId = proof.RewardsConfirmationId!.Value.ToString("D");

        AppendFighters(combat, completed);
        return new GameEventEnvelope
        {
            EnvelopeVersion = 1,
            EventVersion = 1,
            MessageId = Guid.NewGuid().ToString("D"),
            TransactionId = result.CombatId,
            ProducerSquad = ProducerSquad.Combat,
            EventType = EventType,
            OccurredAt = result.EndedAt,
            CorrelationId = result.GameSessionId,
            CausationId = won ? completed.RewardsConfirmationId : completed.DungeonAcceptanceId,
            CombatCompleted = completed,
        };
    }

    private static void AppendFighters(CombatInstanceRecord combat, CombatCompleted completed)
    {
        var result = completed.Result;
        bool won = result.Outcome == CombatOutcome.Won;
        // A spectator ID grants read access only and never enters Fighters.
        foreach (var fighter in combat.Fighters.OrderBy(f => f.Order))
        {
            bool ko = fighter.State == FighterState.KnockedOut;
            if (fighter.Type == FighterType.Hero)
            {
                string hero = fighter.ExternalId.ToString("D");
                result.Participants.Add(
                    new Actor
                    {
                        PlayerId = fighter.OwnerPlayerId!.Value.ToString("D"),
                        HeroId = hero,
                    }
                );
                completed.Heroes.Add(
                    new HeroCombatResult
                    {
                        HeroId = hero,
                        KnockedOut = ko,
                        HpEnd = checked((uint)fighter.CurrentHp),
                        HpMaxEnd = checked((uint)fighter.MaxHp),
                        ManaEnd = checked((uint)fighter.CurrentMana),
                        Eligible = won && !ko,
                        Reason = (ko, won) switch
                        {
                            (true, _) => "knocked_out",
                            (false, true) => "standing",
                            _ => "lost",
                        },
                    }
                );
            }
            else
            {
                result.MonsterResults.Add(
                    new MonsterResult
                    {
                        Monster = new MonsterSnapshot
                        {
                            MonsterInstanceId = fighter.FighterId.ToString("D"),
                            MonsterTypeId = fighter.MonsterDefinitionId!.Value.ToString("D"),
                            Level = checked((uint)fighter.Level),
                            Rank = fighter.MonsterClass switch
                            {
                                MonsterClass.Ordinary => MonsterRank.Normal,
                                MonsterClass.SubBoss => MonsterRank.MiniBoss,
                                MonsterClass.Boss => MonsterRank.Boss,
                                _ => throw new InvalidOperationException(
                                    "Missing frozen monster class."
                                ),
                            },
                            ElementId = fighter.ExternalId.ToString("D"),
                        },
                        Outcome = ko ? MonsterOutcome.Defeated : MonsterOutcome.Survived,
                    }
                );
            }
        }
    }
}
