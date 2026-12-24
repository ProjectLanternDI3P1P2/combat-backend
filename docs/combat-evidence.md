# Preuves de combat

Le lot `combat.evidence-batch.v1` est un `GameEventEnvelope` dont le champ 38
contient le run, le combat et un tableau JSON dans `records_json`. Le premier
héros sert d’index. Chaque action et chaque effet désignent leurs véritables
combattants. Les noms, l’apparence et les autorisations de spectateur restent
hors du lot. C05 et le lot de preuves ont chacun un
identifiant de message stable. Le `causation_id` du lot désigne C05.

## Lecture des flux

Chaque ligne indique `event`, `run_id`, `combat_id`, `occurred_at` en UTC et
`stream_seq`, numéroté à partir de 1 par combat et par flux. Les champs
facultatifs inconnus sont absents. Les zéros et les booléens faux sont explicites.

| Flux | Granularité | Données et rapprochements |
| --- | --- | --- |
| C01 | Une ouverture | Salle, étage, rencontre et `fighters`. Chaque entrée conserve ses PV et mana initiaux, ses maximums, son niveau et son `fighter_id`. Un héros indique ses identifiants de héros et de propriétaire. Un monstre indique son élément Dungeon, son instance, sa définition et son rang. |
| C07 | Une action appliquée | `action_seq` suit l’ordre serveur, monstres et passes automatiques compris. `origin` vaut `human`, `monster` ou `timeout`. Chaque action automatique reçoit un identifiant à son enregistrement. Un rejeu ou un refus n’ajoute aucune action. |
| C02 | Une compétence | Même commande et même `action_seq` que C07. `skill_id` dérive de `skill:<code>`. La version 1 fige le code, la catégorie, le mode de ciblage, la puissance, les cibles et leur résolution. Le coût en mana se compte une seule fois par commande. |
| C04 | Un usage appliqué | `use_id`, `action_id` et `command_id` désignent la même commande. L’appel R17 transmet aussi le combat et le propriétaire. Combat applique une unité après confirmation. R07 conserve le débit du stock et son heure. Rapprocher les deux flux sur `use_id` avant tout cumul. |
| C08 | Un effet sur une cible | `effect_seq` ordonne les résolutions. Les combattants source et cible sont distincts. Un effet périodique garde le `source_effect_seq` de son application initiale et l’action de son auteur. |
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
  Les preuves D04, R18 en cas de victoire et C05 gardent cette fonction.

Les tests d’intégration utilisent `COMBAT_TEST_DATABASE_CONNECTION` et
`COMBAT_TEST_RABBITMQ_CONNECTION`. Ils vérifient le rechargement au milieu
d’un combat, les cibles multiples, le rejeu, la perte avant le premier tour
d’un héros et la reprise de publication après un défaut de routage.

## Lot D · Référentiel du bestiaire

La migration `PublishBestiary` prend un premier instantané des définitions effectivement présentes. La version 1 des anciens C05 reste sans dénominateur historique. À partir de 2, la version est celle en vigueur au démarrage du combat, y compris si sa validation arrive après une nouvelle publication. Les versions se suivent dans l’ordre de `valid_from` en UTC. Une suppression du dernier monstre ferme la version précédente et laisse le taux de collection indéfini.

Les changements d’identifiant, de classe et de population dans `MonsterDefinitions` déclenchent un instantané à la fin de la transaction. Un import groupé ne publie que son résultat final. Les définitions ordinaires, mini-boss et boss sont éligibles selon les classes proposées au générateur. L’instantané contient les types jamais rencontrés. Le nom et le réglage de la puissance ne changent pas le dénominateur.

Le worker publie `combat.bestiary-published.v1` sur `combat.events`, en Protobuf, avec `context_record` au champ 39. Le JSON C11 contient `version`, `valid_from` et `monsters`. Chaque entrée donne `monster_type_id`, `rank`, `eligibility` et `accessible`. Les confirmations du broker, les identifiants stables et les verrous sur les versions en attente permettent un rejeu sans changer la date ou le message. Si le catalogue ne change pas, aucune nouvelle version n’est publiée.
