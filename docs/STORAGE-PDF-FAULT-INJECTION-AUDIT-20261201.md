# Android SAF, Windows Durable Journal & 1..1000p PDF Fault-Injection Audit (TUR 050 — AND-04 / WIN-04)

- **Scope (`AND-04` + `WIN-04`)**:
  - Cross-platform zero-dependency resilience contract (`StorageAndPdfFaultInjectionContract.kt`, `StorageAndPdfFaultInjectionContract.cs`, `audit_storage_pdf_fault_injection.py`) tested against 14 golden fault traces in `tests/golden/storage-pdf-fault-injection-v1.tsv`.
  - **Android SAF Atomic Replace (`AND-04`)**: Verifies rollback with preexisting target preservation across `STALE_CLOUD_READBACK`, `ZERO_READ_SPIN_16`, `OUTPUT_CLOSE_IO_ERROR`, `STAGE_MUTATED_DURING_COPY`, and symlink escapes, paired with direct `VerifiedSafPdfTransfer.copyAndVerify(...)` JUnit fault tests.
  - **Windows Hostile Rename & Owner-Kill Recovery (`WIN-04`)**: Enforces fail-closed `POISONED_HOSTILE_RENAME`, `RECOVERED_SAFE_FAIL_CLOSED`, and `REJECTED_UNSAFE_STAGE_OR_SYMLINK` states with permanent single-session token replay blocking (`tokenRegrantBlocked=true`).
  - **1/20/100/500/1000-Page Streaming PDF Budgets**: Models memory caps (`256 MB` Android, `512 MB` Windows) and OOM / disk-full / corrupt-xref rollback with orphan sweep.
- **Release Gate Status**:
  - Advances `AND-04` and `WIN-04` engineering readiness from `0.50 -> 0.75` (`52.5%` weighted overall).
  - Physical Android `DocumentsProvider` & physical Windows crash/reboot QA remain unexecuted (`RELEASE HARD NO-GO`, `releaseApproved=false`).
