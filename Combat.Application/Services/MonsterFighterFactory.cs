using Combat.Application.Models;
using Combat.Domain.Entities;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;

namespace Combat.Application.Services;

/// <summary>Maps a monster definition to the temporary state it receives in a combat.</summary>
public static class MonsterFighterFactory
{
    // Stable definition IDs. Localisation and sprite changes do not alter damage type.
    private static readonly Guid CryptSovereign = new("0d89a169-cfa8-4c0f-8e27-59e1cedbb208");
    private static readonly Guid AbyssalTyrant = new("0d89a169-cfa8-4c0f-8e27-59e1cedbb209");

    /// <param name="elementId">Id of the Dungeon mob the monster stands for.</param>
    public static Fighter Create(
        MonsterDefinition definition,
        Guid elementId,
        bool isBoss,
        int level,
        int newGamePlus,
        int playerCount,
        MonsterGenerationOptions options
    )
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(options);

        MonsterStats stats = MonsterStatsCalculator.Calculate(
            definition,
            level,
            newGamePlus,
            playerCount,
            options.FloorStatPercent,
            options.NewGamePlusStatPercent,
            options.AdditionalPlayerStatMultiplier
        );

        var initialState = new FighterInitialState(
            currentHp: stats.Health,
            maxHp: stats.Health,
            currentMana: 0,
            maxMana: 0,
            stats: new FighterStats(stats.Attack, stats.Defense, stats.Speed),
            abilities: [],
            items: []
        )
        {
            MonsterDefinitionId = definition.Id,
            Traits = new CombatTraits
            {
                MagicalWeapon = definition.Id == CryptSovereign || definition.Id == AbyssalTyrant,
            },
            MonsterClass = definition.Class,
            CriticalChance = definition.CriticalChance,
        };

        return Fighter.CreateMonster(
            elementId,
            definition.Name,
            level,
            initialState,
            FighterVisual.Monster(SpriteKeyOf(definition), isBoss)
        );
    }

    /// <summary>Sprite code of a definition: "/assets/monsters/cave-goblin.png" gives "cave-goblin".</summary>
    public static string SpriteKeyOf(MonsterDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        string key = Path.GetFileNameWithoutExtension(definition.ImageUrl);
        return string.IsNullOrWhiteSpace(key) ? "unknown" : key;
    }

    /// <summary>
    /// Picks the definition a mob becomes. The same mob always becomes the same monster:
    /// the choice is a stable hash of its id over the definitions ordered by id.
    /// </summary>
    public static MonsterDefinition Pick(
        IReadOnlyList<MonsterDefinition> definitions,
        Guid elementId
    )
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Count == 0)
        {
            throw new ArgumentException(
                "At least one definition is required.",
                nameof(definitions)
            );
        }

        List<MonsterDefinition> ordered = [.. definitions.OrderBy(definition => definition.Id)];
        byte[] bytes = elementId.ToByteArray();
        uint hash = 2166136261;
        foreach (byte value in bytes)
        {
            hash = (hash ^ value) * 16777619;
        }

        return ordered[(int)(hash % (uint)ordered.Count)];
    }
}
