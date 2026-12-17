# IMG-01 / IMG-02 / UX-01 4-Corner Crop, Edge Detection, 6-Filter & Undo/Redo Stress Audit (2026-12-01)

- **Decision**: `SOFTWARE_STRESS_VERIFIED_DEVICE_VISUAL_QA_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `IMG-01`: 4-corner perspective quad validation (`0..1000` bounds, convexity, edge^2 >= 400, >= 5% canvas area), `CropOutputPlan` `6000px / 12MP` cap downsampling (`8000x6000 -> 4000x3000`), and `BLURRY / CLIPPED / LOW_CONTRAST` edge rejection gates.
  - `IMG-02`: All 6 enhancement filters (`COLOR`, `GRAY`, `BW`, `DOCUMENT`, `RECEIPT`, `WHITEBOARD`) verified for cross-platform mode parity and RGBA alpha-channel preservation.
  - `UX-01`: Multi-page workspace stress (`20` pages, `65` interleaved drag-move / range-rotate / filter mutations) capped cleanly at `maxDepth = 50`, full `50`-step Undo/Redo roundtrip preservation, and out-of-range drag rejection.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/imaging-quad-workspace-stress-v1.tsv` (15 golden traces `STR-01`..`STR-15`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/ImagingQuadAndWorkspaceStressContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/ImagingQuadAndWorkspaceStressContractTest.kt`
  - `windows/Embasic.EScanner.Desktop/ImagingQuadAndWorkspaceStressContract.cs`
  - `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - `scripts/audit_imaging_quad_workspace_stress.py` & `tests/test_imaging_quad_workspace_stress.py`
