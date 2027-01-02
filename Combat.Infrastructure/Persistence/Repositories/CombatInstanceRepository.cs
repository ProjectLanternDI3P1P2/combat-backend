using System.Text.Json;
using Combat.Domain.Entities;
using Combat.Domain.Repositories;
using Combat.Domain.ValueObjects;
using Combat.Infrastructure.Persistence.Records;
using Microsoft.EntityFrameworkCore;

namespace Combat.Infrastructure.Persistence.Repositories;

public sealed class CombatInstanceRepository(CombatDbContext dbContext) : ICombatInstanceRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task LockEncounterAsync(Guid encounterId, CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsNpgsql() && dbContext.Database.CurrentTransaction is not null)
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({"encounter:" + encounterId.ToString()}, 0))",
                cancellationToken
            );
        }
    }

    public async Task<CombatInstance?> GetByCommandIdAsync(
        Guid commandId,
        CancellationToken cancellationToken
    )
    {
        CombatInstanceRecord? record = await dbContext
            .CombatInstances.Include(instance => instance.Fighters)
            .SingleOrDefaultAsync(instance => instance.CommandId == commandId, cancellationToken);

        return record is null ? null : ToDomain(record);
    }

    public async Task<CombatInstance?> GetByEncounterIdAsync(
        Guid encounterId,
        CancellationToken cancellationToken
    )
    {
        CombatInstanceRecord? record = await dbContext
            .CombatInstances.Include(instance => instance.Fighters)
            .SingleOrDefaultAsync(
                instance => instance.EncounterId == encounterId,
                cancellationToken
            );

        return record is null ? null : ToDomain(record);
    }

    public async Task<CombatInstance?> GetByIdAsync(
        Guid combatId,
        CancellationToken cancellationToken
    )
    {
        if (dbContext.Database.IsNpgsql() && dbContext.Database.CurrentTransaction is not null)
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({combatId.ToString()}, 0))",
                cancellationToken
            );
        }

        CombatInstanceRecord? record = await dbContext
            .CombatInstances.Include(instance => instance.Fighters)
            .SingleOrDefaultAsync(instance => instance.CombatId == combatId, cancellationToken);

        return record is null ? null : ToDomain(record);
    }

    public async Task<IReadOnlyList<CombatInstance>> GetByRunIdAsync(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        var records = await dbContext
            .CombatInstances.AsNoTracking()
            .Include(instance => instance.Fighters)
            .Where(instance => instance.RunId == runId)
            .OrderBy(instance => instance.StartedAt)
            .ThenBy(instance => instance.CombatId)
            .ToListAsync(cancellationToken);
        return records.Select(ToDomain).ToArray();
    }

    public async Task<bool> HasSpentLastStandAsync(
        Guid runId,
        Guid heroId,
        CancellationToken cancellationToken
    )
    {
        // Read only the participating hero's traits, even if the amulet was removed for several fights.
        var traits = await dbContext
            .CombatInstances.AsNoTracking()
            .Where(c => c.RunId == runId)
            .SelectMany(c => c.Fighters)
            .Where(f =>
                f.ExternalId == heroId
                && f.Type == Domain.Enums.FighterType.Hero
                && f.TraitsJson != null
            )
            .Select(f => f.TraitsJson!)
            .ToListAsync(cancellationToken);
        return traits.Any(json =>
            JsonSerializer
                .Deserialize<CombatTraits>(json, JsonOptions)
                ?.Gear?.Powers.Any(p => p.Operation == PowerOperation.LastStand && p.Spent) == true
        );
    }

    public async Task AddAsync(CombatInstance combat, CancellationToken cancellationToken)
    {
        await dbContext.CombatInstances.AddAsync(ToRecord(combat), cancellationToken);
    }

    public async Task UpdateAsync(CombatInstance combat, CancellationToken cancellationToken)
    {
        CombatInstanceRecord record = dbContext.CombatInstances.Local.SingleOrDefault(instance =>
            instance.CombatId == combat.CombatId
        )
            ?? await dbContext
                .CombatInstances.Include(instance => instance.Fighters)
                .SingleAsync(instance => instance.CombatId == combat.CombatId, cancellationToken);

        CopyProgress(combat, record);
        foreach (Fighter fighter in combat.Fighters)
        {
            CombatFighterRecord fighterRecord = record.Fighters.Single(stored =>
                stored.FighterId == fighter.FighterId
            );
            CopyState(fighter, fighterRecord);
        }
    }

    public async Task<IReadOnlyList<Guid>> ListOverdueAsync(
        DateTimeOffset now,
        int limit,
        CancellationToken cancellationToken
    ) =>
        await dbContext
            .CombatInstances.AsNoTracking()
            .Where(instance => instance.EndedAt == null && instance.TurnDeadline <= now)
            .OrderBy(instance => instance.TurnDeadline)
            .Take(limit)
            .Select(instance => instance.CombatId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListPendingResultReportsAsync(
        int limit,
        CancellationToken cancellationToken
    )
    {
        return await dbContext
            .CombatInstances.AsNoTracking()
            .Where(instance => instance.EndedAt != null && instance.ResultReportedAt == null)
            .OrderBy(instance => instance.EndedAt)
            .Take(limit)
            .Select(instance => instance.CombatId)
            .ToListAsync(cancellationToken);
    }

    private static CombatInstance ToDomain(CombatInstanceRecord record)
    {
        var progress = new CombatProgress(
            new CombatContext(
                record.RunId,
                Math.Max(1, record.Floor),
                record.RoomId,
                Deserialize<Guid>(record.SpectatorPlayerIdsJson)
            ),
            record.Result,
            record.Round,
            record.Turn,
            record.RoundIndex,
            Deserialize<Guid>(record.RoundOrderJson),
            record.ActiveFighterId,
            record.TurnDeadline,
            record.TurnDurationSeconds,
            record.EndedAt,
            record.ResultReportedAt,
            Deserialize<FightEvent>(record.EventsJson),
            DeserializeMap(record.ProcessedCommandsJson),
            record.HistoryJson is null
                ? null
                : JsonSerializer.Deserialize<CombatHistory>(record.HistoryJson, JsonOptions)
        );

        return CombatInstance.Rehydrate(
            record.CombatId,
            record.SessionId,
            record.EncounterId,
            record.CommandId,
            record.EncounterType,
            record.Status,
            record.StartedAt,
            [.. record.Fighters.OrderBy(fighter => fighter.Order).Select(ToDomain)],
            progress
        );
    }

    private static Fighter ToDomain(CombatFighterRecord record)
    {
        var initialState = new FighterInitialState(
            record.InitialCurrentHp,
            record.InitialMaxHp,
            record.InitialCurrentMana,
            record.InitialMaxMana,
            new FighterStats(record.InitialAttack, record.InitialDefense, record.InitialSpeed),
            Deserialize<FighterAbility>(record.AbilitiesJson),
            Deserialize<FighterItem>(record.ItemsJson)
        )
        {
            MonsterDefinitionId = record.MonsterDefinitionId,
            MonsterClass = record.MonsterClass,
            Effects = Deserialize<FighterEffect>(record.EffectsJson),
            ActiveWeapon = record.ActiveWeaponJson is null
                ? null
                : JsonSerializer.Deserialize<FighterWeapon>(record.ActiveWeaponJson, JsonOptions),
            BaseStats = new FighterStats(record.BaseAttack, record.BaseDefense, record.BaseSpeed),
            Traits = record.TraitsJson is null
                ? new()
                : JsonSerializer.Deserialize<CombatTraits>(record.TraitsJson, JsonOptions) ?? new(),
            CriticalChance = record.CriticalChance,
            StatModifiers = Deserialize<StatModifier>(record.StatModifiersJson),
        };

        return Fighter.Rehydrate(
            new FighterSnapshot
            {
                FighterId = record.FighterId,
                Type = record.Type,
                ExternalId = record.ExternalId,
                Name = record.Name,
                Level = record.Level,
                InitialState = initialState,
                IsFromMockedData = record.IsFromMockedData,
                CurrentHp = record.CurrentHp,
                CurrentMana = record.CurrentMana,
                CurrentStats = new FighterStats(record.Attack, record.Defense, record.Speed),
                State = record.State,
                Effects = Deserialize<FighterEffect>(record.EffectsJson),
                Visual = DeserializeVisual(record.VisualJson),
                IsDefending = record.IsDefending,
                OwnerPlayerId = record.OwnerPlayerId,
                ConsecutiveTimeouts = record.ConsecutiveTimeouts,
                Items = Deserialize<FighterItem>(record.ItemsJson),
            }
        );
    }

    private static CombatInstanceRecord ToRecord(CombatInstance combat)
    {
        var record = new CombatInstanceRecord
        {
            CombatId = combat.CombatId,
            SessionId = combat.SessionId,
            EncounterId = combat.EncounterId,
            CommandId = combat.CommandId,
            EncounterType = combat.EncounterType,
            StartedAt = combat.StartedAt,
            SpectatorPlayerIdsJson = JsonSerializer.Serialize(
                combat.SpectatorPlayerIds,
                JsonOptions
            ),
        };
        CopyProgress(combat, record);

        int order = 0;
        foreach (Fighter fighter in combat.Fighters)
        {
            var fighterRecord = new CombatFighterRecord
            {
                FighterId = fighter.FighterId,
                CombatId = combat.CombatId,
                Order = order++,
                Type = fighter.Type,
                ExternalId = fighter.ExternalId,
                OwnerPlayerId = fighter.OwnerPlayerId,
                MonsterDefinitionId = fighter.InitialState.MonsterDefinitionId,
                MonsterClass = fighter.InitialState.MonsterClass,
                Name = fighter.Name,
                Level = fighter.Level,
                IsFromMockedData = fighter.IsFromMockedData,
                MaxHp = fighter.MaxHp,
                MaxMana = fighter.MaxMana,
                InitialCurrentHp = fighter.InitialState.CurrentHp,
                InitialMaxHp = fighter.InitialState.MaxHp,
                InitialCurrentMana = fighter.InitialState.CurrentMana,
                InitialMaxMana = fighter.InitialState.MaxMana,
                InitialAttack = fighter.InitialState.Stats.Attack,
                InitialDefense = fighter.InitialState.Stats.Defense,
                InitialSpeed = fighter.InitialState.Stats.Speed,
                BaseAttack = fighter.InitialState.BaseStats.Attack,
                BaseDefense = fighter.InitialState.BaseStats.Defense,
                BaseSpeed = fighter.InitialState.BaseStats.Speed,
                TraitsJson = JsonSerializer.Serialize(fighter.Traits, JsonOptions),
                CriticalChance = fighter.InitialState.CriticalChance,
                StatModifiersJson = JsonSerializer.Serialize(
                    fighter.InitialState.StatModifiers,
                    JsonOptions
                ),
                AbilitiesJson = JsonSerializer.Serialize(
                    fighter.InitialState.Abilities,
                    JsonOptions
                ),
                ActiveWeaponJson = fighter.InitialState.ActiveWeapon is null
                    ? null
                    : JsonSerializer.Serialize(fighter.InitialState.ActiveWeapon, JsonOptions),
                VisualJson = JsonSerializer.Serialize(fighter.Visual, JsonOptions),
            };
            CopyState(fighter, fighterRecord);
            record.Fighters.Add(fighterRecord);
        }

        return record;
    }

    private static void CopyProgress(CombatInstance combat, CombatInstanceRecord record)
    {
        record.Status = combat.Status;
        record.RunId = combat.RunId;
        record.Floor = combat.Floor;
        record.RoomId = combat.RoomId;
        record.Result = combat.Result;
        record.Round = combat.Round;
        record.Turn = combat.Turn;
        record.RoundIndex = combat.RoundIndex;
        record.RoundOrderJson = JsonSerializer.Serialize(combat.RoundOrder, JsonOptions);
        record.ActiveFighterId = combat.ActiveFighterId;
        record.TurnDeadline = combat.TurnDeadline;
        record.TurnDurationSeconds = combat.TurnDurationSeconds;
        record.EndedAt = combat.EndedAt;
        record.ResultReportedAt = combat.ResultReportedAt;
        record.HistoryJson = combat.History is null
            ? null
            : JsonSerializer.Serialize(combat.History, JsonOptions);
        record.EventsJson = JsonSerializer.Serialize(combat.Events, JsonOptions);
        record.ProcessedCommandsJson = JsonSerializer.Serialize(
            combat.ProcessedCommands.ToDictionary(
                command => command.Key.ToString(),
                command => command.Value
            ),
            JsonOptions
        );
    }

    private static void CopyState(Fighter fighter, CombatFighterRecord record)
    {
        if (fighter.Traits.Gear is not null)
            record.TraitsJson = JsonSerializer.Serialize(fighter.Traits, JsonOptions);
        record.CurrentHp = fighter.CurrentHp;
        record.CurrentMana = fighter.CurrentMana;
        record.Attack = fighter.Stats.Attack;
        record.Defense = fighter.Stats.Defense;
        record.Speed = fighter.Stats.Speed;
        record.State = fighter.State;
        record.IsDefending = fighter.IsDefending;
        record.ConsecutiveTimeouts = fighter.ConsecutiveTimeouts;
        record.ItemsJson = JsonSerializer.Serialize(fighter.Items, JsonOptions);
        record.EffectsJson = JsonSerializer.Serialize(fighter.Effects, JsonOptions);
    }

    private static FighterVisual? DeserializeVisual(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "{}")
        {
            return null;
        }

        FighterVisual? visual = JsonSerializer.Deserialize<FighterVisual>(json, JsonOptions);
        return string.IsNullOrEmpty(visual?.Kind) ? null : visual;
    }

    private static Dictionary<Guid, ProcessedCommand> DeserializeMap(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        Dictionary<string, ProcessedCommand> stored = JsonSerializer.Deserialize<
            Dictionary<string, ProcessedCommand>
        >(json, JsonOptions) ?? [];
        return stored.ToDictionary(entry => Guid.Parse(entry.Key), entry => entry.Value);
    }

    private static List<T> Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<T>>(json, JsonOptions) ?? [];
    }
}
