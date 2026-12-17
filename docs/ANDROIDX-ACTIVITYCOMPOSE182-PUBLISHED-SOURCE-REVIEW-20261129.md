# AndroidX Activity Compose 1.8.2 — initial exact published source review (2026-11-29)

Scope: only pkg:maven/androidx.activity/activity-compose@1.8.2, selected in the exact previous HEAD graph audit. Activity and Activity KTX are separate. Android Developers release notes: https://developer.android.com/jetpack/androidx/releases/activity#1.8.2 (2023-12-13). The release-note commit-range endpoint is f9666ddb040689f37dc8a7955e26a0669f458da1; it is a source candidate, not source-to-binary proof.

The existing bounded AndroidX AAR audit is adapted to obtain official Google Maven POM/AAR/sources JAR SHA-256, check both resolved graphs, nested classes.jar and ComponentActivityKt/ComponentActivity.kt, exact cached AAR equality, Apache supplier claim, embedded legal filenames, and later pinned AndroidX root license. Additional Gitiles probes inspect root LICENSE/NOTICE and two module NOTICE candidate paths at the release-range endpoint. Failed requests and missing files remain NOT_VERIFIED. A 404 does not prove absence of notice obligations. No remote content is executed.

Initial published SHA pins intentionally empty; only observed genuine CI results may become pins. No hash or legal closure fabricated. No NOTICE row, dependency version, repositories, or runtime modified. 85 NOTICE, 42 POM, Windows hostile rename and physical acceptance remain open. RELEASE HARD NO-GO.

Previous exact HEAD c00913e7aed0b543c633f1f3d5325b1fa1c86460: six of seven workflows successful; Foundation 74/74 JUnit but 85 NOTICE failure. Clean-room 46229695557 job 141242522544 build and five diagnostics succeeded; Google marker 404, other four endpoints 200; Gradle resolved via Maven Central. Historical failure root cause NOT VERIFIED (runner image/JDK correlation not causal proof).

## Hosted first observation and pinned follow-up (2026-11-29)

Exact HEAD 0148067e2170fcddca6cff0152ede254fdda9701, run 46233689341, job 141254909747: 13 tests OK; steps 53/54 SUCCESS, despite step 16 FAIL (85 NOTICE). Both graphs true and Gradle AAR byte parity true. Artifact 15299401542, 1381 bytes, ZIP metadata digest sha256:0635840776cbf6a16079ce1df3934f3c1a7d6239d971aba3365f5d21a8dc719e; ZIP independently not downloaded.

- pom: 3219 bytes, SHA-256 `26b69d9149961c0e6eb4f7c649d617b35d75ba41e13eaad02e375d030613bb79`
- aar: 1135179 bytes, SHA-256 `5a67e984f14ed2afc585aa3a23edff1c1791c80caa2bf68a0f799c1b11a39038`
- sources: 10803 bytes, SHA-256 `358704e10165cacb8140b996e50d4b58edf4618b25e61a2289627dd1b32a1f3b`
- Nested classes.jar (50 entries): `26eafb70eb781fc8c17631bf25aab4a3bac8502336e27e50b180f91f8913deb1`; ComponentActivityKt.class: `0070efc7446d65b5530a540615d7171165e24313bfb2ad3c0e2ccb134be84290`; ComponentActivity.kt: `31730a2ee5d067eabc466857d476464dd9ca7b0b32bacd6025e0f8fc53f4778a`.
- Release-range endpoint f9666ddb040689f37dc8a7955e26a0669f458da1: LICENSE.txt 10175 bytes SHA-256 `809fa1ed21450f59827d1e9aec720bbc4b687434fa22283c6cb5dd82a47ab9c0`, byte hash equals later pinned root. Root NOTICE.txt and both module NOTICE paths HTTP 404; no absence inference or source-to-binary correspondence claimed.

Published pins now mandatory before parsing; test fixtures cannot satisfy real pins. If the release-range root is observed again its bytes must match; unavailable source remains NOT_VERIFIED. CI independently asserts observed hashes and gate flags. Fourteen regression cases authored; new exact-HEAD execution pending. No NOTICE closure, dependency or product code changes. 85 NOTICE, 42 POM, Windows hostile rename and physical acceptance remain open. RELEASE HARD NO-GO.
