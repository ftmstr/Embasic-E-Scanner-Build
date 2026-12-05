# AND-01..03 / WIN-01..03 Cross-Platform Capture, EXIF 1..8, JPEG/PNG Export & Staged PDF Reopen Parity Audit (2026-12-02)

- **Decision**: `SOFTWARE_CAPTURE_EXPORT_PARITY_VERIFIED_DEVICE_QA_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `AND-01 / AND-02 / WIN-01`: CameraX capture header/dimension gate (`<= 8000 px`, `<= 24 MP`), EXIF `0x0112` tags `1..8` axis-swapping & pixel bijection across Android + Windows, plus immutable original SHA-256 preservation.
  - `AND-03 / WIN-02`: Non-destructive `0/90/180/270` rotation + straight-alpha **PNG** channel preservation vs opaque white-matte `(255,255,255)` **JPEG** compositing and bounds/MIME fail-closed rejections.
  - `WIN-03`: Clean-room multi-page staged Raster PDF (`%PDF-1.4`, A4 `[0 0 595 842]`, `/Count N`, valid `xref`, `%%EOF`) structural reopen verification and truncated-stream rejection prior to atomic publication.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/capture-exif-export-parity-v1.tsv` (16 golden traces `CEEP-01`..`CEEP-16`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/CrossPlatformCaptureExportParityContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/CrossPlatformCaptureExportParityContractTest.kt`
  - `windows/Embasic.EScanner.Desktop/CrossPlatformCaptureExportParityContract.cs`
  - `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - `scripts/audit_capture_exif_export_parity.py` & `tests/test_capture_exif_export_parity.py`
