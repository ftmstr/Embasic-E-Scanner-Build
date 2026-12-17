# IMG-03 / IMG-04 Offline OCR Low-Confidence & 1000p Searchable PDF Memory Stress Audit (2026-12-01)

- **Decision**: `SOFTWARE_OCR_PDF_STRESS_VERIFIED_DEVICE_BENCHMARK_OPEN` (`releaseApproved = false`)
- **Scope**:
  - `IMG-03`: Turkish/English accented WinAnsi folding (`ĞÜŞİÖÇğüşiöç`), PDF literal escaping (`(`, `)`, `\`), non-WinAnsi symbol folding (`₺`, `€` -> `?`), and exact low-confidence thresholds (`minWord = 55%`, `minPage = 65%`, `strictMode` guard).
  - `IMG-04`: `1 / 20 / 100 / 500 / 1000` page streaming PDF & working-set RAM verification (`<= 512 MB` output, `<= 128 MB` peak memory), constant `1024 B/page` metadata slope across `1000` pages emitting `6000` invisible `Tr 3` WinAnsi words, plus fail-closed `512 MB` PDF cap and `128 MB` RAM cap rejections.
- **Shared Fixtures & Artifacts**:
  - `tests/golden/ocr-searchable-pdf-stress-v1.tsv` (15 golden traces `OSPDF-01`..`OSPDF-15`)
  - `android/app/src/main/kotlin/com/embasic/escanner/android/OcrAndSearchablePdfStressContract.kt`
  - `android/app/src/test/kotlin/com/embasic/escanner/android/OcrAndSearchablePdfStressContractTest.kt`
  - `windows/Embasic.EScanner.Desktop/OcrAndSearchablePdfStressContract.cs`
  - `windows/Embasic.EScanner.RotationSelfTest/Program.cs`
  - `scripts/audit_ocr_searchable_pdf_stress.py` & `tests/test_ocr_searchable_pdf_stress.py`
