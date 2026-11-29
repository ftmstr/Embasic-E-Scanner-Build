# AndroidX Activity Compose 1.8.2 — initial exact published source review (2026-11-29)

Scope: only pkg:maven/androidx.activity/activity-compose@1.8.2, selected in the exact previous HEAD graph audit. Activity and Activity KTX are separate. Android Developers release notes: https://developer.android.com/jetpack/androidx/releases/activity#1.8.2 (2023-12-13). The release-note commit-range endpoint is f9666ddb040689f37dc8a7955e26a0669f458da1; it is a source candidate, not source-to-binary proof.

The existing bounded AndroidX AAR audit is adapted to obtain official Google Maven POM/AAR/sources JAR SHA-256, check both resolved graphs, nested classes.jar and ComponentActivityKt/ComponentActivity.kt, exact cached AAR equality, Apache supplier claim, embedded legal filenames, and later pinned AndroidX root license. Additional Gitiles probes inspect root LICENSE/NOTICE and two module NOTICE candidate paths at the release-range endpoint. Failed requests and missing files remain NOT_VERIFIED. A 404 does not prove absence of notice obligations. No remote content is executed.

Initial published SHA pins intentionally empty; only observed genuine CI results may become pins. No hash or legal closure fabricated. No NOTICE row, dependency version, repositories, or runtime modified. 85 NOTICE, 42 POM, Windows hostile rename and physical acceptance remain open. RELEASE HARD NO-GO.

Previous exact HEAD c00913e7aed0b543c633f1f3d5325b1fa1c86460: six of seven workflows successful; Foundation 74/74 JUnit but 85 NOTICE failure. Clean-room 46229695557 job 141242522544 build and five diagnostics succeeded; Google marker 404, other four endpoints 200; Gradle resolved via Maven Central. Historical failure root cause NOT VERIFIED (runner image/JDK correlation not causal proof).
