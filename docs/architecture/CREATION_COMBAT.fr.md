# Création d'un combat (US11)

> US11 — Combat crée un combat entre le héros et les monstres générés, afin de
> démarrer l'affrontement.

## Déclenchement

Dungeon détecte un contact entre le héros et un pack de 1 à N mobs (ou le boss)
et demande la création du combat par le gRPC interne `CombatService/CreateCombat`
(`Combat.Contracts/Protos/combat_combat_v1.proto`, champs ajoutés de façon
additive, ADR-GLOB-007) :

| Champ | Rôle |
|---|---|
| `session_id`, `encounter_id`, `command_id` | Session, rencontre (= clé d'idempotence côté Dungeon), commande. Une rencontre ne crée jamais deux combats. |
| `encounter_type` | `ENEMY` (collision) ou `BOSS`. |
| `run_id`, `floor` (1-basé), `room_id` | Où a eu lieu la rencontre. |
| `participants[]` | Héros du groupe (`hero_id`), **le joueur qui le possède (`player_id`, obligatoire)** et, s'ils sont connus, les PV/mana qu'il leur reste dans la run (`current_hp`, `current_mana`). |
| `monsters[]` | Un élément par mob engagé : `element_id` (id du mob Dungeon) et `is_boss`. |
| `dungeon_level` | Niveau de donjon de la run (1-basé, optionnel) : Player l'augmente après chaque donjon gagné. NG+ = `dungeon_level` − 1. Absent : 1 ; inférieur à 1 : refusé. |

Les mobs Dungeon (`zombie`, `bat`, `goblin`, `mage`) ne décrivent **qu'un
déplacement**. Combat choisit le monstre : une `MonsterDefinition` de la classe
`Ordinary` (ou `Boss`), tirée de façon **déterministe** à partir de
`element_id`. Le même mob devient donc toujours le même monstre.

Réponse : `combat_id`, `run_id`, le statut (`active` / `finished`) et l'état de
combat initial de chaque participant (avec `class_code`, `sprite_key`,
`is_boss`).

## Déroulé

1. **Idempotence** : le combat est cherché par `command_id`, puis par
   `encounter_id`. Un combat existant est renvoyé tel quel ; même clé avec un
   autre pack → `IdempotencyKeyReuseException` (`AlreadyExists`).
2. **Héros** : chaque participant est initialisé avec les données **réelles** de
   Player (`GetCombatantSnapshot` : stats, compétences, apparence). Les PV/mana
   envoyés par Dungeon remplacent ceux de Player. Player indisponible →
   `Unavailable` : aucun combat, Dungeon réessaiera avec la même clé. Aucun mock
   n'est servi au runtime. L'équipement vient de Rewards et donne les
   [statistiques effectives](DONNEES_HEROS_COMBAT.fr.md#statistiques-effectives-us22).
3. **Monstres** : statistiques de la définition, ajustées par étage, NG+ et
   taille du groupe (`MonsterStatsCalculator`). PV, attaque, défense et vitesse :
   base × (1 + 7 % × (étage − 1)) × (1 + 20 % × NG+) × multiplicateur de groupe,
   arrondi à l'entier le plus proche (0,5 vers le haut), au moins 1. Les
   pourcentages sont les options `MonsterGeneration:FloorStatPercent` (7) et
   `MonsterGeneration:NewGamePlusStatPercent` (20). Exemple, Cave Goblin
   (22, 12, 6, 9), seul : étage 4 NG+ 0 → 27, 15, 7, 11 ; étage 4 NG+ 1 → 32,
   17, 9, 13. La génération unitaire de monstre (`GenerateMonster`) applique la
   même règle avec NG+ 0.
4. **Démarrage** : le moteur ouvre le premier tour (les monstres plus rapides
   jouent d'abord), avec une échéance serveur pour le tour du héros.
5. **Persistance** : combat, participants, tours, journal d'événements et
   commandes traitées dans la même transaction.

## Déroulement du combat (CombatHub)

Le gameplay passe par SignalR `/hubs/combats` (ADR-GLOB-010) :
`JoinCombat { combatId }`, `SubmitAction { commandId, combatId, actorId, type,
targetId?, abilityCode? }` (`attack`, `ability`, `defend`, `pass`),
`PassTurn`, événement `CombatStateChanged`. Chaque appel répond un
`CombatCommandResult` (`accepted`, `error`, `snapshot`, `events` de la commande).
Chaque participant du snapshot porte ses effets actifs, `effects[] { id, name, kind,
remainingTurns? }` (`Buff`, `Debuff`, `StatusEffect`).
Ses `attack`, `defense` et `speed` sont les valeurs effectives, équipement et potions
compris. `baseStats { attack, defense, speed }` donne les valeurs de départ et
`bonuses[] { source, stat, type, value }` ce que l'équipement y ajoute.
`criticalChance` est sa chance de coup critique, en pourcentage. `dodgeChance` est la chance,
en pourcentage, que le coup du héros actif manque ce monstre ; il vaut `null` pour un héros, un
participant hors combat ou quand aucun héros n'est actif.
`JoinCombat` renvoie l'état à l'appelant et envoie le même état aux autres clients
de la room par `CombatStateChanged`.

**Autorisation** (ADR-GLOB-014). Le hub résout l'`X-User-Id` de la connexion en
identifiant Player (`PlayerIdentityService/ResolvePlayerId`), une fois par connexion.
`JoinCombat` n'est accepté que d'un joueur qui possède au moins un héros du combat.
`SubmitAction` et `PassTurn` ne sont acceptés que pour un `actorId` qui est un héros
possédé par ce joueur ; un monstre, un identifiant inconnu ou le héros d'un autre
joueur donnent la même réponse. Une identité absente ou inconnue est refusée de la
même façon. Le refus est `accepted: false` avec le code **`forbidden`** et le message
« You cannot play in this combat. » ; il ne change rien et n'ajoute personne à la room.
Player indisponible : `internal`, rien n'est joué. Le propriétaire d'un héros est
enregistré à la création du combat (`CombatFighterOwnerPlayerId`) ; un combat créé
avant cette évolution n'a pas de propriétaire et personne ne peut le rejoindre.
Le moteur reprend les règles de la boucle de combat : initiative par vitesse,
une action par tour, tours des monstres joués par le serveur, esquive,
critique (10 % pour un héros, chance propre à chaque monstre, x1,5), défense (-50 %). Il n'y a pas de fuite : un combat se termine par une victoire
ou une défaite, et une demande de fuite est refusée sans rien modifier.
Le timer est **actif** (ADR-GLOB-014) : un worker (`ActiveTurnTimerWorker`, sur chaque instance, toutes les `Combat:TimerTickSeconds`, 1 s) cherche les combats dont l'échéance est passée, passe le tour du héros, enregistre, diffuse `CombatStateChanged` à la room et, si le combat est fini, le rapporte à Dungeon. Deux instances peuvent viser le même combat : la version de ligne (`xmin`) laisse passer l'une, l'autre l'abandonne, et un tour déjà passé n'est plus en retard. Un joueur absent ne bloque donc plus personne. `JoinCombat` et chaque commande passent encore les tours en retard avant tout, comme filet de sécurité.

**Durée d'un tour.** 60 secondes par défaut (`Combat:TurnDurationSeconds`). Chaque tour d'un héros passé par l'horloge divise par deux le tour suivant **de ce héros** : 60, 30, 15, puis 10 secondes, qui est le minimum (jamais au-dessus de la durée de base). Une action du joueur remet son tour à la durée de base. Le compteur (`ConsecutiveTimeouts`) est enregistré avec le combattant. `turnDurationSeconds` du snapshot est la durée du tour en cours, `turnDeadline` son échéance UTC : le client dessine son compte à rebours avec ces deux valeurs. `Combat:ActiveTimerEnabled` à `false` coupe le worker.

À la fin, Combat rapporte l'issue à Dungeon (`DungeonCombatService/
ReportCombatResult`, `command_id` = `combat_id`) hors transaction. Un échec
laisse le rapport en attente ; `PendingCombatReportsWorker` le relance.

## Règles métier

- Un combat possède au moins un héros et au moins un monstre.
- Le `combat_id` est un GUID généré par Combat.
- Un participant apparaît une seule fois dans un combat.
- L'état initial d'un participant est immuable ; l'état courant évolue pendant
  le combat sans jamais être renvoyé à Player ou Rewards.
- PV et mana restent compris entre 0 et leur maximum. À 0 PV, le participant
  passe `KnockedOut` et ne peut plus agir.
- Un `command_id` ou un `encounter_id` déjà connu renvoie le combat existant
  au lieu d'en créer un second.

## Modèle de données

| Table | Contenu |
|---|---|
| `CombatInstances` | Identifiants, rencontre, run, étage, statut, résultat, tour/manche, ordre d'initiative, acteur et échéance du tour, journal d'événements, commandes traitées, date du rapport à Dungeon, version de ligne (`xmin`) |
| `CombatFighters` | Identité, ordre, état courant (PV, mana, statistiques, défense), état initial, statistiques de base et modificateurs de l'équipement, capacités (code, coût, puissance), objets, effets, visuel (codes) |

`CombatCommandId` et `CombatEncounterId` sont uniques en base. Deux commandes
concurrentes sur un même combat : la seconde est refusée (`conflict`).

## Erreurs

| Exception | HTTP | gRPC |
|---|---:|---|
| `HeroNotFoundException` | 404 | `NotFound` |
| `ExternalServiceUnavailableException` | 503 | `Unavailable` |
| `InvalidCombatEncounterException` | 422 | `FailedPrecondition` |
| `IdempotencyKeyReuseException` | 409 | `AlreadyExists` |
| `ValidationException` (0 monstre, doublon, étage…) | 422 | `InvalidArgument` |

## Tester la création d'un combat

### Avec la stack Docker

```bash
docker compose up -d --build
```

L'API écoute sur `http://localhost:8080`, le gRPC interne sur
`http://localhost:8081`, PostgreSQL sur `5433` et RabbitMQ sur `15672`.

```bash
# Un combat BOSS (E = id de la rencontre)
E=$(uuidgen)
grpcurl -plaintext \
  -import-path Combat.Contracts/Protos \
  -proto combat_combat_v1.proto \
  -d "{\"session_id\":\"$(uuidgen)\",\"encounter_id\":\"$E\",\"command_id\":\"$E\",\"encounter_type\":\"ENCOUNTER_TYPE_BOSS\",\"run_id\":\"$(uuidgen)\",\"floor\":1,\"participants\":[{\"hero_id\":\"00000000-0000-0000-0000-000000000101\"}],\"monsters\":[{\"element_id\":\"$(uuidgen)\",\"is_boss\":true}]}" \
  localhost:8081 combat.v1.CombatService/CreateCombat
```

Types utilisés par Dungeon : `ENCOUNTER_TYPE_ENEMY` et `ENCOUNTER_TYPE_BOSS`.
Le héros doit exister dans Player (ici le guerrier de démonstration).

La réponse contient le `combatId`, le statut et l'état de combat initial de
chaque participant. Rejouer la même commande renvoie le même `combatId` ;
réutiliser un `commandId` avec d'autres paramètres renvoie `AlreadyExists`.

```bash
# Vérifier la persistance
docker compose exec -T postgres psql -U combat -d combat \
  -c 'SELECT "CombatId", "CombatEncounterType", "CombatStatus" FROM "CombatInstances";'
```

### Sans Docker

```bash
dotnet run --project Combat.Presentation/Combat.Presentation.csproj
```

L'application applique les migrations et les données de démonstration au
démarrage en `Development`. Elle a besoin d'un PostgreSQL reachable, configuré
dans `ConnectionStrings:DefaultConnection`.

### Tests automatisés

```bash
# Les tests d'intégration créent leur base et la suppriment à la fin.
COMBAT_TEST_DATABASE_CONNECTION="Host=localhost;Port=5433;Database=combat;Username=combat" \
  dotnet test --solution Combat.Presentation.slnx
```

Les tests couvrent le domaine, le cas d'usage, la persistance et le point
d'entrée gRPC.
