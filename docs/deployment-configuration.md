# Configuration des communications — Combat

Référence : [architecture des communications](architecture/ARCHITECTURE_DES_COMMUNICATIONS_MICROSERVICES.fr.md), ADR-GLOB-002, 006, 008 et 009.

Cette configuration décrit la cible, même lorsque les adaptateurs sont absents.
Les futures implémentations devront lire ces sections via la configuration .NET.
Ajouter une clé ne crée pas le client, le consommateur ou l'instrumentation.
Le Compose de `frontend-game` fournit les valeurs de déploiement.

## gRPC sortant

| Variable | Adresse Compose |
| --- | --- |
| `Grpc__Player__Address` | `http://player:8081` |
| `Grpc__Rewards__Address` | `http://reward:8081` |
| `Grpc__Dungeon__Address` | `http://dungeon:8081` |

Chaque dépendance possède `Grpc__<Service>__TimeoutSeconds` (5 secondes par défaut).
Les futurs clients doivent aussi lire :
- `Grpc__Resilience__Retry__MaxAttempts=1` : pas de retry automatique par défaut.
- `Grpc__Resilience__CircuitBreaker__FailureThreshold=5`.
- `Grpc__Resilience__CircuitBreaker__BreakDurationSeconds=30`.

Ces clés/seuils sont une convention locale, pas des valeurs imposées par les ADR.
Tout retry exige une opération rejouable et la conservation du `CommandId`.

## RabbitMQ

Paramètres communs : `RabbitMq__Enabled`, `RabbitMq__HostName`,
`RabbitMq__Port`, `RabbitMq__VirtualHost`, `RabbitMq__UserName`,
`RabbitMq__Password`, `RabbitMq__ExchangeName`.
Exchange de ce service : `combat.events`.

### Confirmation des combats pour le classement

Appliquer la migration `CombatCompletionProofs` et provisionner les liaisons
durables suivantes. Activer ensuite `RabbitMq__ConsumeCombatProofs=true`,
désactivé par défaut et indépendant de `RabbitMq__Enabled`. Les files de
Combat sont distinctes de celles de Reward et Leaderboard.

| Flux | Exchange | Clé de routage | Configuration Combat |
| --- | --- | --- | --- |
| Acceptation Dungeon | `dungeon.progression` | `dungeon.combat-resolved.v1` | `RabbitMq__DungeonAcceptanceQueueName=combat.dungeon-acceptance` |
| Confirmation Reward | `rewards.progression` | `rewards.combat-confirmed.v1` | `RabbitMq__RewardConfirmationQueueName=combat.reward-confirmation` |
| Résultat vers Leaderboard | `combat.events` | `combat.combat-completed.v1` | `RabbitMq__ExchangeName=combat.events` |

`CreateCombat` fige les acteurs effectivement admis et les définitions de
monstres. Le rôle se déduit des combattants et de la liste séparée des
autorisations de spectateur. `StartedAt` est l’heure d’admission enregistrée
à la création du combat. La classe est
lue sur chaque définition. Le champ facultatif `EncounterMonster.is_mini_boss`
permet une rencontre mixte et exclut `is_boss`. Les clients qui envoient
uniquement des mobs ordinaires et des boss ne créent aucun mini-boss.
La version 1 du bestiaire désigne les anciens combats sans dénominateur
vérifiable. Les catalogues publiés démarrent à la version 2.

`ReportCombatResult` réutilise le même identifiant de commande à chaque
tentative. Le résultat candidat reste interne. Seul un événement Dungeon
avec l’heure de fin du combat, la rencontre et les mêmes combattants et états
KO autorise la publication. En cas de victoire réelle, il faut également
une confirmation Reward portant le même identifiant d’acceptation. Les
deux messages peuvent arriver dans n’importe quel ordre. Pour une victoire
simulée, Combat acquitte une acceptation valide sans ouvrir de ligne
`CombatProofs` ni publier de résultat compétitif. Une défaite n’attend
aucun tirage. Les entrées invalides ou les anciens combats sans définition
fiable sont rejetés sans remise en file. Prévoir une file de quarantaine.

La ligne `CombatProofs` contient les preuves et les octets du résultat
dès qu’il est complet. Une ligne sans `Payload` attend une preuve. Un contenu
avec `PublishedAt` nul attend une confirmation du broker. Les reprises
conservent le même identifiant. Les paquets officiels de Dungeon, Reward
et Leaderboard fournissent les types Protobuf utilisés par Combat. La sortie utilise
`GameEventEnvelope.combat_completed` et conserve la fin effective comme
date de référence. L’éligibilité indique uniquement victoire et absence de
KO. Leaderboard applique la présence confirmée par Player avant attribution.

### Actions et effets détaillés

Appliquer la migration `CombatResolutionHistory`. Dès la création, le serveur
enregistre les actions et les effets dans `CombatInstances.HistoryJson`, dans
la même transaction que l’état de jeu. Un combat commencé avant cette migration
garde un historique inconnu. Sa publication C05 reste possible sans fabriquer
de données détaillées.

Provisionner la liaison durable de Leaderboard sur `combat.events` avec la clé
`combat.evidence-batch.v1`, conserver `RabbitMq__ConsumeCombatProofs=true` et
activer `RabbitMq__PublishEvidence=true`. La publication des détails est
désactivée par défaut. Le worker attend la confirmation du broker pour C05
avant d’envoyer le lot détaillé. Il utilise un canal indépendant, avec
publication obligatoire et confirmation RabbitMQ. Une ligne `CombatProofs`
dont `EvidencePayload` est renseigné et `EvidencePublishedAt` nul reste à
livrer. Une reprise conserve `EvidenceMessageId` et les mêmes octets.

Le format, les séquences et les limites sont décrits dans
[le contrat des preuves de combat](combat-evidence.md).

## Autres paramètres fournis par Compose

- `ConnectionStrings__DefaultConnection` : uniquement la base de ce service.
- `Kestrel__Endpoints__Http__Url=http://+:8080`, `Protocols=Http1`.
- `Kestrel__Endpoints__Grpc__Url=http://+:8081`, `Protocols=Http2`.
- `Cors__AllowedOrigins__0` et `__1` : origines des deux fronts locaux.
- `Serilog__MinimumLevel__Default` : niveau de logs.
- `OTEL_SERVICE_NAME=combat`.
- Variables standard réservées à l'instrumentation OpenTelemetry :
  `OTEL_RESOURCE_ATTRIBUTES`, `OTEL_SDK_DISABLED`, `OTEL_EXPORTER_OTLP_ENDPOINT`,
  `OTEL_EXPORTER_OTLP_PROTOCOL`, `OTEL_TRACES_EXPORTER`, `OTEL_METRICS_EXPORTER`,
  `OTEL_LOGS_EXPORTER`, `OTEL_TRACES_SAMPLER`.
  SDK désactivé par défaut ; aucun collecteur installé. Pour l'activer, fournir
  un endpoint joignable depuis le réseau interne et intégrer le SDK dans le service.

Keycloak est validé à la gateway (ADR-GLOB-004), pas dans ce service :
aucune variable de validation JWT ou de client secret n'est injectée ici.

## Image et contrats privés

Le Dockerfile expose 8080 et 8081 en interne ; Compose ne les publie pas sur l'hôte.
`NuGet.config` réserve les packages de contrats à GitHub Packages.
Les identifiants passent par le secret BuildKit `github_packages_credentials`,
injecté dans `NuGetPackageSourceCredentials_github`, au format
`Username=<login>;Password=<token>;ValidAuthenticationTypes=Basic`.
Ne pas mettre de jeton dans un ARG, une image ou un fichier versionné.

```sh
docker build --secret id=github_packages_credentials,env=GITHUB_PACKAGES_CREDENTIALS .
```

### Bestiaire versionné

Appliquer `PublishBestiary` puis `CombatReliability`, mettre à jour le lecteur Leaderboard et vérifier la liaison de `combat.events` vers la collecte avant d’activer `RabbitMq__PublishBestiary=true` avec `RabbitMq__ConsumeCombatProofs=true`. Le nouveau flux utilise un canal indépendant. Pour le suspendre, désactiver uniquement `PublishBestiary`. Les versions en attente restent dans `combat_bestiary` avec `published_at IS NULL`. Garder cette table pour préserver les versions historiques.
