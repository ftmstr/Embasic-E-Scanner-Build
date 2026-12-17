# Embasic E-Scanner — REL-02 Physical Device Evidence Packager, Preflight & Failure-Log Audit (2026-12-02)

- **Scope**: 10-probe physical Android CameraX/SAF & Windows WinUI3/WinRT evidence generator, prerequisite preflight gate, and sanitized failure-log schema (`PDP-01`..`PDP-16`).
- **Platforms Covered**:
  - Android: `PhysicalDeviceEvidenceGeneratorContract.kt` + `PhysicalDeviceEvidenceGeneratorContractTest.kt`
  - Windows: `windows/Embasic.EScanner.Desktop/PhysicalDeviceEvidenceGeneratorContract.cs` + `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - Python CLI / Auditor: `scripts/audit_physical_device_evidence_packager.py` (`--report`, `--generate-template`) + `tests/test_physical_device_evidence_packager.py`
  - Shared Golden Fixture: `tests/golden/physical-device-packager-v1.tsv` (`16` traces)
- **Key Safeguards**:
  1. Android (`adb`/storage >= 2048 MB/battery >= 30%) & Windows (WinUI3/WinRT/NTFS/TLS) preflight checklist with fail-closed emulator/VM blocking.
  2. 10-probe evidence packager rejecting missing probes (`9/10`), tampered bundle SHA-256, non-monotonic probe clocks, or stale HEAD commit evidence.
  3. Sanitized failure-log schema stripping/blocking `bearer `, `token=`, `authorization:`, `private_key`, `ssn:` leaks and malformed stack digests.
  4. Sandbox dry-run template generation always emits `probesExecuted=0`, `physicalHardwareExecuted=false`, `releaseApproved=false`.
- **Release Gate**: Software packaging & validator tooling reaches the pre-hardware ceiling (`0.75`); live 10/10 hardware execution (`REL-02`) + hosted SHA pins (`REL-01`) + production signing keys (`REL-03`) remain mandatory (`RELEASE HARD NO-GO`).
