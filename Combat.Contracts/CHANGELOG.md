# Changelog

## [8.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v7.0.0...contracts-v8.0.0) (2026-12-25)


### Added

* **combat:** verify effects and publish typed evidence from shared contracts ([c9e8cad](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/c9e8cad64a162e83c0b5c755d620a6700e4ace9f))


### Fixed

* **combat:** verify effects and publish typed statistics ([3695709](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/36957096c3a21ddd7e9f2477fbb4021cfca1ba07))
* **contracts:** reference the owning Combat repository in NuGet metadata ([c508890](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/c508890c3d93de10f1dffa50975badc3e3ad202e))

## [7.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v6.0.0...contracts-v7.0.0) (2026-12-24)


### Added

* **combat:** persist and publish ordered actions, effects and closure evidence ([4e816e3](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/4e816e3044fab95d1377471fe80f7b2e75302937))
* **combat:** publier les résultats confirmés par Dungeon et Reward ([5f1aaa6](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5f1aaa65e42d104e75a8e6096ebf8aeabadb496c))
* **combat:** publish frozen fight results after matching Dungeon and Reward proofs ([fc5a207](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/fc5a207159ea166eb511031a7ce453dcb975d8e3))
* **combat:** tracer les actions, les tours et les effets par cible du lot C ([19bba71](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/19bba7119ea279449a5fb1cfa4e717fc3c011ada))

## [6.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v5.0.0...contracts-v6.0.0) (2026-12-21)


### Added

* **combat:** let players whose hero is knocked out watch the fight ([72c004b](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/72c004b9a6752ef034d23d1bb99fb17caef573d3))
* **combat:** weakest-hero targeting and spectators ([0e1b9f9](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/0e1b9f98ac54bcc5ef17a70eebcde7d98c80600f))

## [5.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v4.0.0...contracts-v5.0.0) (2026-12-20)


### Added

* **combat:** multiplayer authorization and active turn timer ([17665cd](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/17665cd1b090ef66371c52c7f71dcfc2c8e8b10e))
* **combat:** take the owner of each hero when a combat opens ([10290d7](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/10290d7f70d424fa6bff6ef9bbb516ed119bea31))


### Fixed

* **combat:** reconcile multiplayer with current dev contracts and tests ([634a887](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/634a8877d7342586c798e5d9a59af395a6c58c84))

## [4.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v3.0.0...contracts-v4.0.0) (2026-12-18)


### Added

* **combat:** grow monsters by floor and by NG+ ([5f13ac8](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5f13ac85108c7f9c692450c67f46733e97ef43fb))
* **combat:** grow monsters by floor and by NG+ ([9c17c83](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/9c17c83122c6a244d1f23b829390d24d8cff1e01))

## [3.0.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/contracts-v2.0.0...contracts-v3.0.0) (2026-11-27)


### Added

* **combat:** open a combat over the internal gRPC contract ([faa8dda](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/faa8dda9ff63bffbcbc180afe2a22fdf346bb140))
* **contracts:** carry the run, the party and the monsters in CreateCombat ([314efba](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/314efbac7d6c424423e096e94df7beafe1d6d215))

## [2.0.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/contracts-v1.0.0...contracts-v2.0.0) (2026-09-23)


### Added

* publish player created events through RabbitMQ ([40727b6](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40727b6125a422e1cbbeefaab2d17520c4ce2650))
* publish player created events through RabbitMQ ([cccf22e](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/cccf22eebfad251aee42150c4ba83fea8879c20c))

## 1.0.0 (2026-09-22)


### ⚠ BREAKING CHANGES

* **contracts:** release protobuf contracts independently

### Added

* **contracts:** publish protobuf package ([5df7049](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/5df7049dcb876f7f821bc58759f0fef43d7e6ec6))
* **contracts:** release protobuf contracts independently ([d7cefcb](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/d7cefcb8b517075887b9f33c90c4262bac64a212))
* Mise en place d'un exemple de service GRPC client et serveur ([550c759](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/550c759e0f5de9d7d8cebb07b2f489016918cb07))

## Changelog

All notable changes to the Protocol Buffer contracts are documented in this file.

Contract releases use the form `Vn` (`n.0.0` in the NuGet package and the
`contracts-vn.0.0` Git tag). A release is created only when files under
`Combat.Contracts/` change.
