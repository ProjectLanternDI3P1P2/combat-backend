# Preuves de combat

Le lot `combat.evidence-batch.v1` est un `GameEventEnvelope` dont le champ 40
`typed_evidence` contient le run, le combat et une suite de `EvidenceRecord`. Le premier
héros sert d’index. Chaque action et chaque effet désignent leurs véritables
combattants. Les noms, l’apparence et les autorisations de spectateur restent
hors du lot. C05 et le lot de preuves ont chacun un
identifiant de message stable. Le `causation_id` du lot désigne C05.

## Lecture des flux

Le type Protobuf de chaque ligne désigne son flux. La ligne porte `run_id`, `combat_id`, `occurred_at` en UTC et
`stream_seq`, numéroté à partir de 1 par combat et par flux. Les champs
facultatifs inconnus sont absents. Les zéros et les booléens faux sont explicites.

| Flux | Granularité | Données et rapprochements |
| --- | --- | --- |
| C01 | Une ouverture | Salle, étage, rencontre, `ruleset_version`, `is_simulated` et `fighters`. Chaque entrée conserve ses PV et mana initiaux, ses maximums, son niveau et son `fighter_id`. Un héros indique ses identifiants de héros et de propriétaire. Un monstre indique son élément Dungeon, son instance, sa définition et son rang. |
| C07 | Une action appliquée | `action_seq` suit l’ordre serveur, monstres et passes automatiques compris. `origin` vaut `human`, `monster` ou `timeout`. Chaque action automatique reçoit un identifiant à son enregistrement. Un rejeu ou un refus n’ajoute aucune action. |
| C02 | Une compétence | Même commande et même `action_seq` que C07. `skill_id` dérive de `skill:<code>`. `skill_version` est une empreinte stable du code, du mode de ciblage effectif, de la puissance et du coût en mana. La catégorie décrit la branche du moteur qui résout la compétence. Le coût en mana se compte une seule fois par commande. |
| C04 | Un usage appliqué | `use_id`, `action_id` et `command_id` désignent la même commande. L’appel R17 transmet aussi le combat et le propriétaire. Combat applique une unité après confirmation. `occurred_at` conserve l’heure logique de résolution. `applied_at` vient du débit Reward R07, `confirmed_at` de la réception de la réponse par Combat. Un ancien reçu sans heure laisse `applied_at` absent. Rapprocher les deux flux sur `use_id` avant tout cumul. |
| C08 | Un effet sur une cible | `effect_seq` ordonne les résolutions. Les identifiants de source et cible peuvent coïncider pour un soin personnel. Un effet périodique garde le `source_effect_seq` de son application initiale et l’action de son auteur. |
| C09 | Un tour de héros | `turn_seq` suit les tours globaux, `stream_seq` uniquement ceux des héros. `command_received_at` est l’heure serveur avant lecture du combat. Une expiration produit une seule passe automatique, sans heure de commande. |
| C10 | Une clôture | La révision 1 contient les effectifs et les bornes par flux, avec des bornes égales à zéro pour un flux vide. `fighter_count` compte les combattants du tableau C01. |

Le type, les identifiants et les attributs des acteurs proviennent de l’état
persisté à la création. La clé de salle de Dungeon est `f<étage>/r<numéro>`
ou `f<étage>/corridor`, sur un étage numéroté dès 1. Pour un ancien client,
l’identifiant numérique de salle est repris tel quel, y compris zéro. Le
GUID partagé correspond aux seize premiers octets du SHA-256 de
`<run_id>:<room_key>` encodé en UTF-8 et interprété par le constructeur
`Guid` de .NET.

## Interprétation et contrôles

- Un coup esquivé donne une résolution `dodged` de montant zéro. Aucun tirage
  critique ou de dégâts supplémentaire n’est effectué.
- Pour un coup réussi, `raw_amount` précède la mitigation, `before_guard`
  inclut la défense passive, `after_defense` inclut aussi la garde. Le montant
  effectif est plafonné par les PV restants. Le drapeau `defending` décrit la
  cible avant le coup, y compris lors d’un KO.
- Pour un soin, `heal_potential` mesure le potentiel entier et `amount` les
  PV réellement rendus. À 95 PV sur 100, un soin de 20 rend 5 et perd 15.
  La régénération est actuellement le seul effet périodique qui modifie les PV.
- Une clôture incomplète ou un trou de séquence suspend les métriques du flux
  concerné. Ni le lot ni ses lignes ne donnent directement de points de boss.
  Les preuves D04, R18 en cas de victoire réelle et C05 gardent cette fonction.

Les tests d’intégration utilisent `COMBAT_TEST_DATABASE_CONNECTION` et
`COMBAT_TEST_RABBITMQ_CONNECTION`. Ils vérifient le rechargement au milieu
d’un combat, les cibles multiples, le rejeu, la perte avant le premier tour
d’un héros et la reprise de publication après un défaut de routage.

## Lot D · Référentiel du bestiaire

La migration `PublishBestiary` prend un premier instantané des définitions effectivement présentes. La version 1 des anciens C05 reste sans dénominateur historique. À partir de 2, la version est celle en vigueur au démarrage du combat, y compris si sa validation arrive après une nouvelle publication. Les versions se suivent dans l’ordre de `valid_from` en UTC. Une suppression du dernier monstre ferme la version précédente et laisse le taux de collection indéfini.

Les changements d’identifiant, de classe et de population dans `MonsterDefinitions` déclenchent un instantané à la fin de la transaction. Un import groupé ne publie que son résultat final. Par défaut, seuls `Ordinary` et `Boss` sont accessibles, conformément aux rencontres effectivement générées par Dungeon. Les définitions `SubBoss` restent visibles et inaccessibles. La table `combat_generated_roles(role, enabled)`, vide après migration, versionne les dérogations à ces règles. N’y inscrire `('SubBoss', true)` que lorsque Dungeon génère ce rôle. Supprimer une dérogation rétablit la règle par défaut. L’instantané contient les types jamais rencontrés. Le nom et le réglage de la puissance ne changent pas le dénominateur.

Le worker publie `combat.bestiary-published.v1` sur `combat.events`, en Protobuf, avec `typed_context` au champ 41. Le message C11 contient `version`, `valid_from` et `monsters`. Chaque entrée donne `monster_type_id`, `rank`, `eligibility` et `accessible`. Les confirmations du broker, les identifiants stables et les verrous sur les versions en attente permettent un rejeu sans changer la date ou le message. Si le catalogue ne change pas, aucune nouvelle version n’est publiée.

## Contrôles de clôture et attribution

Le moteur fige `CombatInstance.RulesetVersion` au démarrage. Toute modification des règles de résolution ou du choix de cible doit incrémenter cette version. Les historiques sans version restent incomplets. Combat conserve la provenance des données de secours de Player et de Reward dans son état initial. C06 transmet à Dungeon le début et la provenance, y compris si le combat se termine avant la réponse à sa création. L’acceptation D04 doit concorder avec les PV, le mana, l’heure, les participants et les ennemis vaincus lorsqu’ils sont présents. Les anciennes acceptations sans ces champs restent lisibles.

C10 compare la séquence des effets au journal des événements du moteur et aux effets prévus par les objets, y compris ceux sans animation. Le contrôle rejoue les variations de PV et de mana depuis C01, vérifie les cibles des attaques de zone, les sources périodiques et les états finaux. `expected_effect_count` provient de ces sources indépendantes du nombre de C08. Un écart rend `effects_verified` et `complete` faux, même si les PV sont remontés au maximum. Le résultat C05 conserve sa propre preuve.

Reward traite D04 pour distribuer le butin ennemi via `GrantEnemyLoot`. Combat envoie le résultat à Dungeon et attend R18 pour confirmer une victoire réelle. Il ne distribue aucun second gain.

Une victoire simulée ne donne droit à aucune récompense. Combat vérifie puis acquitte D04 sans créer de ligne en attente de R18 et sans publier C05 ni le lot C01–C10. La provenance locale protège également les combats simulés dont le D04 historique ne porte aucun marqueur. Un R18 inattendu est rejeté. Une défaite simulée ne requiert aucune confirmation de Reward. Ses messages C01 et C05 portent `is_simulated=true` pour permettre leur exclusion.

Dungeon sérialise l’acceptation d’un résultat avec l’abandon collectif. Un rapport encore inédit à la clôture reçoit le statut terminal, sans création de D04. Les preuves acceptées avant la clôture conservent leurs identifiants et restent publiables après celle-ci.

## Déploiement et reprise

Les types proviennent de `Combat.Contracts`, `Dungeon.Contracts`, `Reward.Contracts`, `Player.Contracts` et `Leaderboard.Contracts`. Le consommateur Leaderboard doit reconnaître les champs 40 et 41 avant activation. Les anciens messages déjà scellés peuvent être rejoués avec leurs champs historiques 38 et 39. Les nouvelles preuves sont directement construites avec les classes Protobuf.

Activer `RabbitMq:ConsumeCombatProofs` pour D04/R18 et C05, puis `PublishEvidence` et `PublishBestiary` après installation des liaisons de routage. Configurer une file de rejet durable sur chaque file d’entrée via la politique RabbitMQ et une alerte sur les rejets et l’âge des preuves non publiées. Un message incohérent est rejeté sans remise immédiate en file. Après diagnostic, rejouer la preuve corrigée avec son identifiant sur l’entrée Combat concernée, sans relancer les crédits.

`RabbitMq:EvidenceBatchBytes` vise 256 Kio par défaut, entre 2 et 256 Kio. Une ligne indivisible peut dépasser la cible. Chaque partie a son propre identifiant et conserve la causalité C05. L’outbox enregistre toutes les parties en même temps que C05. Le worker publie d’abord C05, puis les parties par ordre croissant, et enfin celle contenant C10. Le verrou sur le combat et la confirmation du broker permettent un rejeu du même message après une interruption. Surveiller les lignes sans `published_at` de `combat_evidence_parts`, les dates de publication de `CombatProofs` et les versions en attente de `combat_bestiary`. Vider la file de publication avant un retour de migration. La migration refuse ce retour si des parties intermédiaires sont en attente.
