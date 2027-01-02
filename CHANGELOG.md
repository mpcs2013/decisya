# Changelog

## [0.3.0](https://github.com/mpcs2013/decisya/compare/v0.2.0...v0.3.0) (2027-01-02)


### Features

* [#401](https://github.com/mpcs2013/decisya/issues/401) person id, identity link and caller resolution ([#403](https://github.com/mpcs2013/decisya/issues/403)) ([a71e492](https://github.com/mpcs2013/decisya/commit/a71e492d7b4e85b1db1ab19b923758ae362b5293))
* **identity:** ostium block 2, keycloak test fixture and one ostium version (adr-0019) ([#376](https://github.com/mpcs2013/decisya/issues/376)) ([21de640](https://github.com/mpcs2013/decisya/commit/21de64047d0235489df32c8dbb1854268cd50028))
* **identity:** ostium block 3, keycloak realm 0.7.0 rules for the realm guard (adr-0019) ([#390](https://github.com/mpcs2013/decisya/issues/390)) ([c6226cc](https://github.com/mpcs2013/decisya/commit/c6226cc1aa0ab4b7e224a96b32fd243fbd80e63c))
* **ledger:** [#393](https://github.com/mpcs2013/decisya/issues/393) opening-date limit, correcting the opening balance, deleting an empty account ([#399](https://github.com/mpcs2013/decisya/issues/399)) ([bf7eda5](https://github.com/mpcs2013/decisya/commit/bf7eda5e91e2c3fea457360188296505b5736578))
* **ledger:** [#413](https://github.com/mpcs2013/decisya/issues/413) transactions by hand, add, edit and delete with undo (ep-04, api) ([#416](https://github.com/mpcs2013/decisya/issues/416)) ([1c69b49](https://github.com/mpcs2013/decisya/commit/1c69b4956db1b7d43defa7139b4c9807e13d8930))
* **ledger:** [#462](https://github.com/mpcs2013/decisya/issues/462) ep-06 starter set, 4 categories with 3 sub-categories, offered once ([#475](https://github.com/mpcs2013/decisya/issues/475)) ([6a4bb67](https://github.com/mpcs2013/decisya/commit/6a4bb67b92315e331d2a8524349eea206a73d696))
* **ledger:** [#463](https://github.com/mpcs2013/decisya/issues/463) ep-06 favourites per person, listed first in the transaction forms ([#476](https://github.com/mpcs2013/decisya/issues/476)) ([a678056](https://github.com/mpcs2013/decisya/commit/a6780561604c968b5a318f4714303c9a502c983e))
* **ledger:** [#477](https://github.com/mpcs2013/decisya/issues/477) ep-07 list and filter the space's transactions ([#480](https://github.com/mpcs2013/decisya/issues/480)) ([74d1c88](https://github.com/mpcs2013/decisya/commit/74d1c88e9712008469022053457693db32d9d860))
* **ledger:** ep-06 categories api, two levels, free limits 5 x 5, one choice per transaction ([#464](https://github.com/mpcs2013/decisya/issues/464)) ([57f9c87](https://github.com/mpcs2013/decisya/commit/57f9c87cb62dc4e2a65b65f1c27d54a514c7da1d))
* **ledger:** ledger module with accounts and the two-account limit ([#341](https://github.com/mpcs2013/decisya/issues/341)) ([#350](https://github.com/mpcs2013/decisya/issues/350)) ([22f60ee](https://github.com/mpcs2013/decisya/commit/22f60ee30ceacadcdaf87009687b6434d686f228))
* **ledger:** payee filter ignores accents ([#487](https://github.com/mpcs2013/decisya/issues/487)) ([e3fef04](https://github.com/mpcs2013/decisya/commit/e3fef04814be31d35fd0da4b0e934d8baaa5b2b2))
* **logging:** keep pii out of log arguments (c-12) ([#267](https://github.com/mpcs2013/decisya/issues/267)) ([9723f75](https://github.com/mpcs2013/decisya/commit/9723f754e3f06795da8a3331edc53e10473b599e))
* **messaging:** tenant safety before the first wolverine use (c-13, c-14) ([#263](https://github.com/mpcs2013/decisya/issues/263)) ([a0e2cc4](https://github.com/mpcs2013/decisya/commit/a0e2cc435fb189002c915a2925070e59e89242d5))
* **tenancy,audit:** [#402](https://github.com/mpcs2013/decisya/issues/402) person id as member key, audit actor and envelope caller ([#409](https://github.com/mpcs2013/decisya/issues/409)) ([7a8f7a6](https://github.com/mpcs2013/decisya/commit/7a8f7a670d97ef7b9fb30cb663cb8ea127fc64dd))
* **web:** [#342](https://github.com/mpcs2013/decisya/issues/342) account list and forms with the limit shown ([#392](https://github.com/mpcs2013/decisya/issues/392)) ([8e1b4ff](https://github.com/mpcs2013/decisya/commit/8e1b4ff409106c3645f388d6a51cebcea12af9ea))
* **web:** [#461](https://github.com/mpcs2013/decisya/issues/461) ep-06 categories screens, page, transaction controls and delete dialog ([#467](https://github.com/mpcs2013/decisya/issues/467)) ([9e66d1d](https://github.com/mpcs2013/decisya/commit/9e66d1d70dc13ee83f685d59398dca2ba5358b0f))
* **web:** public privacy notice, terms and contact page with placeholder texts ([#338](https://github.com/mpcs2013/decisya/issues/338)) ([#346](https://github.com/mpcs2013/decisya/issues/346)) ([0fc0d74](https://github.com/mpcs2013/decisya/commit/0fc0d74bccd1d2d094a91d1c8da829cc10d0ae15))
* **web:** set a new balance from the transactions page (adjustment transaction or opening balance) ([#431](https://github.com/mpcs2013/decisya/issues/431)) ([a1ab29d](https://github.com/mpcs2013/decisya/commit/a1ab29d0813e23cbaa9daeca269d6bd877f46044))
* **web:** transactions page, add, edit, move and delete with undo (ep-04, screen) ([#418](https://github.com/mpcs2013/decisya/issues/418)) ([7d9c77d](https://github.com/mpcs2013/decisya/commit/7d9c77d5ed8f58e100ca8bb1cd724166f1c993bb))


### Bug Fixes

* **deploy:** pin the caddy image built on go 1.26.12 and x/net v0.64.0 ([#429](https://github.com/mpcs2013/decisya/issues/429)) ([#457](https://github.com/mpcs2013/decisya/issues/457)) ([4b2c947](https://github.com/mpcs2013/decisya/commit/4b2c947a097958552780083cb6e3b5e44215d4f9))
* **deploy:** pin the caddy image built with the x/net and compress overrides ([#321](https://github.com/mpcs2013/decisya/issues/321)) ([39f0da6](https://github.com/mpcs2013/decisya/commit/39f0da61bbc925425c6b451cb3d33fac15e14762))
* **deps:** [#404](https://github.com/mpcs2013/decisya/issues/404) move .net packages to 10.0.16 (cve-2026-128145) ([#406](https://github.com/mpcs2013/decisya/issues/406)) ([5fd0f61](https://github.com/mpcs2013/decisya/commit/5fd0f61bdbedc4272e0225d1f322fe6fab6df03b))
* **deps:** [#481](https://github.com/mpcs2013/decisya/issues/481) js-yaml 4.3.3 for ghsa-2xrw-5p2q-h55j in the spa's lint tooling ([#482](https://github.com/mpcs2013/decisya/issues/482)) ([2acfba6](https://github.com/mpcs2013/decisya/commit/2acfba63cb7d3792f1a5c4ed8c268c039c637d20))
* **deps:** bump aspire to 13.6.5 for ghsa-f7vh-h5g3-7jrh ([#319](https://github.com/mpcs2013/decisya/issues/319)) ([fde99df](https://github.com/mpcs2013/decisya/commit/fde99df7d4b252f0d0c6c2400ef93143f45d0e76))
* **deps:** move .net to 10.0.15 for the release-image advisories ([#323](https://github.com/mpcs2013/decisya/issues/323)) ([182e679](https://github.com/mpcs2013/decisya/commit/182e679708d4cfb9bee2e0031b89ae39e35e64fc))
* **deps:** move the ostium token packages to 0.5.1 for the issuer rule ([#328](https://github.com/mpcs2013/decisya/issues/328)) ([b77505c](https://github.com/mpcs2013/decisya/commit/b77505c5b8e12cc7b4fc54fb070af0ac1aa183b2))
* **deps:** pin yamldotnet 18.1.2 (ghsa-r5w3-c3gf-w53h) ([#453](https://github.com/mpcs2013/decisya/issues/453)) ([e4b1fb7](https://github.com/mpcs2013/decisya/commit/e4b1fb7521dbcae572af07caf2ce0f59b80042e1))
* **images:** [#373](https://github.com/mpcs2013/decisya/issues/373) postgres 18-alpine3.24 and redis 8.10.5 pins, [#347](https://github.com/mpcs2013/decisya/issues/347) exceptions removed ([#426](https://github.com/mpcs2013/decisya/issues/426)) ([d9f2bd6](https://github.com/mpcs2013/decisya/commit/d9f2bd60a9c7bcb22b5c7949cae58434ea9b0728))
* **images:** [#384](https://github.com/mpcs2013/decisya/issues/384) pin the otel collector to 0.166.0 for ghsa-vf52-ppm4-c35w ([#391](https://github.com/mpcs2013/decisya/issues/391)) ([53e8602](https://github.com/mpcs2013/decisya/commit/53e86021097d052f025226e7dc6d14bc266b575b))
* **images:** [#405](https://github.com/mpcs2013/decisya/issues/405) release bases .net 10.0.16 and libc6 2.39-0ubuntu8.13 ([#455](https://github.com/mpcs2013/decisya/issues/455)) ([2d9c77f](https://github.com/mpcs2013/decisya/commit/2d9c77f74646942afd198838c5e362895e0e9552))
* **images:** caddy go 1.26.12 and x/net v0.64.0 build inputs ([#429](https://github.com/mpcs2013/decisya/issues/429) pr-1) ([#456](https://github.com/mpcs2013/decisya/issues/456)) ([9d6fca8](https://github.com/mpcs2013/decisya/commit/9d6fca86709b048e87f83023ee58cd0355756566))
* **images:** caddy go-jose v3 ghsa-mgcc-cww5-fp2q after the [#265](https://github.com/mpcs2013/decisya/issues/265) exception lapsed ([#434](https://github.com/mpcs2013/decisya/issues/434)) ([26ee33c](https://github.com/mpcs2013/decisya/commit/26ee33cd14d8239b4a62fca3cae9ed4af834f5b8))
* **images:** clear the 2026-11-09 scan drift on postgres, redis and caddy ([#296](https://github.com/mpcs2013/decisya/issues/296)) ([02966b4](https://github.com/mpcs2013/decisya/commit/02966b4890d2d7098c9d5651151463b70506bc84))
* **images:** clear the 2026-11-16/18 scan drift on postgres and redis; renew the libc6 exceptions ([#325](https://github.com/mpcs2013/decisya/issues/325)) ([#348](https://github.com/mpcs2013/decisya/issues/348)) ([8b40e30](https://github.com/mpcs2013/decisya/commit/8b40e30f13dd6eb34910f243cd1d67a488d46573))
* **images:** except the five new openssl ids, renew redis r-1 and zlib under [#347](https://github.com/mpcs2013/decisya/issues/347) ([#362](https://github.com/mpcs2013/decisya/issues/362)) ([1497c1f](https://github.com/mpcs2013/decisya/commit/1497c1f0e169ebf813a92ad4f1f2779c03f98827))
* **images:** interim postgres pin and approved item-3 entries ([#427](https://github.com/mpcs2013/decisya/issues/427) pr-1) ([#458](https://github.com/mpcs2013/decisya/issues/458)) ([3a27482](https://github.com/mpcs2013/decisya/commit/3a274821283f4babf9c75f3353a4a9f504752861))
* **images:** keycloak 26.8.2-5 pin, renew the java exception (cve-2026-91403) ([#451](https://github.com/mpcs2013/decisya/issues/451)) ([adf8c5c](https://github.com/mpcs2013/decisya/commit/adf8c5c9ce7f81f2213ceb9ba68efe59c4e87e6e))
* **images:** keycloak 26.8.2, renew the keycloak exceptions under [#349](https://github.com/mpcs2013/decisya/issues/349) ([#349](https://github.com/mpcs2013/decisya/issues/349)) ([#351](https://github.com/mpcs2013/decisya/issues/351)) ([fe0d9c3](https://github.com/mpcs2013/decisya/commit/fe0d9c354136f6fb454b6267cb8b18f2dc1b3b4b))
* **images:** otelcollector 0.167.0 for go-2026-7037/7038/7051/7052 (go stdlib and x/net) ([#430](https://github.com/mpcs2013/decisya/issues/430)) ([febd6c9](https://github.com/mpcs2013/decisya/commit/febd6c9a4ff0947a25d6919136dba2a9a657d7c0))
* **web:** cross-spawn 7.1.2 for ghsa-ghv9-86vm-4v8m ([#377](https://github.com/mpcs2013/decisya/issues/377)) ([2e3ae4b](https://github.com/mpcs2013/decisya/commit/2e3ae4b545885b067780de70e89db6fb76ed29b9))

## [0.2.0](https://github.com/mpcs2013/decisya/compare/v0.1.0...v0.2.0) (2026-10-31)


### Features

* **api:** adopt the ostium jwt and backchannel packages with locked restore ([#164](https://github.com/mpcs2013/decisya/issues/164)) ([#177](https://github.com/mpcs2013/decisya/issues/177)) ([4fdad04](https://github.com/mpcs2013/decisya/commit/4fdad04be18479be86e2694f8d40c2192208b8d7))
* **bff:** rate limiting and encrypted data protection key ring ([#122](https://github.com/mpcs2013/decisya/issues/122)) ([#140](https://github.com/mpcs2013/decisya/issues/140)) ([1b5f749](https://github.com/mpcs2013/decisya/commit/1b5f7498efefaa94cadd5b1114a40bb020f4fc60))
* **deploy:** build and publish a self-built caddy image ([#188](https://github.com/mpcs2013/decisya/issues/188)) ([#189](https://github.com/mpcs2013/decisya/issues/189)) ([61114c3](https://github.com/mpcs2013/decisya/commit/61114c38cb66f0fb49d4daea1e7a31020ed123b5))
* **deploy:** deployable stack with compose publish, caddy edge and file secrets ([#120](https://github.com/mpcs2013/decisya/issues/120)) ([a4fc469](https://github.com/mpcs2013/decisya/commit/a4fc469b18b7b18557e11a088d1036278f5e9c2d))
* **deploy:** deployable stack with compose publish, caddy edge and file secrets ([#120](https://github.com/mpcs2013/decisya/issues/120)) ([de480ba](https://github.com/mpcs2013/decisya/commit/de480ba6142373598e2023a7031943687bba52e8))
* **deploy:** switch the stack to the self-built caddy image ([#225](https://github.com/mpcs2013/decisya/issues/225)) ([#226](https://github.com/mpcs2013/decisya/issues/226)) ([06f4455](https://github.com/mpcs2013/decisya/commit/06f445569b7945849bf741c5d35f1d786ded048d))
* **identity:** production realm, admin mfa and auth event logging ([#121](https://github.com/mpcs2013/decisya/issues/121)) ([#139](https://github.com/mpcs2013/decisya/issues/139)) ([f48c7b1](https://github.com/mpcs2013/decisya/commit/f48c7b187aba64734fdf952e1d907b6c6826ffef))
* **image-scan:** adr-0022 delta pr gate, gate-change comparison and deploy freshness gate ([#222](https://github.com/mpcs2013/decisya/issues/222)) ([#224](https://github.com/mpcs2013/decisya/issues/224)) ([4acf8f8](https://github.com/mpcs2013/decisya/commit/4acf8f8f1c8aad0f2275c16ce2a0905cc3e8f031))


### Bug Fixes

* **claude:** deny agent writes to .user, obj and node_modules files ([#218](https://github.com/mpcs2013/decisya/issues/218)) ([#220](https://github.com/mpcs2013/decisya/issues/220)) ([144e629](https://github.com/mpcs2013/decisya/commit/144e629a41a3aed807e20a0e5dc042c95e099226))
* **deploy:** image-scan rules, caddy 2.11.7 and ci fixes for the deployable stack ([#120](https://github.com/mpcs2013/decisya/issues/120)) ([8c1368d](https://github.com/mpcs2013/decisya/commit/8c1368dd86f15e103906fee91e0d91a0aa8aadce))
* **deploy:** keycloak admin paths on their own port, nas ingress without allow-lists ([#178](https://github.com/mpcs2013/decisya/issues/178)) ([#182](https://github.com/mpcs2013/decisya/issues/182)) ([ceac939](https://github.com/mpcs2013/decisya/commit/ceac9396a798e0f5741f97cb7e2273f4470fb242))
* **deps:** bump transitive zod to 4.6.7 for GHSA-mrhx-c7xc-m3w5 ([#192](https://github.com/mpcs2013/decisya/issues/192)) ([#193](https://github.com/mpcs2013/decisya/issues/193)) ([9a1aefe](https://github.com/mpcs2013/decisya/commit/9a1aefe29880b3bdba3ff01e254bfd0437d666f6))
* **gates:** review-required check covers renames, leading-zero branches, failed diffs ([#148](https://github.com/mpcs2013/decisya/issues/148)) ([#149](https://github.com/mpcs2013/decisya/issues/149)) ([8d982fb](https://github.com/mpcs2013/decisya/commit/8d982fb182a4e15eda19e3f288bab3bb812637bc))
* **image-scan:** bump postgres, redis and caddy for zlib cve-2026-85091; except caddy curl ([#183](https://github.com/mpcs2013/decisya/issues/183)) ([#184](https://github.com/mpcs2013/decisya/issues/184)) ([1ee709c](https://github.com/mpcs2013/decisya/commit/1ee709c914074bfbe213f07b3037b7dfd40d366c))
* **image-scan:** caddy go item 4, collector 0.163.1, .net 10.0.13, [#120](https://github.com/mpcs2013/decisya/issues/120) renewals ([#143](https://github.com/mpcs2013/decisya/issues/143)) ([#144](https://github.com/mpcs2013/decisya/issues/144)) ([e08f61b](https://github.com/mpcs2013/decisya/commit/e08f61b2eed0b5f3ed21d9171093599be8214d00)), closes [#142](https://github.com/mpcs2013/decisya/issues/142) [#166](https://github.com/mpcs2013/decisya/issues/166)
* **image-scan:** clear the 2026-10-26 drift with the caddy bridge ([#195](https://github.com/mpcs2013/decisya/issues/195), [#187](https://github.com/mpcs2013/decisya/issues/187), [#212](https://github.com/mpcs2013/decisya/issues/212)) ([#215](https://github.com/mpcs2013/decisya/issues/215)) ([8930453](https://github.com/mpcs2013/decisya/commit/8930453866c94e3f2b65f223c4ee9c8cc9b1318b))
* **image-scan:** except two unfixed keycloak findings; renew api/bff libc6 ([#190](https://github.com/mpcs2013/decisya/issues/190)) ([#191](https://github.com/mpcs2013/decisya/issues/191)) ([cd7fbc1](https://github.com/mpcs2013/decisya/commit/cd7fbc1ae10e6a067e72a046607f0576d2fcf78f))
* **tests:** bash-based tests never start the wsl launcher on windows ([#217](https://github.com/mpcs2013/decisya/issues/217)) ([#219](https://github.com/mpcs2013/decisya/issues/219)) ([6fc8118](https://github.com/mpcs2013/decisya/commit/6fc811896467d0f920b95e3e8dc35b33379e77e0))
* **tooling:** roster ignores untracked local skills ([#135](https://github.com/mpcs2013/decisya/issues/135)) ([#138](https://github.com/mpcs2013/decisya/issues/138)) ([354eb8b](https://github.com/mpcs2013/decisya/commit/354eb8b33c3e80751bc9639ceaa93371668c8c76))

## 0.1.0 (2026-10-04)


### Documentation

* **pipeline:** record the green release dry run for [#119](https://github.com/mpcs2013/decisya/issues/119) ([#128](https://github.com/mpcs2013/decisya/issues/128)) ([4916320](https://github.com/mpcs2013/decisya/commit/4916320aaf79e72c87febb2d294027aa4fbfc97f))


### Continuous Integration

* match the release-please branch name it actually creates ([#119](https://github.com/mpcs2013/decisya/issues/119)) ([#129](https://github.com/mpcs2013/decisya/issues/129)) ([df657a3](https://github.com/mpcs2013/decisya/commit/df657a30844dc9f91ed8e078cb672c0944eca3a6))

## Before 0.1.0

Phase 0 platform work from the repository bootstrap (issue 0.01) up to the release supply chain (#119). From 0.1.0 on, release-please writes this file from Conventional Commits.
