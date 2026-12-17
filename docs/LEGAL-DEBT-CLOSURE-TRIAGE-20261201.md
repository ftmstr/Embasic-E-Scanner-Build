# Legal Debt Closure Triage — 85 NOTICE, 42 POM & Windows BuildTools REDIST (TUR 049 — REL-01)

- **Scope (`REL-01` Expansion)**:
  - Verifies that all **23** provenance/source-review/exact-license/NuGet auditor scripts exist cleanly on disk (`audit_legal_debt_clusters.py`).
  - Splits the **85** remaining Android runtime/test NOTICE items into 4 deterministic closure clusters (`1 + 13 + 47 + 24 = 85`):
    1. `NOTICE_C1_HOSTED_CI_SHA_PIN_PENDING` (`1`): `androidx.annotation:annotation-jvm@1.9.1` awaiting hosted CI `PUBLISHED_SHA256` pin.
    2. `NOTICE_C2_SOURCE_REVIEW_IN_REPO_OPEN_SIGNOFF` (`13`): 13 AndroidX/Guava/JetBrains modules with bounded source-review scripts already in `scripts/`.
    3. `NOTICE_C3_COMPOSE_UI_LIFECYCLE_BOM` (`47`): Compose/Lifecycle/SavedState runtime transitives under `compose-bom:2025.08.00`.
    4. `NOTICE_C4_KOTLIN_COLLECTION_OTHER_TRANSITIVES` (`24`): remaining Kotlin/AndroidX collection & test transitives.
  - Splits the **42** selected Gradle plugin POM gaps into 3 deterministic closure clusters (`12 + 5 + 25 = 42`):
    1. `POM_C1_NOT_CACHED_BOUNDED_FETCH` (`12`): uncached child plugin POMs requiring allowlisted Maven/Google fetch.
    2. `POM_C2_EXACT_EDL_BSD_FIVE_SCRIPTS` (`5`): Jakarta/GlassFish `EDL-1.0`/`EPL-1.0`/`BSD-3-Clause` modules with exact license auditors in `scripts/`.
    3. `POM_C3_PARENT_INHERITANCE_FORBIDDEN_25` (`25`): child POMs lacking direct license metadata where automatic parent inheritance stays blocked.
  - Tracks **16** Windows NuGet packages (`15` direct `<license>` + `1` `Microsoft.Windows.SDK.BuildTools 10.0.26100.4654` `NOT_VERIFIED_SEPARATE_GATE`).
- **Release Gate Status**:
  - `REL-01` engineering triage & reconciliation automation advances from `0.50 -> 0.75` (**`50.0%`** overall weighted completion).
  - **128 open legal queue items** (`85 NOTICE + 42 POM + 1 BuildTools REDIST`) + root product `LICENSE` remain **`RELEASE HARD NO-GO`** (`releaseApproved=false`).
