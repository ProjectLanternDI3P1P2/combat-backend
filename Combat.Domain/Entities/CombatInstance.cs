using System.Diagnostics.CodeAnalysis;
using Combat.Domain.Enums;
using Combat.Domain.Exceptions;
using Combat.Domain.Services;
using Combat.Domain.ValueObjects;

namespace Combat.Domain.Entities;

/// <summary>
/// A combat instance. It owns the temporary state of every participant for the duration
/// of the confrontation and never writes that state back to the owning services.
///
/// Turn rules (from the fight loop):
/// - initiative: every round, the fighters still standing play by speed, fastest first,
///   heroes before monsters on a tie, then in creation order;
/// - one action per turn; a refused attempt changes nothing and keeps the turn;
/// - monsters play on their own, right after a hero's action, until a hero must act;
/// - a hero's turn has a server deadline; once it is past, the turn is passed;
/// - the combat ends when one side is knocked out: victory or defeat, there is no way out.
/// </summary>
public sealed partial class CombatInstance
{
    // Bump when resolution, target selection or turn semantics change.
    public const uint RulesetVersion = 4;

    /// <summary>A turn never gets shorter than this, however often its hero let it pass.</summary>
    private const int MinTurnSeconds = 10;

    /// <summary>Damage taken while defending.</summary>
    private const int DefendingDamagePercent = 50;

    /// <summary>Defense that halves the damage of an attack: damage x 50 / (50 + defense).</summary>
    private const int DefenseScale = 50;

    /// <summary>Chance that a monster goes for the weakest hero instead of any of them.</summary>
    private const int FocusWeakestPercent = 40;

    /// <summary>Chance to miss between equally fast fighters; each point of speed moves it by 1%.</summary>
    private const int BaseMissChancePercent = 5;
    private const int MinMissChancePercent = 3;
    private const int MaxMissChancePercent = 20;

    private readonly List<Fighter> _fighters;
    private readonly IReadOnlyList<Fighter> _readOnlyFighters;
    private readonly List<FightEvent> _events;
    private readonly Dictionary<Guid, ProcessedCommand> _processedCommands;
    private readonly List<Guid> _roundOrder;

    private CombatInstance(
        Guid combatId,
        Guid sessionId,
        Guid encounterId,
        Guid commandId,
        EncounterType encounterType,
        IEnumerable<Fighter> fighters,
        CombatContext context
    )
    {
        ArgumentNullException.ThrowIfNull(fighters);
        ArgumentNullException.ThrowIfNull(context);

        _fighters = [.. fighters];
        _readOnlyFighters = _fighters.AsReadOnly();
        _events = [];
        _processedCommands = [];
        _roundOrder = [];

        CombatId = combatId;
        SessionId = sessionId;
        EncounterId = encounterId;
        CommandId = commandId;
        EncounterType = encounterType;
        RunId = context.RunId;
        Floor = context.Floor;
        RoomId = context.RoomId;
        SpectatorPlayerIds = context.SpectatorPlayerIds ?? [];
    }

    public Guid CombatId { get; }
    public CombatHistory? History { get; private init; }

    /// <summary>Game session the combat belongs to. One combat belongs to exactly one session.</summary>
    public Guid SessionId { get; }

    /// <summary>Encounter that caused the combat. The same encounter never creates two combats.</summary>
    public Guid EncounterId { get; }

    /// <summary>Identifier of the command that created the combat. It guarantees the replay safety.</summary>
    public Guid CommandId { get; }

    public EncounterType EncounterType { get; }
    public CombatStatus Status { get; private set; }
    public DateTimeOffset StartedAt { get; private init; }
    public IReadOnlyList<Fighter> Fighters => _readOnlyFighters;

    /// <summary>Dungeon run the encounter happened in.</summary>
    public Guid RunId { get; }

    /// <summary>1-based floor of the encounter.</summary>
    public int Floor { get; }

    public int RoomId { get; }

    /// <summary>Players of the run whose hero is knocked out: they watch the combat, without acting.</summary>
    public IReadOnlyList<Guid> SpectatorPlayerIds { get; }

    public CombatResult? Result { get; private set; }
    public int Round { get; private set; }

    /// <summary>Number of turns started since the beginning of the combat.</summary>
    public int Turn { get; private set; }

    public Guid? ActiveFighterId { get; private set; }

    /// <summary>Server deadline of the active hero's turn; null on a monster turn or once over.</summary>
    public DateTimeOffset? TurnDeadline { get; private set; }

    /// <summary>Length of a fresh hero turn, fixed when the combat starts.</summary>
    public int TurnDurationSeconds { get; private set; }

    /// <summary>
    /// Length of the turn being played: the base length, halved for each turn its hero let pass in
    /// a row, down to ten seconds (never above the base length).
    /// </summary>
    public int CurrentTurnDurationSeconds =>
        ActiveFighterId is { } id && Find(id) is { IsHero: true } hero
            ? TurnSecondsFor(hero)
            : TurnDurationSeconds;

    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>When Dungeon acknowledged the result; null while the report is pending.</summary>
    public DateTimeOffset? ResultReportedAt { get; private set; }

    public IReadOnlyList<FightEvent> Events => _events;
    public IReadOnlyList<Guid> RoundOrder => _roundOrder;
    public int RoundIndex { get; private set; }
    public IReadOnlyDictionary<Guid, ProcessedCommand> ProcessedCommands => _processedCommands;

    public bool IsOver => Status == CombatStatus.Completed;
    public bool IsResultReportPending => IsOver && ResultReportedAt is null;

    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "Factory mirroring the aggregate's identity and creation data; a parameter object would only move the list."
    )]
    public static CombatInstance Create(
        Guid combatId,
        Guid sessionId,
        Guid encounterId,
        Guid commandId,
        EncounterType encounterType,
        IEnumerable<Fighter> fighters,
        DateTimeOffset startedAt,
        CombatContext? context = null
    )
    {
        EnsureIdentifiers(combatId, sessionId, encounterId, commandId);

        List<Fighter> participants = [.. fighters];

        if (participants.Count == 0)
        {
            throw new ArgumentException(
                "A combat requires at least one participant.",
                nameof(fighters)
            );
        }

        if (participants.All(fighter => fighter.Type != FighterType.Hero))
        {
            throw new ArgumentException("A combat requires at least one hero.", nameof(fighters));
        }

        if (participants.All(fighter => fighter.Type != FighterType.Monster))
        {
            throw new ArgumentException(
                "A combat requires at least one monster.",
                nameof(fighters)
            );
        }

        if (
            participants.Select(fighter => fighter.FighterId).Distinct().Count()
            != participants.Count
        )
        {
            throw new ArgumentException(
                "A combat cannot contain the same fighter twice.",
                nameof(fighters)
            );
        }

        return new CombatInstance(
            combatId,
            sessionId,
            encounterId,
            commandId,
            encounterType,
            participants,
            context ?? CombatContext.None
        )
        {
            History = new CombatHistory
            {
                RoomKey = context?.RoomKey,
                RulesetVersion = RulesetVersion,
            },
            Status = CombatStatus.Active,
            StartedAt = startedAt,
        };
    }

    /// <summary>Rebuilds a combat from its persisted state.</summary>
    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "Rebuilds the aggregate from its persisted columns; a parameter object would only move the list."
    )]
    public static CombatInstance Rehydrate(
        Guid combatId,
        Guid sessionId,
        Guid encounterId,
        Guid commandId,
        EncounterType encounterType,
        CombatStatus status,
        DateTimeOffset startedAt,
        IEnumerable<Fighter> fighters,
        CombatProgress? progress = null
    )
    {
        EnsureIdentifiers(combatId, sessionId, encounterId, commandId);
        progress ??= CombatProgress.Empty;

        var combat = new CombatInstance(
            combatId,
            sessionId,
            encounterId,
            commandId,
            encounterType,
            fighters,
            progress.Context
        )
        {
            History = progress.History,
            Status = status,
            StartedAt = startedAt,
            Result = progress.Result,
            Round = progress.Round,
            Turn = progress.Turn,
            RoundIndex = progress.RoundIndex,
            ActiveFighterId = progress.ActiveFighterId,
            TurnDeadline = progress.TurnDeadline,
            TurnDurationSeconds = progress.TurnDurationSeconds,
            EndedAt = progress.EndedAt,
            ResultReportedAt = progress.ResultReportedAt,
        };
        combat._events.AddRange(progress.Events);
        combat._roundOrder.AddRange(progress.RoundOrder);
        foreach (KeyValuePair<Guid, ProcessedCommand> command in progress.ProcessedCommands)
        {
            combat._processedCommands[command.Key] = command.Value;
        }

        return combat;
    }

    public Fighter? Find(Guid fighterId) =>
        _fighters.Find(fighter => fighter.FighterId == fighterId);

    /// <summary>True when the player owns a hero of the combat, or watches it as a spectator.</summary>
    public bool CanBeJoinedBy(Guid playerId) =>
        _fighters.Exists(fighter => fighter.IsHero && fighter.OwnerPlayerId == playerId)
        || SpectatorPlayerIds.Contains(playerId);

    /// <summary>True when the fighter is a hero of the combat that the player owns.</summary>
    public bool IsHeroOwnedBy(Guid fighterId, Guid playerId) =>
        Find(fighterId) is { IsHero: true } hero && hero.OwnerPlayerId == playerId;

    /// <summary>Remaining turn order of the current round, active fighter first.</summary>
    public IReadOnlyList<Guid> UpcomingTurns() =>
        _roundOrder.Skip(RoundIndex).Where(id => Find(id) is { IsKnockedOut: false }).ToList();

    /// <summary>
    /// Opens the first turn: the monsters faster than every hero play at once, so the
    /// combat is left on a hero's turn (or already over).
    /// </summary>
    public IReadOnlyList<FightEvent> Start(IDice dice, DateTimeOffset now, int turnDurationSeconds)
    {
        ArgumentNullException.ThrowIfNull(dice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(turnDurationSeconds);
        if (Turn > 0)
        {
            return [];
        }

        TurnDurationSeconds = turnDurationSeconds;
        List<FightEvent> produced = [];
        foreach (var hero in Standing(FighterType.Hero))
        {
            Trigger(hero, PowerTrigger.CombatStart, produced, dice);
            if (HpPercent(hero) < 30)
                Trigger(hero, PowerTrigger.LowHp, produced, dice, hero);
        }
        AdvanceTurn(produced, dice, now);
        return produced;
    }

    /// <summary>
    /// Passes every hero turn whose deadline is over. The active timer calls it as soon as a
    /// deadline is over; a read or a command still calls it first, as a safety net. Each passed
    /// turn starts the next one at the previous deadline, and shortens its hero's next turn.
    /// </summary>
    public IReadOnlyList<FightEvent> ApplyExpiredTurns(IDice dice, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(dice);
        List<FightEvent> produced = [];
        while (!IsOver && TurnDeadline is { } deadline && deadline <= now)
        {
            Fighter actor = Find(ActiveFighterId!.Value)!;
            History?.Act(
                new FightAction(Guid.NewGuid(), actor.FighterId, FightActionType.Pass),
                actor,
                Turn,
                deadline,
                automatic: true
            );
            Record(produced, FightEventType.TurnTimedOut, actor, null);
            EndAction(actor);
            actor.RecordTimeout();
            AdvanceTurn(produced, dice, deadline);
        }

        return produced;
    }

    /// <summary>Resolves a hero's action, then the monsters' turns that follow it.</summary>
    /// <returns>The events produced, in order. A replayed command returns the same events.</returns>
    /// <exception cref="FightRuleViolationException">The attempt is refused; nothing changed.</exception>
    public IReadOnlyList<FightEvent> Submit(
        FightAction action,
        IDice dice,
        DateTimeOffset now,
        int? remainingQuantity = null
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(dice);

        if (_processedCommands.TryGetValue(action.CommandId, out ProcessedCommand? replay))
        {
            return EventsOf(replay);
        }

        if (TurnDeadline is { } deadline && deadline <= now)
        {
            throw Refuse("the turn is over: its deadline has passed.");
        }

        Fighter actor = Validate(action);
        actor.ResetTimeouts();
        List<FightEvent> produced = [];

        if (action.Type == FightActionType.Item)
        {
            var item = actor.FindItem(action.ItemId!.Value)!;
            actor.ConsumeItem(
                item.ItemId,
                remainingQuantity ?? throw Refuse("Rewards must confirm consumption.")
            );
            History?.Act(action, actor, Turn, now);
            Record(produced, FightEventType.ItemUsed, actor, actor, label: item.Name);
            int beforeItem = actor.CurrentHp;
            foreach (ItemEffect effect in item.Effects)
                ApplyItemEffect(actor, item, effect, produced);
            if (actor.CurrentHp > beforeItem)
                Trigger(actor, PowerTrigger.Heal, produced, dice, actor);
        }
        else
        {
            History?.Act(action, actor, Turn, now);
            Resolve(actor, action, produced, dice);
        }
        if (!IsOver)
        {
            if (action.Type != FightActionType.Pass && !actor.IsKnockedOut && Round <= 6)
            {
                Trigger(actor, PowerTrigger.TurnEnd, produced, dice);
                if (HpPercent(actor) < 30)
                    Trigger(actor, PowerTrigger.LowHp, produced, dice);
                Regenerate(actor, produced);
            }
            EndAction(actor);
            AdvanceTurn(produced, dice, now);
        }
        else
        {
            Finish(now);
        }

        _processedCommands[action.CommandId] =
            produced.Count == 0
                ? new ProcessedCommand(0, -1)
                : new ProcessedCommand(produced[0].Sequence, produced[^1].Sequence);
        return produced;
    }

    /// <summary>Records that Dungeon applied the result. Idempotent.</summary>
    public void MarkResultReported(DateTimeOffset now)
    {
        if (!IsOver)
        {
            throw Refuse("the combat is not over yet.");
        }

        ResultReportedAt ??= now;
    }

    /// <summary>attack x power x 50 / (50 + defense), +/- 15%, at least 1.</summary>
    public static int CalculateDamage(int attack, int defense, int powerPercent, IDice dice) =>
        RollDamage(attack, defense, powerPercent, dice).Damage;

    private static (int Damage, int Raw) RollDamage(
        int attack,
        int defense,
        int powerPercent,
        IDice dice
    )
    {
        ArgumentNullException.ThrowIfNull(dice);
        double raw =
            attack * (powerPercent / 100.0) * DefenseScale / (DefenseScale + Math.Max(0, defense));
        double variance = dice.Between(85, 115) / 100.0;
        // Observe the same variance on both sides of mitigation without rolling again.
        return (
            Math.Max(1, (int)Math.Round(raw * variance)),
            Math.Max(1, (int)Math.Round(attack * (powerPercent / 100.0) * variance))
        );
    }

    /// <summary>Chance, in percent, that the active hero's blow misses this monster.</summary>
    /// <returns>Null for a hero, for a knocked-out fighter and when no hero is active.</returns>
    public int? DodgeChanceOf(Fighter target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return ActiveHeroFacing(target) is { } hero
            ? MissChance(
                hero,
                target,
                hero.Traits.Gear?.Powers.Where(p => p.Operation == PowerOperation.UnhurtAccuracy)
                    .Sum(p => p.Amount * p.Stacks)
                    ?? 0
            )
            : null;
    }

    /// <summary>
    /// Chance, in percent, that this monster's blow misses the active hero. Given without guard:
    /// the guard of the hero ends when its turn starts.
    /// </summary>
    /// <returns>Null for a hero, for a knocked-out fighter and when no hero is active.</returns>
    public int? HeroDodgeChanceOf(Fighter monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return ActiveHeroFacing(monster) is { } hero ? MissChance(monster, hero) : null;
    }

    private Fighter? ActiveHeroFacing(Fighter monster) =>
        !monster.IsHero
        && !monster.IsKnockedOut
        && ActiveFighterId is { } activeId
        && Find(activeId) is { IsHero: true } hero
            ? hero
            : null;

    /// <summary>A faster target sidesteps more often; a guarding one does not try.</summary>
    private static int MissChance(Fighter attacker, Fighter target, int bonusAccuracy = 0) =>
        target.IsDefending
            ? 0
            : Math.Clamp(
                Math.Clamp(
                    BaseMissChancePercent + target.Stats.Speed - attacker.Stats.Speed,
                    MinMissChancePercent,
                    MaxMissChancePercent
                )
                    + target.Traits.Dodge
                    - Math.Min(30, attacker.Traits.Accuracy + bonusAccuracy),
                MinMissChancePercent,
                35
            );

    private List<FightEvent> EventsOf(ProcessedCommand command) =>
        _events
            .Where(fightEvent =>
                fightEvent.Sequence >= command.FirstSequence
                && fightEvent.Sequence <= command.LastSequence
            )
            .ToList();

    public Fighter ValidateConsumableUse(FightAction action, DateTimeOffset now)
    {
        if (TurnDeadline is { } deadline && deadline <= now)
        {
            throw Refuse("the turn is over: its deadline has passed.");
        }

        return Validate(action);
    }

    private Fighter Validate(FightAction action)
    {
        if (IsOver)
        {
            throw Refuse($"the combat is over ({Result}).");
        }

        if (action.ActorId != ActiveFighterId)
        {
            throw Refuse("it is not this fighter's turn.");
        }

        Fighter actor = Find(action.ActorId)!;
        if (!actor.IsHero)
        {
            throw Refuse("monsters play on their own.");
        }

        switch (action.Type)
        {
            case FightActionType.Attack:
                RequireTarget(action.TargetId, FighterType.Monster);
                break;
            case FightActionType.Ability:
                FighterAbility ability = actor.Abilities.FirstOrDefault(a =>
                    string.Equals(a.Code, action.AbilityCode, StringComparison.Ordinal)
                ) ?? throw Refuse("this hero does not know that ability.");
                if (ability.ManaCost > actor.CurrentMana)
                {
                    throw Refuse($"not enough mana for {ability.Name}.");
                }

                if (ability.Target == AbilityTarget.SingleEnemy)
                {
                    RequireTarget(action.TargetId, FighterType.Monster);
                }
                else if (ability.Target == AbilityTarget.SingleAlly)
                {
                    RequireTarget(action.TargetId, FighterType.Hero);
                }

                break;
            case FightActionType.Item:
                if (
                    action.ItemId is not { } itemId
                    || actor.FindItem(itemId) is not { Quantity: > 0 } item
                    || item.Effects.Count == 0
                    || item.Effects.Any(effect => !effect.IsSupported)
                )
                {
                    throw Refuse("choose an available consumable with supported effects.");
                }

                if (action.TargetId is { } targetId && targetId != actor.FighterId)
                {
                    throw Refuse("a potion can only be used on yourself.");
                }

                break;
            case FightActionType.Defend:
            case FightActionType.Pass:
                break;
            default:
                throw Refuse($"unknown action '{action.Type}'.");
        }

        return actor;
    }

    private void RequireTarget(Guid? targetId, FighterType side)
    {
        Fighter? target = targetId is { } id ? Find(id) : null;
        if (target is null || target.Type != side)
        {
            throw Refuse(side == FighterType.Monster ? "choose a monster." : "choose a hero.");
        }

        if (target.IsKnockedOut)
        {
            throw Refuse($"{target.Name} is knocked out.");
        }
    }

    private void ApplyItemEffect(
        Fighter actor,
        FighterItem item,
        ItemEffect effect,
        List<FightEvent> produced
    )
    {
        var before = EffectState.Of(actor);
        switch (effect.Kind)
        {
            case ItemEffectKind.RestoreHp:
                Heal(actor, actor, effect.Amount(actor.MaxHp), item.Name, produced);
                break;
            case ItemEffectKind.RestoreMana:
                int potential = effect.Amount(actor.MaxMana);
                int mana = actor.RestoreMana(potential);
                History?.Observe(
                    actor,
                    before,
                    new EffectOutcome("mana", "restore_mana", mana) { RawAmount = potential },
                    Turn
                );
                Record(produced, FightEventType.ManaRestored, actor, actor, mana, item.Name);
                break;
            default:
                var outcome = effect.Kind switch
                {
                    ItemEffectKind.BuffAttack => new EffectOutcome(
                        "buff",
                        "buff_attack",
                        effect.Amount(actor.Stats.Attack)
                    ),
                    ItemEffectKind.BuffDefense => new EffectOutcome(
                        "buff",
                        "buff_defense",
                        effect.Amount(actor.Stats.Defense)
                    ),
                    _ => new EffectOutcome("regeneration", "regen_hp"),
                };
                int? source = History?.Observe(actor, before, outcome, Turn);
                actor.AddItemEffect(item.Name, effect, source);
                break;
        }
    }

    private static int Boost(int amount, int bonus) =>
        (int)Math.Min(int.MaxValue, (long)amount * (100 + bonus) / 100);

    // End of a played turn. A timeout, a pass or prolonging a fight cannot provide infinite resources.
    private void Regenerate(Fighter actor, List<FightEvent> produced)
    {
        if (actor.Traits.HpRegen > 0 && actor.CurrentHp < actor.MaxHp)
            Heal(
                actor,
                actor,
                Boost(actor.Traits.HpRegen, _regenerationBonus),
                "Regeneration",
                produced,
                code: "gear_hp"
            );
        if (actor.Traits.ManaRegen > 0 && actor.CurrentMana < actor.MaxMana)
        {
            var before = EffectState.Of(actor);
            int mana = actor.RestoreMana(actor.Traits.ManaRegen);
            History?.Observe(
                actor,
                before,
                new EffectOutcome("mana", "gear_mana", mana) { RawAmount = actor.Traits.ManaRegen },
                Turn
            );
            Record(produced, FightEventType.ManaRestored, actor, actor, mana, "Regeneration");
        }
    }

    private void Heal(
        Fighter actor,
        Fighter target,
        int potential,
        string label,
        List<FightEvent> produced,
        int? sourceEffectSeq = null,
        string? code = null
    )
    {
        var before = EffectState.Of(target);
        potential = Boost(potential, target.Traits.HealingReceived);
        int healed = target.Heal(potential);
        History?.Observe(
            target,
            before,
            new EffectOutcome(
                "heal",
                code ?? (sourceEffectSeq.HasValue ? "regen_hp" : "restore_hp"),
                healed
            )
            {
                HealPotential = potential,
                RawAmount = potential,
            },
            Turn,
            sourceEffectSeq
        );
        Record(produced, FightEventType.Healed, actor, target, healed, label);
    }

    private void Defend(Fighter actor, List<FightEvent> produced, string? label = null)
    {
        var before = EffectState.Of(actor);
        actor.StartDefending();
        History?.Observe(actor, before, new EffectOutcome("defend", "guard"), Turn);
        Record(produced, FightEventType.Defended, actor, actor, label: label);
    }

    private void Resolve(Fighter actor, FightAction action, List<FightEvent> produced, IDice dice)
    {
        switch (action.Type)
        {
            case FightActionType.Attack:
                Fighter target = Find(action.TargetId!.Value)!;
                Record(produced, FightEventType.Attacked, actor, target);
                Trigger(actor, PowerTrigger.Attack, produced, dice, target);
                _damageBonus += ConsumeBonus(actor, PowerOperation.NextAttack);
                Strike(
                    actor,
                    target,
                    100,
                    produced,
                    dice,
                    aim: ConsumeBonus(actor, PowerOperation.UnhurtAccuracy)
                );
                ConsumeAim(actor);
                break;

            case FightActionType.Ability:
                UseAbility(actor, action, produced, dice);
                break;

            case FightActionType.Defend:
                Defend(actor, produced);
                Trigger(actor, PowerTrigger.Defend, produced, dice);
                break;

            case FightActionType.Pass:
                Record(produced, FightEventType.Passed, actor, null);
                break;
        }

        CheckEnd(produced);
    }

    private void UseAbility(
        Fighter actor,
        FightAction action,
        List<FightEvent> produced,
        IDice dice
    )
    {
        FighterAbility ability = actor.Abilities.First(a =>
            string.Equals(a.Code, action.AbilityCode, StringComparison.Ordinal)
        );
        if (
            actor.CurrentMana * 4 < actor.MaxMana
            && actor.InitialState.Abilities.First(a => a.Code == ability.Code).ManaCost > 1
        )
            Trigger(actor, PowerTrigger.Cast, produced, dice);
        actor.SpendMana(ability.ManaCost);
        bool offensive = ability.Target is AbilityTarget.SingleEnemy or AbilityTarget.AllEnemies;

        switch (ability.Target)
        {
            case AbilityTarget.SingleEnemy:
                Fighter enemy = Find(action.TargetId!.Value)!;
                Record(
                    produced,
                    FightEventType.AbilityUsed,
                    actor,
                    enemy,
                    ability.ManaCost,
                    ability.Name
                );
                if (actor.Traits.SpellCaster)
                    Trigger(actor, PowerTrigger.SpellCast, produced, dice);
                Strike(actor, enemy, ability.Power, produced, dice, actor.Traits.SpellCaster);
                break;

            case AbilityTarget.AllEnemies:
                Record(
                    produced,
                    FightEventType.AbilityUsed,
                    actor,
                    null,
                    ability.ManaCost,
                    ability.Name
                );
                if (actor.Traits.SpellCaster)
                    Trigger(actor, PowerTrigger.SpellCast, produced, dice);
                foreach (Fighter monster in Standing(FighterType.Monster))
                {
                    if (actor.IsKnockedOut)
                        break;
                    if (monster.IsKnockedOut)
                        continue;
                    Strike(actor, monster, ability.Power, produced, dice, actor.Traits.SpellCaster);
                }

                break;

            case AbilityTarget.SingleAlly:
                Fighter ally = Find(action.TargetId!.Value)!;
                int priorHp = ally.CurrentHp;
                Record(
                    produced,
                    FightEventType.AbilityUsed,
                    actor,
                    ally,
                    ability.ManaCost,
                    ability.Name
                );
                Heal(
                    actor,
                    ally,
                    Boost(ally.MaxHp * ability.Power / 100, actor.Traits.HealingPower),
                    ability.Name,
                    produced
                );
                if (ally.CurrentHp > priorHp)
                    Trigger(actor, PowerTrigger.Heal, produced, dice, ally);
                break;

            case AbilityTarget.Self:
                Record(
                    produced,
                    FightEventType.AbilityUsed,
                    actor,
                    actor,
                    ability.ManaCost,
                    ability.Name
                );
                Defend(actor, produced, ability.Name);
                break;
        }
        if (offensive)
            ConsumeAim(actor);
        if (ability.ManaCost > 0)
            Trigger(actor, PowerTrigger.ManaSpent, produced, dice, value: ability.ManaCost);
    }

    private void Strike(
        Fighter attacker,
        Fighter target,
        int powerPercent,
        List<FightEvent> produced,
        IDice dice,
        bool spell = false,
        int aim = 0
    )
    {
        var before = EffectState.Of(target);
        if (dice.Chance(MissChance(attacker, target, aim)))
        {
            History?.Observe(
                target,
                before,
                new EffectOutcome("damage", "strike") { Dodged = true },
                Turn
            );
            Record(produced, FightEventType.Missed, attacker, target);
            Trigger(target, PowerTrigger.Dodge, produced, dice, attacker);
            return;
        }

        bool magical = spell || attacker.Traits.MagicalWeapon;
        int defense = target.Defense;
        defense = magical
            ? defense + target.Traits.MagicResistance
            : Math.Max(0, defense - attacker.Traits.Penetration);
        int power = attacker.AttackPower(spell, executing: HpPercent(target) <= 30);
        var (damage, raw) = RollDamage(
            Boost(power, Math.Min(_damageBonus, 50)),
            defense,
            powerPercent,
            dice
        );
        bool isCritical = dice.Chance(attacker.CriticalChance);
        if (isCritical)
        {
            Trigger(attacker, PowerTrigger.CriticalStrike, produced, dice, target);
            int bonus = ConsumeBonus(attacker, PowerOperation.CriticalBoost);
            damage = Boost(damage * attacker.Traits.CritDamage / 100, bonus);
            raw = Boost(raw * attacker.Traits.CritDamage / 100, bonus);
        }
        bool blocked = target.Traits.BlockChance > 0 && dice.Chance(target.Traits.BlockChance);
        if (blocked)
            damage = Math.Max(1, damage * (100 - target.Traits.BlockPower) / 100);
        int beforeGuard = damage;

        if (target.IsDefending)
        {
            damage = Math.Max(1, damage * DefendingDamagePercent / 100);
        }

        int lost = Incoming(target, damage, produced, dice);
        History?.Observe(
            target,
            before,
            new EffectOutcome("damage", "strike", lost)
            {
                Critical = isCritical,
                RawAmount = raw,
                BeforeGuard = beforeGuard,
                AfterDefense = damage,
            },
            Turn
        );
        Record(
            produced,
            FightEventType.Damaged,
            attacker,
            target,
            lost,
            blocked ? "Block" : null,
            critical: isCritical
        );
        if (target.IsKnockedOut)
        {
            Record(produced, FightEventType.KnockedOut, attacker, target);
        }
        else if (
            target.IsHero
            && !attacker.IsHero
            && magical
            && isCritical
            && !blocked
            && !target.IsDefending
            && (target.Traits.StatusResistance == 0 || !dice.Chance(target.Traits.StatusResistance))
        )
        {
            target.Weaken();
        }
        // Secondary effects only use actual HP lost and never trigger another strike.
        int missing = attacker.MaxHp - attacker.CurrentHp;
        int drain = lost * attacker.Traits.LifeSteal / 100;
        if (drain > 0 && attacker.CurrentHp < attacker.MaxHp)
            Heal(attacker, attacker, drain, "Life steal", produced, code: "life_steal");
        if (drain > 0)
            Trigger(
                attacker,
                PowerTrigger.LifeSteal,
                produced,
                dice,
                target,
                Math.Max(0, Boost(drain, attacker.Traits.HealingReceived) - missing)
            );
        if (!target.IsKnockedOut && target.Traits.Thorns > 0 && lost > 0)
        {
            var prior = EffectState.Of(attacker);
            int guardBonus = target.IsDefending
                ? target
                    .Traits.Gear?.Powers.Where(p =>
                        p.Operation == PowerOperation.GuardThorns && p.RemainingTurns > 0
                    )
                    .Sum(p => p.Amount)
                    ?? 0
                : 0;
            int reflected = Math.Max(
                1,
                lost * Math.Min(30, target.Traits.Thorns + guardBonus) / 100
            );
            bool thornCrit =
                target.Traits.Gear?.Powers.Any(p => p.Operation == PowerOperation.ThornCritical)
                    == true
                && dice.Chance(target.CriticalChance);
            if (thornCrit)
            {
                Trigger(target, PowerTrigger.Thorns, produced, dice, attacker);
                reflected = reflected * target.Traits.CritDamage / 100;
            }
            int taken = Incoming(attacker, reflected, produced, dice);
            History?.Observe(
                attacker,
                prior,
                new EffectOutcome("damage", "thorns", taken)
                {
                    Critical = thornCrit,
                    RawAmount = reflected,
                    BeforeGuard = reflected,
                    AfterDefense = reflected,
                },
                Turn
            );
            Record(
                produced,
                FightEventType.Damaged,
                target,
                attacker,
                taken,
                "Thorns",
                critical: thornCrit
            );
            if (attacker.IsKnockedOut)
                Record(produced, FightEventType.KnockedOut, target, attacker);
        }
        if (lost > 0)
        {
            Trigger(attacker, PowerTrigger.Hit, produced, dice, target, lost);
            if (isCritical)
                Trigger(attacker, PowerTrigger.Critical, produced, dice, target, lost);
            if (target.IsKnockedOut)
                Trigger(attacker, PowerTrigger.Kill, produced, dice, target, lost);
            Trigger(target, PowerTrigger.DamageTaken, produced, dice, attacker, lost);
            if (HpPercent(target) < 30)
                Trigger(target, PowerTrigger.LowHp, produced, dice, attacker);
        }
        if (blocked)
            Trigger(target, PowerTrigger.Block, produced, dice, attacker);
    }

    /// <summary>Moves to the next fighter still standing, playing the monsters on the way.</summary>
    private void AdvanceTurn(List<FightEvent> produced, IDice dice, DateTimeOffset now)
    {
        TurnDeadline = null;
        while (!IsOver)
        {
            Fighter next = NextInOrder();
            Turn++;
            if (History is not null)
                History.TurnStartedAt = now;
            ActiveFighterId = next.FighterId;
            next.StopDefending();
            Record(produced, FightEventType.TurnStarted, next, null);

            if (next.IsHero)
            {
                StartHeroTurn(next, produced, dice);
                foreach (FighterEffect effect in next.TickItemEffects())
                {
                    if (effect.ItemEffect is { Kind: ItemEffectKind.RegenHp } regeneration)
                    {
                        Heal(
                            next,
                            next,
                            regeneration.Amount(next.MaxHp),
                            effect.Name,
                            produced,
                            effect.SourceEffectSeq ?? 0
                        );
                    }
                }

                TurnDeadline = now.AddSeconds(TurnSecondsFor(next));
                return;
            }

            // The same turn boundary expires Weaken on monsters and heroes.
            if (next.Effects.Count > 0)
                _ = next.TickItemEffects().ToArray();
            PlayMonster(next, produced, dice);
            EndAction(next);
            CheckEnd(produced);
        }

        Finish(now);
    }

    private int TurnSecondsFor(Fighter hero)
    {
        int halved = TurnDurationSeconds >> Math.Min(hero.ConsecutiveTimeouts, 16);
        return Math.Max(1, Math.Min(TurnDurationSeconds, Math.Max(MinTurnSeconds, halved)));
    }

    private void Finish(DateTimeOffset now)
    {
        ActiveFighterId = null;
        TurnDeadline = null;
        EndedAt ??= now;
    }

    private Fighter NextInOrder()
    {
        while (true)
        {
            if (RoundIndex >= _roundOrder.Count)
            {
                StartRound();
            }

            Fighter candidate = Find(_roundOrder[RoundIndex++])!;
            if (!candidate.IsKnockedOut)
            {
                return candidate;
            }
        }
    }

    private void StartRound()
    {
        Round++;
        RoundIndex = 0;
        _roundOrder.Clear();
        _roundOrder.AddRange(
            _fighters
                .Select((fighter, index) => (fighter, index))
                .Where(entry => !entry.fighter.IsKnockedOut)
                .OrderByDescending(entry =>
                    entry.fighter.Stats.Speed + entry.fighter.Traits.Initiative
                )
                .ThenBy(entry => entry.fighter.IsHero ? 0 : 1)
                .ThenBy(entry => entry.index)
                .Select(entry => entry.fighter.FighterId)
        );
    }

    /// <summary>A monster strikes a hero still standing.</summary>
    private void PlayMonster(Fighter monster, List<FightEvent> produced, IDice dice)
    {
        Fighter target = ChooseTarget(dice);
        History?.Act(
            new FightAction(
                Guid.NewGuid(),
                monster.FighterId,
                FightActionType.Attack,
                target.FighterId
            ),
            monster,
            Turn,
            History.TurnStartedAt,
            automatic: true
        );
        Record(produced, FightEventType.Attacked, monster, target);
        Strike(monster, target, 100, produced, dice);
    }

    /// <summary>
    /// Often the hero with the smallest share of its hit points left (any of them on a tie),
    /// otherwise any hero: nobody can count on the order of the blows.
    /// </summary>
    private Fighter ChooseTarget(IDice dice)
    {
        List<Fighter> heroes = Standing(FighterType.Hero);
        if (heroes.Count > 1 && dice.Chance(FocusWeakestPercent))
        {
            int lowest = heroes.Min(HpPercent);
            heroes = heroes.FindAll(hero => HpPercent(hero) == lowest);
        }

        return dice.Pick(heroes);
    }

    private static int HpPercent(Fighter fighter) => fighter.CurrentHp * 100 / fighter.MaxHp;

    private void CheckEnd(List<FightEvent> produced)
    {
        if (Standing(FighterType.Monster).Count == 0)
        {
            Result = CombatResult.Victory;
            Status = CombatStatus.Completed;
            Record(produced, FightEventType.Victory, null, null);
        }
        else if (Standing(FighterType.Hero).Count == 0)
        {
            Result = CombatResult.Defeat;
            Status = CombatStatus.Completed;
            Record(produced, FightEventType.Defeat, null, null);
        }
    }

    private List<Fighter> Standing(FighterType side) =>
        _fighters.Where(fighter => fighter.Type == side && !fighter.IsKnockedOut).ToList();

    private void Record(
        List<FightEvent> produced,
        FightEventType type,
        Fighter? actor,
        Fighter? target,
        int amount = 0,
        string? label = null,
        bool critical = false
    )
    {
        var fightEvent = new FightEvent(
            _events.Count + 1,
            Turn,
            type,
            actor?.FighterId,
            target?.FighterId,
            amount,
            label,
            critical
        );
        _events.Add(fightEvent);
        produced.Add(fightEvent);
    }

    private FightRuleViolationException Refuse(string reason) => new(CombatId, reason);

    private static void EnsureIdentifiers(
        Guid combatId,
        Guid sessionId,
        Guid encounterId,
        Guid commandId
    )
    {
        if (combatId == Guid.Empty)
        {
            throw new ArgumentException("The combat identifier is required.", nameof(combatId));
        }

        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException("The session identifier is required.", nameof(sessionId));
        }

        if (encounterId == Guid.Empty)
        {
            throw new ArgumentException(
                "The encounter identifier is required.",
                nameof(encounterId)
            );
        }

        if (commandId == Guid.Empty)
        {
            throw new ArgumentException("The command identifier is required.", nameof(commandId));
        }
    }
}

/// <summary>Where the encounter happened in the dungeon, and who watches it from there.</summary>
/// <param name="SpectatorPlayerIds">Players whose hero is knocked out; null: nobody.</param>
public sealed record CombatContext(
    Guid RunId,
    int Floor,
    int RoomId,
    IReadOnlyList<Guid>? SpectatorPlayerIds = null,
    string? RoomKey = null
)
{
    public static CombatContext None { get; } = new(Guid.Empty, 1, 0);
}

/// <summary>Range of events a hero command produced, to replay it without a second effect.</summary>
public sealed record ProcessedCommand(int FirstSequence, int LastSequence);

/// <summary>Persisted progress of a combat, used to rehydrate it.</summary>
public sealed record CombatProgress(
    CombatContext Context,
    CombatResult? Result,
    int Round,
    int Turn,
    int RoundIndex,
    IReadOnlyList<Guid> RoundOrder,
    Guid? ActiveFighterId,
    DateTimeOffset? TurnDeadline,
    int TurnDurationSeconds,
    DateTimeOffset? EndedAt,
    DateTimeOffset? ResultReportedAt,
    IReadOnlyList<FightEvent> Events,
    IReadOnlyDictionary<Guid, ProcessedCommand> ProcessedCommands,
    CombatHistory? History = null
)
{
    public static CombatProgress Empty { get; } =
        new(
            CombatContext.None,
            null,
            0,
            0,
            0,
            [],
            null,
            null,
            0,
            null,
            null,
            [],
            new Dictionary<Guid, ProcessedCommand>()
        );
}
