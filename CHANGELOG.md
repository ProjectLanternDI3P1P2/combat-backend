# Changelog

## [1.13.1](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.13.0...v1.13.1) (2026-12-29)


### Fixed

* **deps:** promote stable contracts to main (9cb0ef8bb8) ([3e1fba6](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/3e1fba631555f25106383e1e66bb4d44694f7276))
* **deps:** promote stable contracts to main (9cb0ef8bb8) ([1680e8a](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/1680e8ae1e84a8731d1e8d17e3ab44d2a0eb368e))

## [1.13.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.12.0...v1.13.0) (2026-12-25)


### Added

* **contracts:** automate contract updates and verify releases in combat ([cffeb7b](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/cffeb7b6c6c42f034d0596bca57a2fcacac73eed))
* **contracts:** automatiser le cycle des contrats de combat ([dda4eb9](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/dda4eb9f0cfed4950fb23277c25e3b5b7f96c52c))

## [1.12.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.11.0...v1.12.0) (2026-12-25)


### Added

* **combat:** verify effects and publish typed evidence from shared contracts ([c9e8cad](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/c9e8cad64a162e83c0b5c755d620a6700e4ace9f))


### Fixed

* **ci:** allow GitHub to validate the shared contract maintenance jobs ([eb1e03c](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/eb1e03c288414a1bb4b945d22c8740f82b2e5a05))
* **ci:** unblock contract dependency updates on dev ([32bd471](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/32bd4712b21925a3c4d278282b4dcc4ecb927bfe))
* **combat:** acknowledge simulated victories without awaiting reward proof ([e7c137a](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/e7c137a3e84a45923cd1922cf9cb43380f7655c6))
* **combat:** use empty bestiary role overrides on fresh migrations ([3fbedad](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/3fbedad271f167945285789f4fb9e6a997da3144))
* **combat:** verify effects and publish typed statistics ([3695709](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/36957096c3a21ddd7e9f2477fbb4021cfca1ba07))

## [1.11.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.10.1...v1.11.0) (2026-12-24)


### Added

* **combat:** persist and publish ordered actions, effects and closure evidence ([4e816e3](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/4e816e3044fab95d1377471fe80f7b2e75302937))
* **combat:** publier les résultats confirmés par Dungeon et Reward ([5f1aaa6](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5f1aaa65e42d104e75a8e6096ebf8aeabadb496c))
* **combat:** publier les versions du bestiaire accessible ([8392b9d](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/8392b9dc6384318977a6a8d563826c2ea1e3f867))
* **combat:** publish frozen fight results after matching Dungeon and Reward proofs ([fc5a207](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/fc5a207159ea166eb511031a7ce453dcb975d8e3))
* **combat:** publish versioned bestiary snapshots with confirmed delivery ([a4932c8](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/a4932c85572f19be4fe387f33db6ef4eb74ed6f2))
* **combat:** tracer les actions, les tours et les effets par cible du lot C ([19bba71](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/19bba7119ea279449a5fb1cfa4e717fc3c011ada))


### Fixed

* clear the open SonarCloud issues ([884a031](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/884a031b084221b37984f1206100be51a759f34a))
* **logging:** keep the concurrency exception when an expired turn is skipped ([cd697c8](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/cd697c890f2adc4e976ac17658942a1b5ec82712))

## [1.10.1](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.10.0...v1.10.1) (2026-12-21)


### Fixed

* **combat:** open one fight per encounter, and send the round ([b586769](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/b586769ebd29eaed8b12f013cb6e69de41f15771))
* **combat:** open one fight when every player asks for it at once ([bc6811a](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/bc6811ab782aa584a24f141d669f0508c5d092c2))
* **combat:** send the round of a finished fight ([b0855bc](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/b0855bc48502f76228fa04360e5cb86fa083deea))

## [1.10.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.9.0...v1.10.0) (2026-12-21)


### Added

* **combat:** let monsters go for the weakest hero now and then ([aa0dc16](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/aa0dc1631c5034a79a16ab4354208cbc5ed00635))
* **combat:** let players whose hero is knocked out watch the fight ([72c004b](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/72c004b9a6752ef034d23d1bb99fb17caef573d3))
* **combat:** weakest-hero targeting and spectators ([0e1b9f9](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/0e1b9f98ac54bcc5ef17a70eebcde7d98c80600f))

## [1.9.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.8.0...v1.9.0) (2026-12-20)


### Added

* **combat:** add the command that passes overdue turns ([b914354](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/b914354c1d54b313fe3cb872faaeaab36e2d2da0))
* **combat:** ask Player who a connected user is ([13bf6f0](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/13bf6f037eebe986f9bb62042e6f51d70a667c67))
* **combat:** decide who may act and how long a turn lasts ([6bd6b15](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/6bd6b154c09f83d13c21d9f5446f2106458ea794))
* **combat:** keep the owner and the missed turns of a fighter ([a26b4ef](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/a26b4efb45a1db873908421b1313d73991029046))
* **combat:** multiplayer authorization and active turn timer ([17665cd](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/17665cd1b090ef66371c52c7f71dcfc2c8e8b10e))
* **combat:** pass overdue turns from a background worker ([8123d0c](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/8123d0c6bff750377832a83a8ac788b3aa3b91fb))
* **combat:** refuse a join or an action from a player who owns no such hero ([435dd21](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/435dd21f9a4b1058d1033371b207555960e3387e))
* **combat:** store the owner and the missed turns of a fighter ([c074362](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/c0743620f4d4e07150aee9b15d5c4e41c491dbd9))
* **combat:** take the owner of each hero when a combat opens ([10290d7](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/10290d7f70d424fa6bff6ef9bbb516ed119bea31))


### Fixed

* **combat:** reconcile multiplayer with current dev contracts and tests ([634a887](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/634a8877d7342586c798e5d9a59af395a6c58c84))

## [1.8.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.7.0...v1.8.0) (2026-12-18)


### Added

* **combat:** grow monsters by floor and by NG+ ([5f13ac8](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5f13ac85108c7f9c692450c67f46733e97ef43fb))

## [1.7.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.6.0...v1.7.0) (2026-12-18)


### Added

* **combat:** give each monster its critical chance and tell the odds to clients ([91e1664](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/91e1664f2c849b8aa77cee0d2491904d3b638044))
* **combat:** give each monster its critical chance and tell the odds to clients ([5ab1c71](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5ab1c71091a357004a3792e9319e1d95b66fce3f))
* **combat:** tell clients the chance of the hero to dodge each monster ([f8875ed](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/f8875ed736a6960b26769387023311888eb9b8d4))

## [1.6.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.5.0...v1.6.0) (2026-12-17)


### Added

* **hero:** send the gender of a hero with its look ([45a9442](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/45a94427276c6973257d43fbf7ea3fcf6b35667c))
* **hero:** send the gender of a hero with its look ([56a8615](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/56a8615a09f887fae1e752b49ac84e029142af1b))

## [1.5.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.4.0...v1.5.0) (2026-12-16)


### Added

* **combat:** compute the effective hero stats from the equipment ([04dcfd7](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/04dcfd7171c36c6fa702800346c94dc7176d8a25))
* **combat:** synchronise the initial hero state in the combat room ([97aea83](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/97aea83407021370c817a4b19d421183fef66aaf))


### Fixed

* **combat:** reconcile hero stats with fighter initialization on dev ([e18e8fc](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/e18e8fcce9cf6b44fec8d8660867a2c4431d9c58))
* **domain:** report the snapshot as the invalid argument and initialize Visual ([954c2cf](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/954c2cfd1f7f3decf0a73c1344fc850e615382b9))
* drop the hard-coded RabbitMQ password from appsettings ([2409642](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/24096428bfaea8f4f61357ed925564f91b71f9cb))
* resolve SonarCloud new-code issues ([9b7963a](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/9b7963a970952cafdd6bc7453b939b955c506a2f))


### Performance

* **infrastructure:** guard the publish log with IsEnabled ([459fe18](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/459fe1815143dc273a1dc81ce0d8f346d0652b0a))


### Changed

* **application:** log hero data failures from filters and split validation ([5016c49](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5016c4978e18a94418669e1ffdf62a773dc6926a))
* **application:** log hero initialization failures from an exception filter ([11e0129](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/11e0129dccf69040ecc90d7991b90e5da52af644))
* **domain:** make DamageCalculator static ([a49b978](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/a49b978c14fa3c64215db2e910f71e74e1aadd6b))
* **domain:** move optional FighterInitialState values to init properties ([12af016](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/12af016af9de9a08dc130cb83782afc6db453a33))
* **domain:** rehydrate a fighter from a FighterSnapshot ([b4a3f34](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/b4a3f344698d7e9f1f240424bc7cebd1aa37d8ca))
* **domain:** set Fighter mock flag and visual through initializers ([30fbac9](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/30fbac90924a02fa6e1099dca9f2a980685005c9))
* **domain:** shrink CombatInstance constructor and justify factory parameter lists ([d13edad](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/d13edadeaa768f015d73996da4ef8dc9c8a89238))
* **infrastructure:** extract hero appearance mapping from nested ternary ([5f36f91](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5f36f9122b391d033eb3774e1592065ae6b2b554))
* **presentation:** drop unused JSON options and name the problem+json constant ([f4065fe](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/f4065fec0ec707f8c40b664c1f58d9b79b772802))

## [1.4.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.3.0...v1.4.0) (2026-12-15)


### Added

* **combat:** report the actual combat end time for XP eligibility ([b4c46f2](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/b4c46f2de5e6cf0fe2bdb9eb8933e19a86dab4be))

## [1.3.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.2.1...v1.3.0) (2026-12-15)


### Added

* **combat:** apply consumable effects from Rewards ([016ed83](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/016ed83b2b8939edb51026c781d07db2dcc0aeb7))
* **combat:** load run inventory and consume potions (US1.2) ([d5a9cb7](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/d5a9cb75a1d3065291a9f495fe08d7d37a2f21a1))
* **combat:** load run inventory and resolve self-use potions ([66c89e1](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/66c89e1102c4f3167b4ac2f5aef53119c6266db7))
* **combat:** send the active effects of the fighters ([fcba7c8](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/fcba7c81edd406654de8fcb34ac8ac12acb9d31f))
* **combat:** send the active effects of the fighters (US3.3) ([5b6af61](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/5b6af61a948eb8d9ba367b8c336c54d4c2958bcf))
* **logging:** emit structured JSON container logs ([47094a1](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/47094a13191f0354122e502de4d40edf846af3a5))
* **signalr:** distribute hub messages through Redis ([011716b](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/011716be722a94b1d3ffee323ecbf589760efdb6))
* **signalr:** distribute hub messages through Redis ([75883fc](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/75883fcbab8a3034ec66538035afebb3b655ef24))


### Fixed

* **combat:** read Rewards gRPC address from configuration ([dd11be0](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/dd11be0850253ef9eeeb9547b8a8f090fa95affa))
* **combat:** remove the way to flee a combat ([3000159](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/3000159fdbf01561029ba3d26b8fb933b33a662d))
* **combat:** remove the way to flee a combat (AB[#732](https://github.com/ProjectLanternDI3P1P2/combat-backend/issues/732)) ([0d9bc74](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/0d9bc74963c46201b39437fd63535460ccc75bd8))


### Changed

* **combat:** simplify Rewards inventory mapping ([e0cc234](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/e0cc234c5af146f7e2d6eafc8a2118698a3fa827))

## [1.2.1](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.2.0...v1.2.1) (2026-11-27)


### Fixed

* **docker:** force build platform to linux/amd64 ([c81f90d](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/c81f90d6aa248d902735ec42faab7efd8ac274a7))
* **docker:** force build platform to linux/amd64 ([7b746ac](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/7b746aceaf7e1c599651a6bcb52ed7aa98580c9a))

## [1.2.0](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.1.1...v1.2.0) (2026-11-26)


### Added

* **migrations:** add migration-only command for GitOps jobs ([86d616e](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/86d616e18e4e9279aef15c3bfe5b2b19377f5c11))

## [1.1.1](https://github.com/ProjectLanternDI3P1P2/combat-backend/compare/v1.1.0...v1.1.1) (2026-11-25)


### Fixed

* **cd:** publish images through groupe7 Harbor domain ([49313eb](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/49313ebd43e1fce99f2bfe3275ea9461fe9d7c82))
* **cd:** publish through private Harbor 10.4.111.200:18443 ([f91ce10](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/f91ce10c3c33e01d0c62e2be4c7c85cd2430195a))
* **cd:** publish through private Harbor endpoint ([d5707cc](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/d5707cca5ef75268939eb47f4beac01649d732d2))
* **cd:** use shared workflow with new Harbor endpoint ([2eab084](https://github.com/ProjectLanternDI3P1P2/combat-backend/commit/2eab084c34c22f9503423ad4071a26a82d812406))

## [1.1.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v1.0.0...v1.1.0) (2026-09-23)


### Added

* add ef core migration tooling ([b3abca4](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/b3abca46187ee86de0eda40e2da4ef26ef68e275))
* add ef core migration tooling ([e62b3f1](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/e62b3f12e77dce1622db927db6ad55cceaf05166))
* enforce command transaction boundary ([4096387](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40963875235dde96cbfbe0d22352baf86f1d5255))
* publish player created events through RabbitMQ ([40727b6](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/40727b6125a422e1cbbeefaab2d17520c4ce2650))
* publish player created events through RabbitMQ ([cccf22e](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/cccf22eebfad251aee42150c4ba83fea8879c20c))

## [1.0.0](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v0.1.1...v1.0.0) (2026-09-22)


### ⚠ BREAKING CHANGES

* **contracts:** release protobuf contracts independently

### Added

* **contracts:** publish protobuf package ([5df7049](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/5df7049dcb876f7f821bc58759f0fef43d7e6ec6))
* **contracts:** release protobuf contracts independently ([d7cefcb](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/d7cefcb8b517075887b9f33c90c4262bac64a212))
* **grpc:** add infrastructure player client ([00a2531](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/00a2531a16d93773e7bed45485eefc608314030a))
* **grpc:** expose player service internally ([b374c80](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/b374c80622924deaa333dabc33f350175f8b1e88))
* Mise en place d'un exemple de service GRPC client et serveur ([550c759](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/550c759e0f5de9d7d8cebb07b2f489016918cb07))

## [0.1.1](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/compare/v0.1.0...v0.1.1) (2026-09-05)


### Fixed

* run the container as the unprivileged app user ([#8](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/issues/8)) ([894be3f](https://github.com/ProjectLanternDI3P1P2/dotnet-backend-template/commit/894be3fe28e64218726b2dbc2e2bccb7efb9846b))
