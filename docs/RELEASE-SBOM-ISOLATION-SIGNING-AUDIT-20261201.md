# Release SBOM, Ad/Telemetry Isolation & Signed Package Pre-Check (TUR 047)

- **Scope (`REL-03`)**:
  - Deterministic partial **CycloneDX 1.5** (`PARTIAL_NOT_FOR_RELEASE`) SBOM generator covering Android Gradle inputs, Windows App SDK `2.6.4`, resolved Maven notices, and retained `third_party/` SHA-256 digests (`audit_release_sbom_ad_isolation_signing.py`).
  - Zero-dependency clean-room Android (`ReleaseIsolationAndSigningContract.kt`) & Windows (`ReleaseIsolationAndSigningContract.cs`) contract enforcing offline core privacy/ad/telemetry isolation (`allowBackup="false"`, zero `INTERNET` permission in offline core, zero ad/analytics SDK tokens).
  - Pre-acceptance gate for signed Android APK/AAB (`v2/v3`, `debuggable=false`, `allowBackup=false`, non-test 64-hex SHA-256 cert) and Windows MSIX (`Authenticode`, publisher match, non-test cert).
- **Important Release Boundary**: `REL-03` code + golden checks raise engineering readiness score from `0.00 -> 0.50` (`47.50%` overall), while `sbomComplete=false`, `signedArtifactsPresent=false`, and `releaseApproved=false` (**`RELEASE HARD NO-GO`**) remain enforced until physical QA, `85 NOTICE` / `42 POM` legal sign-off, and real signed binaries are completed.
