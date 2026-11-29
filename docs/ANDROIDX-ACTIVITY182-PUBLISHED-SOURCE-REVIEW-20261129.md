# AndroidX Activity 1.8.2 — initial published source review (2026-11-29)

Scope only pkg:maven/androidx.activity/activity@1.8.2. Exact previous HEAD dependency audit listed it among 85 missing NOTICE rows. Activity Compose and Activity KTX are distinct; do not conflate their binary or legal evidence. Official release notes https://developer.android.com/jetpack/androidx/releases/activity#1.8.2; release-range endpoint f9666ddb040689f37dc8a7955e26a0669f458da1 is a source candidate, not source-to-binary proof.

Reuse the bounded Activity Compose audit for official POM/AAR/sources SHA-256 observations, both selected graphs, exact Gradle cached AAR equality, nested classes.jar and ComponentActivity.class, source marker (exactly one of ComponentActivity.java or ComponentActivity.kt with Apache header), embedded legal filenames, and pinned later root license. Probe release-range root LICENSE/NOTICE and two activity-specific module NOTICE paths. Unavailable source remains NOT_VERIFIED; observed root LICENSE must match prior verified root hash. No remote content executed.

Initial published pins intentionally empty; receipt hashPinsVerified=false. Sixteen synthetic tests authored, execution pending; no legal closure or hash fabricated. No runtime, dependencies, NOTICE rows, repositories, or Windows changes. 85 NOTICE, 42 POM and Windows hostile rename remain open. RELEASE HARD NO-GO.

Previous exact HEAD 3e801e4bc03fd0c244b306b3b49bbf7cb57c73fb: 6/7 completed workflows success, Foundation 74/74 JUnit but step16 FAIL (85 NOTICE). Activity Compose pinned review steps53/54 SUCCESS, 14/14 tests, exact hashes and Gradle byte parity true, artifact15299446570 (1380 bytes, digest sha256:800e5598d04d35b598f70c8c026d442f76625d108493fc99c97c1892109e4fbf), independent ZIP not downloaded. Clean-room 46234164582 job141256349888 success 2m4s, 404/200/200/200/200 probes. Historical runner correlation two FAIL/five PASS, not causal proof. No physical devices.

## Hosted first observation and pinned follow-up (2026-11-29)

Exact HEAD 7ac1b007b289b24fbe73124a032d3ef24f153d96, run 46235322341 job 141259949811 steps55/56 SUCCESS; 16/16 tests OK (0.013s), both graphs true, Gradle AAR byte parity true. Artifact 15299254889, 1355 bytes, metadata digest sha256:e68c2c92329db9d3cce1407ce74067e5d05aff7b3fdd4f1c7f09dcf6ebda4375; independent ZIP inspection NOT VERIFIED.

- pom: 4131 bytes SHA-256 `db0c1670a2f1768e10fb9ba66c841007217678abbc66bfbb1ef1c20a53249c08`
- aar: 169675 bytes SHA-256 `ecc119262530a6e2f9f373207e472d476306bed3d4b216fe61b1ea42e3bef688`
- sources: 54490 bytes SHA-256 `9b95814f98aba0a72c3f2396290e8476215f3cc0bd9ac656babfce45b500fe76`
- Nested classes.jar (126 entries): `376bd08f448ef00c4c1fdc545d69c421aa0f536c5fa8c5caba8b318ed76d39b5`; ComponentActivity.class: `9d5d9f05a41ced3308d48fdda7a05b0383a22cd7915d27cc26669ed70df4be84`; exact ComponentActivity.java: `ca523e116a778dedd45683e314f0ae74c2857a206d19614312c3e654c491597b`.
- Release-range LICENSE.txt 10175 bytes SHA-256 `809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0`; three NOTICE candidate paths HTTP404, no legal waiver or source-to-binary proof.

Published hashes now mandatory before parsing; exact Java source required and Kotlin-only or ambiguous source rejected. Sixteen updated regression cases await exact-HEAD execution. CI asserts all observed hashes and gate flags. No runtime/dependency/NOTICE/Windows changes. 85 NOTICE, 42 POM, Windows hostile rename and physical acceptance remain open. RELEASE HARD NO-GO.
