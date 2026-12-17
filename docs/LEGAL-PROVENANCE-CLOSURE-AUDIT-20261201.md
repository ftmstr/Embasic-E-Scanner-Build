# Legal Provenance, NOTICE Ledger & 42 POM Closure Audit (TUR 046)

- **Scope**: Deterministic provenance verification of retained `third_party/` upstream legal texts, strict `THIRD-PARTY-NOTICES.md` row parsing, `85 NOTICE` + `42 POM` + `Windows BuildTools` open-gate reconciliation, and partial `SPDX-2.3` JSON inventory export (`NOASSERTION` enforced).
- **Important Legal Boundary**: Automated SHA-256 verification and partial SPDX-2.3 generation are engineering traceability controls (`REL-01` implementation score `0.50`), **NOT** commercial license clearance, complete SBOM completion, or release approval.
- **Open Gates Preserved**:
  - `85` missing resolved Android runtime/test NOTICE rows remain fail-closed (`OPEN_HARD_GATE`).
  - `42` selected Gradle plugin child-POM gaps (`12 POM_NOT_CACHED`, `30 POM_WITHOUT_DIRECT_LICENSE_NAME`, `0 UNREADABLE_POM`) remain unresolved legal work items.
  - `Microsoft.Windows.SDK.BuildTools 10.0.26100.4654` redistribution / `REDIST` gate remains `NOT_VERIFIED_SEPARATE_GATE`.
  - Release decision remains `RELEASE HARD NO-GO`.
