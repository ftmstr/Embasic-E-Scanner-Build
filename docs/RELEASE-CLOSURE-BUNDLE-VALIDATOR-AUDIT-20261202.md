# REL-01 / REL-02 / REL-03 Release Closure, Hardware Bundle Validator & Dual SBOM Precheck Audit (2026-12-02)

- **Decision**: `RELEASE_CLOSURE_BUNDLE_VALIDATED_GATES_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `REL-01`: Exact triage reconciliation across `85` NOTICE (`1+13+47+24`), `42` POM (`12+5+25`), and `1` Windows SDK BuildTools REDIST gate; blocks closure when `hashPinsVerified=false` or counsel sign-off is missing.
  - `REL-02`: 10-probe physical hardware evidence bundle verifier rejecting emulator/VM fingerprints (`ranchu`, `goldfish`, `qemu`, `sdk_gphone`), rollback timestamps, or incomplete probes while reporting `0/10` physical runs executed.
  - `REL-03`: Live `AndroidManifest.xml` offline-core isolation scan (`android:allowBackup="false"`, zero `INTERNET`/`AD_ID`/ad SDK tokens), dual CycloneDX `1.5` + SPDX `2.3` cross-link SHA-256 parity, and v2/v3 + Authenticode non-test cert precheck.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/release-closure-bundle-v1.tsv` (16 golden traces `RCB-01`..`RCB-16`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/ReleaseClosureAndBundleValidatorContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/ReleaseClosureAndBundleValidatorContractTest.kt`
  - `windows/Embasic.EScanner.Desktop/ReleaseClosureAndBundleValidatorContract.cs`
  - `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - `scripts/audit_release_closure_and_bundle_validator.py` & `tests/test_release_closure_and_bundle_validator.py`
