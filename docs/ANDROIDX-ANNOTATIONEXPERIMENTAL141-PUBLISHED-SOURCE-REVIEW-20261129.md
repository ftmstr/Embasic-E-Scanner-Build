# AndroidX Annotation Experimental 1.4.1 — initial published source review (2026-11-29)

Scope only pkg:maven/androidx.annotation/annotation-experimental@1.4.1, present in exact previous HEAD's missing NOTICE rows. Official release notes https://developer.android.com/jetpack/androidx/releases/annotation (April 3, 2024), release commit range d25969e764bee00b0d8bb519bdd1487ef71e94de..cb993e8594b035615bb12e0cb8294769eb7c10d1 linked by release notes. Range endpoint is a source candidate, not exact source-to-binary proof. Direct source path corroborated by other Gitiles snapshots, published archive layout remains unverified.

Reuse bounded Activity KTX audit for official POM/AAR/sources first SHA observation, both selected graphs, Gradle cached AAR equality, nested classes.jar and expected androidx/annotation/RequiresOptIn.class, exactly one explicit Kotlin source layout with Apache header. Inventory optional nested lint.jar (hash, entries, legal filenames, bounded archive validation, no execution). Probe release-range root LICENSE/NOTICE and component NOTICE paths. Unavailable source NOT_VERIFIED; 404 does not establish absence. Initial pins empty. Twenty synthetic regression cases authored, hosted execution pending. No runtime, dependency, NOTICE or Windows changes; 85 NOTICE, 42 POM, hostile rename and physical acceptance remain open. RELEASE HARD NO-GO.

Prior exact HEAD ec0b16f53e8efedc4c8731be2fafe05c6e236935: 6/7 completed workflow success, Foundation run46236911671 job141264859885 JUnit74/74, step16 FAIL (85 NOTICE). Activity KTX steps57/58 SUCCESS, 16/16, hashPinsVerified=true, parity and exact hashes verified, artifact15300457845 1372 bytes digest sha256:288e3dfe0a7d9a1c7baf586c5b5fa519d502b5d091509717345ba8c4fdb010b7, independent ZIP NOT VERIFIED. Clean-room run46236911649 job141264859803 SUCCESS 2m9s, probes404/200/200/200/200. Two FAIL/nine PASS historical correlation not causal proof.

## Hosted first observation and pinned follow-up (2026-11-29)

Exact HEAD ccbc34d1ce07963cd9dd760390e7524643c25a28, run 46237420949 job 141266426436 steps59/60 SUCCESS; 20/20 tests OK (0.029s), both graphs true, Gradle AAR byte parity true. Artifact 15300880669, 1457 bytes, metadata digest sha256:b47033f21ed6d4102fecebf3e1151f28ac25ca8da82a8b1dc946f3cf99346652; independent ZIP inspection NOT VERIFIED.

- pom: 2031 bytes SHA-256 `fe57b228417f4d7c677903dc61fb4a7cf993d603499de26d8d8113e477cc4f1b`
- aar: 39841 bytes SHA-256 `6bd4c7c7476f8260cd3bdbb81183583e93fc9f790c27dea7dc314181cbf87aa0`
- sources: 5257 bytes SHA-256 `783a221a7c1093ff8932053998a69a24489f7930806a32b55366108146d29c1d`
- Nested classes.jar (12 entries): `f97daae3e5fa12312593041412661117b7d82fa70ff2a1db45bb7092f1ce19ee`; RequiresOptIn.class: `d9d54862728b41c16e0b56ac2d2c53cb832f68678edb39967a70134c851551b4`; exact androidx/annotation/RequiresOptIn.kt: `48121a3f0f2c869ab5ed881e67a29193b98655479ecce2f80c9c15e9c3c5fb6a`.
- Nested lint.jar (20 entries): `667d85bf84b61c8828b3c19859f7e251c4864910111181e6f6c93dee91e23b7e`; no legal filename hits under tested rule. No inference of legal exemption. AAR14 and sources9 entries.
- Release-range LICENSE.txt 10175 bytes SHA-256 `809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0`; three NOTICE candidate paths HTTP404, no waiver or source-to-binary proof.

Published hashes mandatory before parsing, exact observed Kotlin layout required. Hosted CI additionally asserts nested lint.jar presence/hash/entry count/legal filename inventory and exact marker hashes. Twenty updated tests await exact-HEAD execution; alternative layouts now rejected. No runtime/dependency/NOTICE/Windows changes. 85 NOTICE, 42 POM, Windows hostile rename and physical acceptance open. RELEASE HARD NO-GO.
