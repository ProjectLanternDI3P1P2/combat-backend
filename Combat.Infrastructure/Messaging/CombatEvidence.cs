using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Persistence.Records;
using Google.Protobuf;
using Leaderboard.Contracts.Collection.V1;
using FighterSnapshot = Leaderboard.Contracts.Collection.V1.FighterSnapshot;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;

namespace Combat.Infrastructure.Messaging;

/// <summary>One revision of the server's ordered history, sealed with C05.</summary>
public sealed class CombatEvidence
{
    public const string EventType = "combat.evidence-batch";
    public const int TargetBytes = 256 * 1024;
    private readonly CombatInstanceRecord combat;
    private readonly CombatHistory history;
    private readonly Dictionary<Guid, CombatFighterRecord> fighters;
    private readonly string runId;
    private readonly string combatId;
    private uint skills,
        uses,
        turns;

    private CombatEvidence(CombatInstanceRecord combat, CombatHistory history)
    {
        this.combat = combat;
        this.history = history;
        fighters = combat.Fighters.ToDictionary(f => f.FighterId);
        runId = combat.RunId.ToString("D");
        combatId = combat.CombatId.ToString("D");
    }

    public static IReadOnlyList<GameEventEnvelope> Create(
        CombatInstanceRecord combat,
        GameEventEnvelope completion,
        int targetBytes = TargetBytes
    )
    {
        if (combat.HistoryJson is null)
            return [];
        var history = JsonSerializer.Deserialize<CombatHistory>(
            combat.HistoryJson,
            JsonSerializerOptions.Web
        )!;
        var evidence = new CombatEvidence(combat, history);
        var anchor = completion.CombatCompleted.Result.Participants[0];
        GameEventEnvelope Envelope() =>
            new()
            {
                EnvelopeVersion = 1,
                EventVersion = 1,
                EventType = EventType,
                MessageId = Guid.NewGuid().ToString("D"),
                ProducerSquad = ProducerSquad.Combat,
                TransactionId = completion.TransactionId,
                CorrelationId = completion.CorrelationId,
                CausationId = completion.MessageId,
                OccurredAt = completion.OccurredAt,
                TypedEvidence = new TypedEvidenceBatch
                {
                    CombatId = evidence.combatId,
                    RunId = evidence.runId,
                    HeroId = anchor.HeroId,
                    PlayerId = anchor.PlayerId,
                },
            };

        // Include space for the outer length prefix. Never split one logical record.
        var envelope = Envelope();
        var parts = new List<GameEventEnvelope> { envelope };
        int header = envelope.CalculateSize() + 4;
        int size = header;
        foreach (var record in evidence.Build())
        {
            int length = record.CalculateSize();
            int bytes = 1 + CodedOutputStream.ComputeLengthSize(length) + length;
            if (size + bytes > targetBytes && envelope.TypedEvidence.Records.Count > 0)
            {
                envelope = Envelope();
                parts.Add(envelope);
                size = header;
            }
            envelope.TypedEvidence.Records.Add(record);
            size += bytes;
        }
        return parts;
    }

    private IEnumerable<EvidenceRecord> Build()
    {
        var key = history.RoomKey
            ?? FormattableString.Invariant($"f{combat.Floor}/r{combat.RoomId}");
        var start = new C01Record
        {
            RunId = runId,
            CombatId = combatId,
            StreamSeq = 1,
            OccurredAt = At(combat.StartedAt),
            GameSessionId = combat.SessionId.ToString(),
            EncounterId = combat.EncounterId.ToString(),
            RoomId = StableId($"{runId}:{key}"),
            RoomKey = key,
            FloorNumber = (uint)combat.Floor,
            EncounterType = Code(combat.EncounterType),
            IsSimulated = combat.Fighters.Any(f => f.IsFromMockedData),
            Fighters = { combat.Fighters.OrderBy(f => f.Order).Select(Fighter) },
        };
        if (history.RulesetVersion is uint version)
            start.RulesetVersion = version;
        yield return new EvidenceRecord { C01 = start };

        var targets = history
            .Effects.Where(e => !e.SourceEffectSeq.HasValue)
            .ToLookup(e => e.ActionSeq);
        for (int i = 0; i < history.Actions.Count; i++)
            foreach (var row in Action(history.Actions[i], (uint)i + 1, targets[i + 1]))
                yield return row;
        for (int i = 0; i < history.Effects.Count; i++)
            yield return new EvidenceRecord { C08 = Effect(history.Effects[i], (uint)i + 1) };
        yield return new EvidenceRecord { C10 = Close() };
    }

    private static FighterSnapshot Fighter(CombatFighterRecord fighter)
    {
        var snapshot = new FighterSnapshot
        {
            FighterId = fighter.FighterId.ToString(),
            EntityId = fighter.ExternalId.ToString(),
            Kind = Code(fighter.Type),
            Level = (uint)fighter.Level,
            HpStart = (uint)fighter.InitialCurrentHp,
            HpMax = (uint)fighter.InitialMaxHp,
            ManaStart = (uint)fighter.InitialCurrentMana,
            ManaMax = (uint)fighter.InitialMaxMana,
        };
        if (fighter.Type == FighterType.Hero)
        {
            snapshot.HeroId = snapshot.EntityId;
            snapshot.PlayerId = fighter.OwnerPlayerId!.Value.ToString();
        }
        else
        {
            snapshot.MonsterInstanceId = snapshot.FighterId;
            snapshot.ElementId = snapshot.EntityId;
            snapshot.MonsterTypeId = fighter.MonsterDefinitionId!.Value.ToString();
            snapshot.Rank = fighter.MonsterClass switch
            {
                MonsterClass.Boss => "boss",
                MonsterClass.SubBoss => "mini_boss",
                MonsterClass.Ordinary => "normal",
                _ => throw new InvalidOperationException("Missing frozen monster class."),
            };
        }
        return snapshot;
    }

    private IEnumerable<EvidenceRecord> Action(
        ResolvedAction action,
        uint seq,
        IEnumerable<ResolvedEffect> targets
    )
    {
        var actor = fighters[action.ActorId];
        bool hero = actor.Type == FighterType.Hero;
        int mana = action.Skill?.ManaCost ?? 0;
        var command = new C07Record
        {
            RunId = runId,
            CombatId = combatId,
            StreamSeq = seq,
            OccurredAt = At(action.EndedAt),
            ActionSeq = seq,
            CommandId = action.CommandId.ToString(),
            ActionId = action.CommandId.ToString(),
            ActorFighterId = action.ActorId.ToString(),
            TurnSeq = (uint)action.Turn,
            Kind = Kind(action.Kind),
            Origin =
                !hero ? "monster"
                : action.Automatic ? "timeout"
                : "human",
            Applied = true,
            ManaSpent = (uint)mana,
            ManaBefore = (uint)action.ManaBefore,
            ManaAfter = (uint)(action.ManaBefore - mana),
        };
        if (hero)
        {
            command.HeroId = actor.ExternalId.ToString();
            command.PlayerId = actor.OwnerPlayerId!.Value.ToString();
        }
        if (action.Skill is not null)
            command.SkillId = StableId($"skill:{action.Skill.Code}");
        if (action.Item is not null)
            command.UseId = command.CommandId;
        yield return new EvidenceRecord { C07 = command };
        if (hero)
        {
            var turn = new C09Record
            {
                RunId = runId,
                CombatId = combatId,
                HeroId = command.HeroId,
                PlayerId = command.PlayerId,
                StreamSeq = ++turns,
                OccurredAt = command.OccurredAt,
                ActionSeq = seq,
                TurnSeq = command.TurnSeq,
                ActorFighterId = command.ActorFighterId,
                CommandId = command.CommandId,
                StartedAt = At(action.StartedAt),
                EndedAt = command.OccurredAt,
                Resolution =
                    action.Automatic ? "timeout"
                    : action.Kind == FightActionType.Pass ? "pass"
                    : "action",
            };
            if (action.ReceivedAt.HasValue)
                turn.CommandReceivedAt = At(action.ReceivedAt.Value);
            yield return new EvidenceRecord { C09 = turn };
        }
        if (action.Skill is { } skill)
        {
            var cast = new C02Record
            {
                RunId = runId,
                CombatId = combatId,
                HeroId = command.HeroId,
                PlayerId = command.PlayerId,
                StreamSeq = ++skills,
                OccurredAt = command.OccurredAt,
                ActionSeq = seq,
                TurnSeq = command.TurnSeq,
                ActorFighterId = command.ActorFighterId,
                CommandId = command.CommandId,
                SkillId = command.SkillId,
                SkillCode = skill.Code,
                SkillVersion = StableId(
                    FormattableString.Invariant(
                        $"skill:{skill.Code}:{skill.Target}:{skill.Power}:{skill.ManaCost}"
                    )
                ),
                TargetMode = Code(skill.Target),
                Category = skill.Target switch
                {
                    AbilityTarget.Self => "defend",
                    AbilityTarget.SingleAlly => "heal",
                    _ => "damage",
                },
                Power = skill.Power,
                ManaSpent = command.ManaSpent,
                Targets =
                {
                    targets.Select(e => new ActionTarget
                    {
                        TargetFighterId = e.TargetId.ToString(),
                        Resolution = Resolution(e),
                    }),
                },
            };
            yield return new EvidenceRecord { C02 = cast };
        }
        if (action.Item is { } item)
        {
            var use = new C04Record
            {
                RunId = runId,
                CombatId = combatId,
                HeroId = command.HeroId,
                PlayerId = command.PlayerId,
                StreamSeq = ++uses,
                OccurredAt = command.OccurredAt,
                ActionSeq = seq,
                TurnSeq = command.TurnSeq,
                ActorFighterId = command.ActorFighterId,
                TargetFighterId = command.ActorFighterId,
                CommandId = command.CommandId,
                ActionId = command.CommandId,
                UseId = command.CommandId,
                RunItemId = item.ItemId.ToString(),
                Quantity = 1,
            };
            if (item.DefinitionId.HasValue)
                use.ItemDefinitionId = item.DefinitionId.Value.ToString();
            if (action.DebitAppliedAt.HasValue)
                use.AppliedAt = At(action.DebitAppliedAt.Value);
            if (action.ConfirmedAt.HasValue)
                use.ConfirmedAt = At(action.ConfirmedAt.Value);
            yield return new EvidenceRecord { C04 = use };
        }
    }

    private C08Record Effect(ResolvedEffect effect, uint seq)
    {
        var action = history.Actions[effect.ActionSeq - 1];
        var result = effect.Outcome;
        var actor = fighters[result.PowerOwnerId ?? action.ActorId];
        var target = fighters[effect.TargetId];
        var row = new C08Record
        {
            RunId = runId,
            CombatId = combatId,
            StreamSeq = seq,
            OccurredAt = At(effect.At),
            EffectSeq = seq,
            ActionSeq = (uint)effect.ActionSeq,
            TurnSeq = (uint)effect.Turn,
            SourceFighterId = actor.FighterId.ToString(),
            TargetFighterId = effect.TargetId.ToString(),
            SourceKind =
                result.PowerOwnerId.HasValue ? "equipment"
                : effect.SourceEffectSeq.HasValue ? "periodic"
                : Kind(action.Kind),
            Kind = result.Kind,
            EffectCode = result.Code,
            Resolution = Resolution(effect),
            Amount = (uint)result.Amount,
            HpBefore = (uint)effect.Before.Hp,
            HpAfter = (uint)effect.After.Hp,
            HpMax = (uint)target.MaxHp,
            ManaBefore = (uint)effect.Before.Mana,
            ManaAfter = (uint)effect.After.Mana,
            ManaMax = (uint)target.MaxMana,
            Critical = result.Critical,
            CritEligible =
                result.Kind == "damage" && !result.Dodged && !result.PowerOwnerId.HasValue,
            DodgeEligible = result.Kind == "damage" && !result.PowerOwnerId.HasValue,
            Defending = effect.Before.Defending,
            CausedKo = effect.Before.Hp > 0 && effect.After.Hp == 0,
        };
        if (actor.Type == FighterType.Hero)
        {
            row.HeroId = actor.ExternalId.ToString();
            row.PlayerId = actor.OwnerPlayerId!.Value.ToString();
        }
        if (target.Type == FighterType.Hero)
            row.TargetHeroId = target.ExternalId.ToString();
        if (effect.SourceEffectSeq is int source)
            row.SourceEffectSeq = (uint)source;
        if (result.RawAmount is int raw)
            row.RawAmount = (uint)raw;
        if (result.AfterDefense is int defense)
            row.AfterDefense = (uint)defense;
        if (result.BeforeGuard is int guard)
            row.BeforeGuard = (uint)guard;
        if (result.HealPotential is int potential)
            row.HealPotential = (uint)potential;
        return row;
    }

    private C10Record Close()
    {
        var (expected, verified) = CombatEffectAudit.Verify(combat, history);
        uint actions = (uint)history.Actions.Count;
        uint effects = (uint)history.Effects.Count;
        return new C10Record
        {
            RunId = runId,
            CombatId = combatId,
            StreamSeq = 1,
            OccurredAt = At(combat.EndedAt!.Value),
            Revision = 1,
            FighterCount = (uint)fighters.Count,
            Complete =
                actions == combat.Turn
                && actions > 0
                && verified
                && history.RulesetVersion.HasValue,
            EffectsVerified = verified,
            ExpectedEffectCount = (uint)expected,
            StartCount = 1,
            FirstStartSeq = 1,
            LastStartSeq = 1,
            ActionCount = actions,
            FirstActionSeq = First(actions),
            LastActionSeq = actions,
            SkillCount = skills,
            FirstSkillSeq = First(skills),
            LastSkillSeq = skills,
            ItemUseCount = uses,
            FirstItemUseSeq = First(uses),
            LastItemUseSeq = uses,
            EffectCount = effects,
            FirstEffectSeq = First(effects),
            LastEffectSeq = effects,
            TurnCount = turns,
            FirstTurnSeq = First(turns),
            LastTurnSeq = turns,
        };
    }

    private static uint First(uint count) => count == 0 ? 0u : 1u;

    private static Timestamp At(DateTimeOffset time) => Timestamp.FromDateTimeOffset(time);

    private static string Kind(FightActionType kind) =>
        kind == FightActionType.Ability ? "skill" : Code(kind);

    private static string Code(Enum value) =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private static string Resolution(ResolvedEffect e) => e.Outcome.Dodged ? "dodged" : "applied";

    // Dungeon uses this same key encoding for rooms. IDs never include mutable display names.
    private static string StableId(string key) =>
        new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16)).ToString("D");
}
