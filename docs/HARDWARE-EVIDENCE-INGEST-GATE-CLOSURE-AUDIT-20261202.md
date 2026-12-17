# REL-02 10-Probe Hardware Evidence Ingest & 11-Gate Closure Automation (2026-12-02)

- **Turn**: TUR 061
- **Status**: `HARDWARE_INGEST_AND_GATE_CLOSURE_AUTOMATION_VERIFIED_0_OF_10_HW_OPEN` (`releaseApproved = false`, `RELEASE HARD NO-GO`)
- **Pinned Annotation JVM SHA-256 Policy**: `PUBLISHED_SHA256 = {}` (`hashPinsVerified = false`) retained honestly because hosted `android-annotationjvm191-source-evidence` has not yet run on pushed commits.
- **Contracts & Parity**:
  - `tests/golden/hardware-evidence-ingest-v1.tsv` (`HEIG-01`..`HEIG-16`)
  - `android/.../HardwareEvidenceIngestAndGateClosureContract.kt` & JUnit test
  - `windows/Embasic.EScanner.Desktop/HardwareEvidenceIngestAndGateClosureContract.cs` & `RotationSelfTest` wiring
  - `scripts/audit_hardware_evidence_ingest.py` (`--ingest-bundle` & live repo check) and `tests/test_hardware_evidence_ingest.py`
