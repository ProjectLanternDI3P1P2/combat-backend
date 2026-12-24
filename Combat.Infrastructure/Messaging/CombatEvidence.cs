using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Combat.Domain.Enums;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Messaging.Evidence;
using Combat.Infrastructure.Persistence.Records;

namespace Combat.Infrastructure.Messaging;

/// <summary>One revision of the server's ordered history, sealed with C05.</summary>
public sealed class CombatEvidence
{
    public const string EventType = "combat.evidence-batch";
    private static readonly JsonSerializerOptions Wire = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly CombatInstanceRecord combat;
    private readonly CombatHistory history;
    private readonly Dictionary<Guid, CombatFighterRecord> fighters;
    private readonly Dictionary<string, int> counts = [];
    private readonly JsonArray records = [];

    private CombatEvidence(CombatInstanceRecord combat, CombatHistory history)
    {
        this.combat = combat;
        this.history = history;
        fighters = combat.Fighters.ToDictionary(f => f.FighterId);
    }

    public static GameEventEnvelope? Create(
        CombatInstanceRecord combat,
        GameEventEnvelope completion
    )
    {
        if (combat.HistoryJson is null)
            return null;
        var history = JsonSerializer.Deserialize<CombatHistory>(
            combat.HistoryJson,
            JsonSerializerOptions.Web
        )!;
        var evidence = new CombatEvidence(combat, history);
        var anchor = completion.CombatCompleted.Result.Participants[0];
        return new GameEventEnvelope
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
            EvidenceBatch = new EvidenceBatch
            {
                CombatId = combat.CombatId.ToString("D"),
                RunId = combat.RunId.ToString("D"),
                HeroId = anchor.HeroId,
                PlayerId = anchor.PlayerId,
                RecordsJson = evidence.Build(),
            },
        };
    }

    private string Build()
    {
        var key = history.RoomKey
            ?? FormattableString.Invariant($"f{combat.Floor}/r{combat.RoomId}");
        Add(
            "C01",
            combat.StartedAt,
            new
            {
                GameSessionId = combat.SessionId,
                combat.EncounterId,
                RoomId = StableId($"{combat.RunId:D}:{key}"),
                RoomKey = key,
                FloorNumber = combat.Floor,
                EncounterType = Code(combat.EncounterType),
                Fighters = combat.Fighters.OrderBy(f => f.Order).Select(Fighter),
            }
        );
        var targets = history
            .Effects.Where(e => !e.SourceEffectSeq.HasValue)
            .ToLookup(e => e.ActionSeq);
        for (int i = 0; i < history.Actions.Count; i++)
            Action(history.Actions[i], i + 1, targets[i + 1]);
        for (int i = 0; i < history.Effects.Count; i++)
            Effect(history.Effects[i], i + 1);
        Close();
        return records.ToJsonString();
    }

    private static object Fighter(CombatFighterRecord fighter)
    {
        bool hero = fighter.Type == FighterType.Hero;
        return new
        {
            fighter.FighterId,
            EntityId = fighter.ExternalId,
            Kind = Code(fighter.Type),
            fighter.Level,
            HpStart = fighter.InitialCurrentHp,
            HpMax = fighter.InitialMaxHp,
            ManaStart = fighter.InitialCurrentMana,
            ManaMax = fighter.InitialMaxMana,
            HeroId = hero ? fighter.ExternalId : (Guid?)null,
            PlayerId = fighter.OwnerPlayerId,
            MonsterInstanceId = hero ? (Guid?)null : fighter.FighterId,
            ElementId = hero ? (Guid?)null : fighter.ExternalId,
            MonsterTypeId = fighter.MonsterDefinitionId,
            Rank = fighter.MonsterClass switch
            {
                MonsterClass.Boss => "boss",
                MonsterClass.SubBoss => "mini_boss",
                MonsterClass.Ordinary => "normal",
                _ => null,
            },
        };
    }

    private void Action(ResolvedAction action, int seq, IEnumerable<ResolvedEffect> targets)
    {
        var actor = fighters[action.ActorId];
        string origin = actor.Type == FighterType.Monster ? "monster" : "human";
        if (action.Automatic && actor.Type == FighterType.Hero)
            origin = "timeout";
        var skillId = action.Skill is null ? (Guid?)null : StableId($"skill:{action.Skill.Code}");
        int mana = action.Skill?.ManaCost ?? 0;
        Add(
            "C07",
            action.EndedAt,
            new
            {
                ActionSeq = seq,
                action.CommandId,
                ActionId = action.CommandId,
                ActorFighterId = action.ActorId,
                TurnSeq = action.Turn,
                Kind = Kind(action.Kind),
                Origin = origin,
                Applied = true,
                SkillId = skillId,
                UseId = action.Item is null ? (Guid?)null : action.CommandId,
                ManaSpent = mana,
                action.ManaBefore,
                ManaAfter = action.ManaBefore - mana,
            },
            actor
        );
        if (actor.Type == FighterType.Hero)
            Turn(action, actor, seq);
        if (action.Skill is { } skill)
            Add(
                "C02",
                action.EndedAt,
                new
                {
                    ActionSeq = seq,
                    TurnSeq = action.Turn,
                    ActorFighterId = action.ActorId,
                    action.CommandId,
                    SkillId = skillId,
                    SkillCode = skill.Code,
                    SkillVersion = "1",
                    TargetMode = Code(skill.Target),
                    Category = skill.Target switch
                    {
                        AbilityTarget.Self => "defend",
                        AbilityTarget.SingleAlly => "heal",
                        _ => "damage",
                    },
                    skill.Power,
                    ManaSpent = mana,
                    Targets = targets.Select(e => new
                    {
                        TargetFighterId = e.TargetId,
                        Resolution = Resolution(e),
                    }),
                },
                actor
            );
        if (action.Item is { } item)
            Add(
                "C04",
                action.EndedAt,
                new
                {
                    ActionSeq = seq,
                    TurnSeq = action.Turn,
                    ActorFighterId = action.ActorId,
                    TargetFighterId = action.ActorId,
                    action.CommandId,
                    ActionId = action.CommandId,
                    UseId = action.CommandId,
                    RunItemId = item.ItemId,
                    ItemDefinitionId = item.DefinitionId,
                    Quantity = 1,
                    AppliedAt = action.EndedAt.UtcDateTime,
                },
                actor
            );
    }

    private void Turn(ResolvedAction action, CombatFighterRecord actor, int seq)
    {
        string resolution = action.Kind == FightActionType.Pass ? "pass" : "action";
        Add(
            "C09",
            action.EndedAt,
            new
            {
                ActionSeq = seq,
                TurnSeq = action.Turn,
                ActorFighterId = action.ActorId,
                StartedAt = action.StartedAt.UtcDateTime,
                CommandReceivedAt = action.ReceivedAt?.UtcDateTime,
                EndedAt = action.EndedAt.UtcDateTime,
                Resolution = action.Automatic ? "timeout" : resolution,
            },
            actor
        );
    }

    private void Effect(ResolvedEffect effect, int seq)
    {
        var action = history.Actions[effect.ActionSeq - 1];
        var target = fighters[effect.TargetId];
        var result = effect.Outcome;
        Add(
            "C08",
            effect.At,
            new
            {
                EffectSeq = seq,
                effect.ActionSeq,
                TurnSeq = effect.Turn,
                SourceFighterId = action.ActorId,
                TargetFighterId = effect.TargetId,
                TargetHeroId = target.Type == FighterType.Hero ? target.ExternalId : (Guid?)null,
                SourceKind = effect.SourceEffectSeq.HasValue ? "periodic" : Kind(action.Kind),
                effect.SourceEffectSeq,
                result.Kind,
                EffectCode = result.Code,
                Resolution = Resolution(effect),
                result.Amount,
                HpBefore = effect.Before.Hp,
                HpAfter = effect.After.Hp,
                HpMax = target.MaxHp,
                ManaBefore = effect.Before.Mana,
                ManaAfter = effect.After.Mana,
                ManaMax = target.MaxMana,
                result.Critical,
                CritEligible = result.Kind == "damage" && !result.Dodged,
                DodgeEligible = result.Kind == "damage",
                effect.Before.Defending,
                result.RawAmount,
                result.AfterDefense,
                result.BeforeGuard,
                result.HealPotential,
                CausedKo = effect.Before.Hp > 0 && effect.After.Hp == 0,
            },
            fighters[action.ActorId]
        );
    }

    private void Close()
    {
        var closure = new JsonObject
        {
            ["revision"] = 1,
            ["fighter_count"] = fighters.Count,
            ["complete"] =
                history.Actions.Count == combat.Turn
                && history.Actions.Count > 0
                && !history.Incomplete,
        };
        foreach (
            var (stream, kind) in new[]
            {
                ("C01", "start"),
                ("C07", "action"),
                ("C02", "skill"),
                ("C04", "item_use"),
                ("C08", "effect"),
                ("C09", "turn"),
            }
        )
        {
            int count = counts.GetValueOrDefault(stream);
            closure[kind + "_count"] = count;
            closure["first_" + kind + "_seq"] = count > 0 ? 1 : 0;
            closure["last_" + kind + "_seq"] = count;
        }
        Add("C10", combat.EndedAt!.Value, closure);
    }

    private void Add(
        string stream,
        DateTimeOffset at,
        object fields,
        CombatFighterRecord? actor = null
    )
    {
        var row = fields as JsonObject ?? JsonSerializer.SerializeToNode(fields, Wire)!.AsObject();
        row["event"] = stream;
        counts[stream] = counts.GetValueOrDefault(stream) + 1;
        row["stream_seq"] = counts[stream];
        row["occurred_at"] = at.UtcDateTime;
        row["run_id"] = combat.RunId;
        row["combat_id"] = combat.CombatId;
        if (actor?.Type == FighterType.Hero)
        {
            row["hero_id"] = actor.ExternalId;
            row["player_id"] = actor.OwnerPlayerId!.Value;
        }
        records.Add(row);
    }

    private static string Kind(FightActionType kind) =>
        kind == FightActionType.Ability ? "skill" : Code(kind);

    private static string Code(Enum value) =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    private static string Resolution(ResolvedEffect e) => e.Outcome.Dodged ? "dodged" : "applied";

    // Dungeon uses this same key encoding for rooms. IDs never include mutable display names.
    private static Guid StableId(string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
}
