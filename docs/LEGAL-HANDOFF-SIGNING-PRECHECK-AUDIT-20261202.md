# Embasic E-Scanner — REL-01 Legal Handoff & REL-03 Production Signing Pre-Check Audit (2026-12-02)

- **Scope**: Human legal counsel handoff package (`root LICENSE` preflight, `85` NOTICE `1+13+47+24`, `42` POM `12+5+25`, `1` separate MS BuildTools REDIST boundary) and `REL-03` APK v2/v3 + MSIX Authenticode production signing pre-check (`LHSP-01`..`LHSP-16`).
- **Platforms Covered**:
  - Android: `LegalCounselHandoffAndSigningPrecheckContract.kt` + `LegalCounselHandoffAndSigningPrecheckContractTest.kt`
  - Windows: `windows/Embasic.EScanner.Desktop/LegalCounselHandoffAndSigningPrecheckContract.cs` + `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - Python CLI / Auditor: `scripts/audit_legal_handoff_and_signing_precheck.py` (`--report`, `--generate-handoff-checklist`) + `tests/test_legal_handoff_and_signing_precheck.py`
  - Shared Golden Fixture: `tests/golden/legal-handoff-signing-precheck-v1.tsv` (`16` traces)
- **Live Repo Baseline**:
  - `rootLicensePresent`: `false` (honestly open; human counsel / owner authorship required)
  - `thirdPartyNoticesPresent`: `true` (`THIRD-PARTY-NOTICES.md`)
  - `manifestOfflineIsolated`: `true` (`android:allowBackup="false"`, zero `INTERNET`/`AD_ID`/AdSDK)
  - `hashPinsVerified`: `false` (`PUBLISHED_SHA256 = {}` until hosted CI runs on pushed commits)
  - `releaseApproved`: `false` (`RELEASE HARD NO-GO`, software ceiling `%75.0`)
